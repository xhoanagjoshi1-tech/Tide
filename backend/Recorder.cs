using System.IO;

// Reads the window in front again and again, for as long as the person allows it.
static class Recorder
{
    // Reading, search and the dashboard in one program. Ends when someone asks Tide to stop.
    public static void RunWithDashboard(CancellationTokenSource shutdown, bool openPanel, FileStream? running = null)
    {
        using var store = new Store();
        var api = LocalApi.Run(shutdown, openPanel, running);
        _ = api.ContinueWith(_ => shutdown.Cancel(), TaskContinuationOptions.OnlyOnFaulted);
        Run(store, shutdown.Token);
        shutdown.Cancel();
        api.GetAwaiter().GetResult();
    }

    public static void Run(Store store, CancellationToken cancellationToken = default)
    {
        Console.WriteLine("Tide është gati. Ctrl+C për ta ndalur.");
        using var schedule = new CaptureSchedule();
        Captured? last = null;
        var nextCleanup = Environment.TickCount64;
        var pauseFile = Path.Combine(Store.DataDirectory, "paused.flag");
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Environment.TickCount64;
            var interval = 5000;
            try
            {
                if (started >= nextCleanup)
                {
                    store.ApplyRetention(CapturePolicy.RetentionDays);
                    nextCleanup = started + 3_600_000;
                }
                var enabled = !File.Exists(pauseFile);
                if (enabled) interval = CaptureSchedule.Interval;
#if !WINDOWS
                schedule.Watch(enabled && interval == 1000);
#endif
                if (enabled)
                {
                    if (Capture.Read() is { } found && !File.Exists(pauseFile) && !cancellationToken.IsCancellationRequested)
                    {
                        store.TrackActivity(found.App, Math.Max(1, interval / 1000));
                        if (found != last)
                        {
                            if (store.Add(found.App, found.Title, found.Text, found.Url)) Console.WriteLine($"+ {found.App}");
                            last = found;
                        }
                    }
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); }
            if (schedule.Wait(started, interval, cancellationToken)) break;
        }
    }
}
