using Microsoft.Win32;

// Whether Windows starts Tide when the person signs in.
static class Autostart
{
    const string Windows = @"Software\Microsoft\Windows\CurrentVersion\", Name = "Tide";

    // Windows keeps what the person switched off in Task Manager in a second place. There the first byte is odd.
    public static bool On(string root = Windows)
    {
        using var run = Registry.CurrentUser.OpenSubKey(root + "Run");
        using var choices = Registry.CurrentUser.OpenSubKey(root + @"Explorer\StartupApproved\Run");
        return run?.GetValue(Name) is string && !(choices?.GetValue(Name) is byte[] { Length: > 0 } choice && choice[0] % 2 == 1);
    }

    public static void Set(bool on, string root = Windows)
    {
        using var run = Registry.CurrentUser.CreateSubKey(root + "Run");
        using var choices = Registry.CurrentUser.OpenSubKey(root + @"Explorer\StartupApproved\Run", writable: true);
        choices?.DeleteValue(Name, throwOnMissingValue: false);
        if (on) run.SetValue(Name, $"\"{Environment.ProcessPath}\" {DesktopApp.Background}");
        else run.DeleteValue(Name, throwOnMissingValue: false);
    }
}
