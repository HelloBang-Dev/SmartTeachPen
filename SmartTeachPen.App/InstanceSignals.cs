using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace SmartTeachPen.App;

/// <summary>
/// 单实例 + 进程间打招呼（「叫到前面」与「请重启」）。
///
/// Windows 一路沿用命名 Mutex 与命名 EventWaitHandle，行为和以前完全一样。
/// macOS / Linux 上 .NET **不支持命名 EventWaitHandle**（构造即抛
/// PlatformNotSupportedException: The named version of this synchronization primitive is not supported），
/// 所以非 Windows 换成「数据目录里一个独占锁文件 + 一个 Unix domain socket」：
/// 锁文件判单实例，socket 传一个字节当信号。
/// </summary>
internal sealed class InstanceSignals
{
    private const string MutexName = "SmartTeachPen.Avalonia";
    private const string ActivateName = "SmartTeachPen.Avalonia.Activate";
    private const string ShutdownName = "SmartTeachPen.Avalonia.Shutdown";

    private const byte ActivateByte = (byte)'A';
    private const byte ShutdownByte = (byte)'Q';

    // Windows
    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private EventWaitHandle? _shutdown;
    private Thread? _activateThread;
    private Thread? _shutdownThread;

    // Unix
    private FileStream? _lock;
    private Socket? _listener;
    private Thread? _listenThread;
    private volatile bool _running;

    private static string WinName(string name) => PlatformBridge.Scope + name;

    /// <summary>数据根目录的短哈希：锁文件和 socket 都用它区分「不同安装/不同用户」。</summary>
    private static string RootHash =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.Root)))[..8].ToLowerInvariant();

    /// <summary>锁文件放临时目录，别往 exe 旁边丢一个 instance.lock。</summary>
    private static string LockPath => Path.Combine(Path.GetTempPath(), "stp-" + RootHash + ".lock");

    /// <summary>socket 路径要短（sun_path 上限 104 字节），所以放临时目录，用数据目录的哈希区分用户/实例。</summary>
    private static string SockPath => Path.Combine(Path.GetTempPath(), "stp-" + RootHash + ".sock");

    /// <summary>抢单实例权。返回 false 表示已经有一个在跑。</summary>
    public bool Claim(bool restarting)
    {
        try { Directory.CreateDirectory(AppPaths.Root); } catch { }
        return PlatformBridge.IsWindows ? ClaimWindows(restarting) : ClaimUnix(restarting);
    }

    private bool ClaimWindows(bool restarting)
    {
        _mutex = new Mutex(true, WinName(MutexName), out var first);
        if (first || !restarting) return first;

        // 「重启」是新拉起的自己：等旧进程把互斥量让出来再接班
        for (var i = 0; i < 40 && !first; i++)
        {
            Thread.Sleep(150);
            try { first = _mutex.WaitOne(0); }
            catch (AbandonedMutexException) { first = true; }
        }
        return first;
    }

    private bool ClaimUnix(bool restarting)
    {
        // FileShare.None 在 Unix 上就是 flock 独占；进程没了锁自动释放
        for (var i = 0; i < (restarting ? 40 : 1); i++)
        {
            try
            {
                _lock = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                _lock.SetLength(0);
                _lock.Write(BitConverter.GetBytes(Environment.ProcessId));
                _lock.Flush();
                return true;
            }
            catch (IOException)
            {
                if (!restarting) return false;
                Thread.Sleep(150);
            }
            catch (UnauthorizedAccessException) { return false; }
        }
        return false;
    }

    /// <summary>第一个实例启动监听：收到激活就让主界面出来，收到关机就退。</summary>
    public void StartListening(Action onActivate, Action onShutdown)
    {
        if (PlatformBridge.IsWindows) StartWindowsListeners(onActivate, onShutdown);
        else StartUnixListener(onActivate, onShutdown);
    }

    private void StartWindowsListeners(Action onActivate, Action onShutdown)
    {
        try
        {
            _activate = new EventWaitHandle(false, EventResetMode.AutoReset, WinName(ActivateName));
            _activateThread = new Thread(() =>
            {
                while (_activate.WaitOne()) onActivate();
            }) { IsBackground = true, Name = "stp-activate" };
            _activateThread.Start();
        }
        catch (Exception ex) { Log.Warn($"激活事件建不出来：{ex.Message}"); }

        try
        {
            _shutdown = new EventWaitHandle(false, EventResetMode.AutoReset, WinName(ShutdownName));
            _shutdownThread = new Thread(() =>
            {
                try
                {
                    while (_shutdown.WaitOne()) onShutdown();
                }
                catch (Exception ex) { Log.Error("重启信号监听结束", ex); }
            }) { IsBackground = true, Name = "stp-shutdown" };
            _shutdownThread.Start();
        }
        catch (Exception ex) { Log.Warn($"重启事件建不出来：{ex.Message}"); }
    }

    private void StartUnixListener(Action onActivate, Action onShutdown)
    {
        var path = SockPath;
        try
        {
            // 上次非正常退出可能留下死 socket
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(path));
            _listener.Listen(4);
            _running = true;
            _listenThread = new Thread(() =>
            {
                var buf = new byte[1];
                while (_running)
                {
                    try
                    {
                        using var conn = _listener.Accept();
                        if (conn.Receive(buf) != 1) continue;
                        if (buf[0] == ActivateByte) onActivate();
                        else if (buf[0] == ShutdownByte) onShutdown();
                    }
                    catch
                    {
                        if (!_running) break;
                        Thread.Sleep(100);
                    }
                }
            }) { IsBackground = true, Name = "stp-ipc" };
            _listenThread.Start();
            Log.Info($"进程间通道已就绪（Unix socket {path}）");
        }
        catch (Exception ex) { Log.Warn($"Unix socket 监听失败，第二个实例将无法叫到这里：{ex.Message}"); }
    }

    /// <summary>第二个实例：叫正在跑的那个把主界面亮出来（重启向导会用到）。</summary>
    public void NotifyActivate() => Notify(ActivateByte, ActivateName);

    /// <summary>请求正在跑的实例退出（点「重启」时）。</summary>
    public void NotifyShutdown() => Notify(ShutdownByte, ShutdownName);

    private void Notify(byte kind, string winEventName)
    {
        if (PlatformBridge.IsWindows)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(WinName(winEventName), out var ev))
                    using (ev) ev.Set();
            }
            catch { /* 已在跑的那个还没建好事件，直接算了 */ }
            return;
        }

        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(SockPath));
            s.Send(new[] { kind });
        }
        catch { /* 对方还没开始监听 */ }
    }

    public void StopListening()
    {
        _running = false;
        try { _listener?.Close(); } catch { }
        _listener = null;
        _activate?.Dispose();
        _activate = null;
        _shutdown?.Dispose();
        _shutdown = null;
        if (!PlatformBridge.IsWindows)
        {
            try { var p = SockPath; if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }

    /// <summary>放掉单实例权（退出或重启前）。</summary>
    public void Release()
    {
        StopListening();
        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            try { _mutex.Dispose(); } catch { }
            _mutex = null;
        }
        if (_lock is not null)
        {
            try { _lock.Dispose(); } catch { }
            _lock = null;
        }
    }
}
