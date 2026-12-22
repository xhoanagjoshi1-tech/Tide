using var store = new Store();

switch (args.FirstOrDefault())
{
    case "capture":
        Console.WriteLine("Tide po regjistron. Ctrl+C per ta ndalur.");
        var last = new Dictionary<string, string>();
        while (true)
        {
            try
            {
                if (Capture.Read() is { } found)
                {
                    var (app, title, text) = found;
                    if (last.GetValueOrDefault(app + title) != text)
                    {
                        store.Add(app, title, text);
                        last[app + title] = text;
                        Console.WriteLine($"+ {app}: {title}");
                    }
                }
            }
            catch (Exception e) { Console.Error.WriteLine(e.Message); }
            Thread.Sleep(5000);
        }
    case "search": Console.WriteLine(store.Search(string.Join(' ', args.Skip(1)))); break;
    case "mcp": Mcp.Run(store); break;
    case "wipe": store.Wipe(); Console.WriteLine("Memoria u fshi."); break;
    default: Console.WriteLine("Perdorimi: tide capture | search <fjale> | wipe"); break;
}