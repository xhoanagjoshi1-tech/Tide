using var store = new Store();

switch (args.FirstOrDefault())
{
    case "capture":
        CaptureLoop(store); break;
    case "daemon":
        _ = Task.Run(() => LocalApi.Run());
        CaptureLoop(store); break;
    case "search": Console.WriteLine(store.Search(string.Join(' ', args.Skip(1)))); break;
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

static void CaptureLoop(Store store)
{
    Console.WriteLine("Tide po regjistron. Ctrl+C për ta ndalur.");
    var last = new Dictionary<string, string>();
    while (true)
    {
        try
        {
            if (Capture.Read() is { } found)
            {
                var (app, title, text) = found;
                store.TrackActivity(app);
                var key = app + "\0" + title;
                if (last.GetValueOrDefault(key) != text)
                {
                    if (store.Add(app, title, text)) Console.WriteLine($"+ {app}: {title}");
                    last[key] = text;
                }
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
        Thread.Sleep(5000);
    }
}
