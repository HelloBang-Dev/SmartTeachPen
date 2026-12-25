namespace SmartTeachPen.Services;

/// <summary>设置变更广播：设置页改完即通知运行中的窗口重新应用。</summary>
public static class AppEvents
{
    public static event Action? SettingsChanged;

    public static void RaiseSettingsChanged() => SettingsChanged?.Invoke();
}
