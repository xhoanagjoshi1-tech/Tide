using System.IO;
using System.Diagnostics;

sealed class CaptureSchedule : IDisposable
{
    static readonly string Settings = Path.Combine(Store.DataDirectory, "interval-ms");
    public static readonly AutoResetEvent Changed = new(false);
    public static int Interval => File.Exists(Settings) && int.TryParse(File.ReadAllText(Settings), out var ms)
        && ms is 500 or 1000 or 5000 ? ms : OperatingSystem.IsMacOS() ? 1000 : 5000;

    public static void Save(int ms)
    {
        File.WriteAllText(Settings, ms.ToString());
        Changed.Set();
    }

#if !WINDOWS
    Process? watcher;
    string[] selected = Array.Empty<string>();
    static readonly AutoResetEvent Activity = new(false);

    public void Watch(bool enabled)
    {
        var apps = enabled ? Capture.Selected() : Array.Empty<string>();
        if (watcher is { HasExited: false } && selected.SequenceEqual(apps)) return;
        Dispose();
        if (apps.Length == 0) return;
        selected = apps;
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "tide-ax"))
            { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add("--watch");
        foreach (var id in apps) start.ArgumentList.Add(id);
        watcher = Process.Start(start)!;
        watcher.OutputDataReceived += (_, e) => { if (e.Data != null) Activity.Set(); };
        watcher.BeginOutputReadLine();
    }
#endif

    public bool Wait(long start, int interval, CancellationToken token)
    {
        int spent = (int)(Environment.TickCount64 - start);
        // Reading keeps the other program busy, so slow windows are read less often: at most a fifth of the time.
        int delay = Math.Max(50, Math.Max(interval - spent, Math.Min(spent * 4, 7000)));
#if !WINDOWS
        var result = WaitHandle.WaitAny(new WaitHandle[] { token.WaitHandle, Changed, Activity }, delay);
        if (result == 2)
        {
            var remaining = 250 - (int)(Environment.TickCount64 - start);
            if (remaining > 0) return token.WaitHandle.WaitOne(remaining);
        }
        return result == 0;
#else
        return WaitHandle.WaitAny(new WaitHandle[] { token.WaitHandle, Changed }, delay) == 0;
#endif
    }

    public void Dispose()
    {
#if !WINDOWS
        if (watcher is { HasExited: false }) watcher.Kill();
        watcher?.Dispose();
        watcher = null;
#endif
    }
}
