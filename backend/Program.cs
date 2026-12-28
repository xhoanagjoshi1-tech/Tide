var command = args.FirstOrDefault();

#if WINDOWS
if (DesktopApp.Handles(command))
{
    DesktopApp.Run(args);
    return;
}
// Claude talks to Tide through its input and output, so that command must stay without a console.
if (command != "mcp") Terminal.Attach();
#endif

if (command == "panel")
{
    DesktopPanel.Open();
    return;
}

if (command is "desktop" or "daemon" || (command is null && OperatingSystem.IsMacOS()))
{
    using var shutdown = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
    Recorder.RunWithDashboard(shutdown, openPanel: command == "desktop");
    return;
}

using var store = new Store();

switch (command)
{
    case "capture": Recorder.Run(store); break;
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
