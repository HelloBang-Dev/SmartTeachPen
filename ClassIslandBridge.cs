namespace SmartTeachPen.Services;

/// <summary>
/// ClassIsland 联动预留入口。
/// 当前为占位实现，后续可通过 IPC / 本地 HTTP / 共享文件 等方式对接。
/// </summary>
public class ClassIslandBridge
{
    public bool IsConnected { get; private set; }

    public event EventHandler<string>? LessonChanged;
    public event EventHandler? ClassStarted;
    public event EventHandler? ClassEnded;

    public Task ConnectAsync()
    {
        // TODO: 实现与 ClassIsland 的通信
        IsConnected = false;
        return Task.CompletedTask;
    }

    public void NotifyLessonChanged(string lessonName)
        => LessonChanged?.Invoke(this, lessonName);

    public void NotifyClassStarted() => ClassStarted?.Invoke(this, EventArgs.Empty);

    public void NotifyClassEnded() => ClassEnded?.Invoke(this, EventArgs.Empty);
}