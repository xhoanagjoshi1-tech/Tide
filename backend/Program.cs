using System.IO;

if (args.FirstOrDefault() == "panel")
{
    DesktopPanel.Open();
    return;
}

using var store = new Store();

switch (args.FirstOrDefault())
{
    case "capture":
        CaptureLoop(store); break;
#if !WINDOWS
    case null:
    case "tray":
#endif
    case "desktop":
    case "daemon":
        using (var shutdown = new CancellationTokenSource())
        {
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
            var api = LocalApi.Run(shutdown, args.FirstOrDefault() == "desktop");
            _ = api.ContinueWith(_ => shutdown.Cancel(), TaskContinuationOptions.OnlyOnFaulted);
            CaptureLoop(store, shutdown.Token);
            shutdown.Cancel();
            api.GetAwaiter().GetResult();
        }
        break;
#if WINDOWS
    case "tray": Tray.Run(); break;
#endif
    case "search": Console.WriteLine(Daemon.Search(store, string.Join(' ', args.Skip(1)))); break;
    case "open": Console.WriteLine(store.Open(args.ElementAtOrDefault(1) ?? "")); break;
    case "entities": Console.WriteLine(store.Entities(args.ElementAtOrDefault(1) ?? "")); break;
    case "entity": Console.WriteLine(store.Entity(string.Join(' ', args.Skip(1)))); break;
    case "summarize": Console.WriteLine(store.Summarize(args.ElementAtOrDefault(1) ?? "day", args.ElementAtOrDefault(2) ?? DateTime.Today.ToString("yyyy-MM-dd"))); break;
    case "time":
        var today = DateTime.Today;
        Console.WriteLine(store.TimeReport(args.ElementAtOrDefault(1) ?? today.ToString("yyyy-MM-dd"), args.ElementAtOrDefault(2) ?? today.AddDays(1).ToString("yyyy-MM-dd")));
        break;
    case "mcp": Mcp.Run(store); break;
    case "wipe": store.Wipe(); Console.WriteLine("Memoria u fshi."); break;
    default: Console.WriteLine("Perdorimi: tide daemon | capture | search <fjale> | open <id> | entities [filter] | entity <name> | summarize <day|week> <yyyy-MM-dd|yyyy-Www> | time [nga] [deri] | mcp | wipe"); break;
}

static void CaptureLoop(Store store, CancellationToken cancellationToken = default)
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
