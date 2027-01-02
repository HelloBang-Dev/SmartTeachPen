using System.Runtime.InteropServices;
using Avalonia;

namespace SmartTeachPen.App;

/// <summary>
/// 屏幕物理尺寸 → 毫米/像素。
/// GetDeviceCaps(HORZSIZE) 在 Win7 之后返回的是按 DPI 推算的「虚拟毫米」，
/// 同一块 320 mm 的屏它能报 564 mm，所以这里优先读 EDID（显示器固件里的真实尺寸），
/// 读不到才退回 GetDeviceCaps，再不行按 16:9 假设一个常见笔记本尺寸。
/// </summary>
public static class ScreenMm
{
    public static double WidthMm { get; private set; }
    public static double HeightMm { get; private set; }
    public static bool FromEdid { get; private set; }

    /// <summary>按当前屏幕的像素分辨率初始化（物理像素，不是 DIP）。</summary>
    public static void Init(int pxWidth, int pxHeight)
    {
        WidthMm = 0;
        HeightMm = 0;
        FromEdid = false;

        // Linux/macOS 直接用 X11 或 CoreGraphics 报的物理尺寸，不用走 EDID
        if (!PlatformBridge.IsWindows)
        {
            var (mw, mh) = PlatformBridge.IsMacOS ? PlatformMac.ScreenMm() : PlatformX11.ScreenMm();
            if (mw > 20 && mh > 20)
            {
                WidthMm = mw;
                HeightMm = mh;
                FromEdid = true;
                return;
            }
        }

        if (PlatformBridge.IsWindows && TryEdid(out var w, out var h))
        {
            WidthMm = w;
            HeightMm = h;
            FromEdid = true;
        }
        else
        {
            // 退回系统估算值：偏大但比例还对，手掌判定用「半径相对比例」也能用
            var gw = 0;
            var gh = 0;
            if (PlatformBridge.IsWindows)
            {
                var dc = GetDC(IntPtr.Zero);
                gw = GetDeviceCaps(dc, 4);   // HORZSIZE
                gh = GetDeviceCaps(dc, 6);   // VERTSIZE
                ReleaseDC(IntPtr.Zero, dc);
            }
            if (gw > 50 && gh > 50)
            {
                WidthMm = gw;
                HeightMm = gh;
            }
            else if (pxWidth > 0 && pxHeight > 0)
            {
                var diagMm = Math.Sqrt(pxWidth * pxWidth + pxHeight * pxHeight) / 96.0 * 25.4;
                var k = Math.Sqrt(pxWidth * (double)pxWidth + pxHeight * (double)pxHeight);
                WidthMm = diagMm * pxWidth / k;
                HeightMm = diagMm * pxHeight / k;
            }
        }
    }

    /// <summary>当前屏幕每像素多少毫米（X / Y 分开，非方形像素也不会算错）。</summary>
    public static (double X, double Y) MmPerPx(int pxWidth, int pxHeight)
    {
        if (WidthMm <= 0 || HeightMm <= 0 || pxWidth <= 0 || pxHeight <= 0) return (0.264, 0.264);
        return (WidthMm / pxWidth, HeightMm / pxHeight);
    }

    // ---------------- EDID ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public int DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, int index, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiOpenDevRegKey(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        int scope, int hwProfile, int keyType, int samDesired);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int RegQueryValueExW(IntPtr hKey, string valueName, IntPtr reserved,
        IntPtr type, byte[] data, ref uint dataSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegCloseKey(IntPtr hKey);

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);
    [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr hDc, int index);

    private static bool TryEdid(out double widthMm, out double heightMm)
    {
        widthMm = 0;
        heightMm = 0;
        var guid = new Guid(0x4d36e96e, 0xe325, 0x11ce, 0xbf, 0xc1, 0x08, 0x00, 0x2b, 0xe1, 0x03, 0x18);
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x02 /*DIGCF_PRESENT*/);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return false;

        try
        {
            for (var i = 0; ; i++)
            {
                var did = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(set, i, ref did)) break;

                var hKey = SetupDiOpenDevRegKey(set, ref did, 0x01 /*DICS_FLAG_GLOBAL*/, 0,
                    0x01 /*DIREG_DEV*/, 0x20019 /*KEY_READ*/);
                if (hKey == IntPtr.Zero || hKey == new IntPtr(-1)) continue;

                try
                {
                    var buf = new byte[1024];
                    uint size = (uint)buf.Length;
                    if (RegQueryValueExW(hKey, "EDID", IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) continue;
                    if (size < 70) continue;

                    // EDID 的 0x15~0x18 字节：低 8 位在 66/67，高 4 位在 68
                    var w = ((buf[68] & 0xF0) << 4) + buf[66];
                    var h = ((buf[68] & 0x0F) << 8) + buf[67];
                    if (w > 20 && h > 20)
                    {
                        widthMm = w;
                        heightMm = h;
                        return true;
                    }
                }
                finally
                {
                    RegCloseKey(hKey);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return false;
    }
}

/// <summary>手掌擦的校准档案：手掌轮廓面积（cm²）与等效半径（mm）。</summary>
public sealed class PalmProfile
{
    private static string File => System.IO.Path.Combine(AppPaths.Data, "palm.json");

    public bool Enabled { get; set; } = true;

    /// <summary>描出来的手掌轮廓面积，cm²。默认按成人手掌 110 cm²。</summary>
    public double AreaCm2 { get; set; } = 110;

    /// <summary>校验过的时间，空 = 还没自己描过。</summary>
    public string? CalibratedAt { get; set; }

    /// <summary>等效半径（mm）：把手掌近似成圆，√(面积/π)。</summary>
    public double RadiusMm => AreaCm2 <= 0 ? 60 : Math.Sqrt(AreaCm2 * 100 / Math.PI);

    public static PalmProfile Load()
    {
        try
        {
            if (System.IO.File.Exists(File))
                return System.Text.Json.JsonSerializer.Deserialize<PalmProfile>(System.IO.File.ReadAllText(File)) ?? new PalmProfile();
        }
        catch { }
        return new PalmProfile();
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(AppPaths.Data);
            System.IO.File.WriteAllText(File,
                System.Text.Json.JsonSerializer.Serialize(this, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>
/// 手掌擦判定：手掌压在屏上是「一片触点」而不是一个点，
/// 所以看同时按下的触点围成的凸包有多大 —— 够大就是手掌，拿这块面积去擦。
/// </summary>
public static class PalmDetector
{
    public const int MinContacts = 4;

    /// <summary>判定成一掌的最小半径（mm）。比掌心小、比并排四指大。</summary>
    public static double ThresholdMm(PalmProfile p) => Math.Max(24, p.RadiusMm * 0.45);

    /// <summary>给一组同时按下的触点，判断是不是手掌；是就给出擦除圆（像素）。</summary>
    public static bool TryDetect(IReadOnlyCollection<Point> contacts, double mmPerPx, PalmProfile profile,
        out Point center, out double radiusPx)
    {
        center = default;
        radiusPx = 0;
        if (contacts.Count < MinContacts || mmPerPx <= 0) return false;

        var hull = ConvexHull(new List<Point>(contacts));
        if (hull.Count < 3) return false;

        var (c, r) = MinCircle(hull);
        if (r * mmPerPx < ThresholdMm(profile)) return false;

        center = c;
        // 手掌压上去是一片，擦的时候按凸包半径走，手指缝也算进去
        radiusPx = r;
        return true;
    }

    /// <summary>触点的像素凸包面积（cm²），用来看校准是否合理。</summary>
    public static double AreaCm2(IReadOnlyCollection<Point> contacts, double mmPerPxX, double mmPerPxY)
    {
        var hull = ConvexHull(new List<Point>(contacts));
        if (hull.Count < 3) return 0;
        return PolygonArea(hull) * mmPerPxX * mmPerPxY / 100.0;
    }

    // ---------------- 几何 ----------------

    /// <summary>Andrew 单调链凸包，O(n log n)。</summary>
    public static List<Point> ConvexHull(List<Point> pts)
    {
        var p = pts.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count <= 2) return p;

        var lower = new List<Point>();
        foreach (var q in p)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], q) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(q);
        }
        var upper = new List<Point>();
        for (var i = p.Count - 1; i >= 0; i--)
        {
            var q = p[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], q) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(q);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static double Cross(Point o, Point a, Point b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

    /// <summary>Shoelace 多边形面积（平方像素）。</summary>
    public static double PolygonArea(IReadOnlyList<Point> poly)
    {
        if (poly.Count < 3) return 0;
        double s = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            s += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(s) / 2.0;
    }

    /// <summary>近似最小覆盖圆：取最远点对的中点，半径取到最远点。O(n²)，触点数很少，够用。</summary>
    public static (Point Center, double Radius) MinCircle(IReadOnlyList<Point> pts)
    {
        if (pts.Count == 0) return (default, 0);
        var best = -1.0;
        Point a = pts[0], b = pts[0];
        for (var i = 0; i < pts.Count; i++)
        for (var j = i + 1; j < pts.Count; j++)
        {
            var d = Distance(pts[i], pts[j]);
            if (d > best) { best = d; a = pts[i]; b = pts[j]; }
        }
        var c = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        foreach (var q in pts)
        {
            var d = Distance(c, q);
            if (d > best / 2) best = Math.Max(best, d * 2);
        }
        return (c, best / 2);
    }

    public static double Distance(Point a, Point b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>点是否在多边形内（射线法）。</summary>
    public static bool InPolygon(IReadOnlyList<Point> poly, Point p)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var pi = poly[i];
            var pj = poly[j];
            if (pi.Y > p.Y != pj.Y > p.Y &&
                p.X < (pj.X - pi.X) * (p.Y - pi.Y) / (pj.Y - pi.Y + 1e-9) + pi.X)
                inside = !inside;
        }
        return inside;
    }
}
