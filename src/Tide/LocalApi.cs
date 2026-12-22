using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using System.Text.RegularExpressions;

static class LocalApi
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide");
    static readonly string TokenPath = Path.Combine(Root, "api-token");
    static readonly string PortPath = Path.Combine(Root, "effective-port");

    public static async Task Run(CancellationTokenSource shutdown)
    {
        Directory.CreateDirectory(Root);
        if (!File.Exists(TokenPath)) File.WriteAllText(TokenPath, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), new UTF8Encoding(false));
        var token = File.ReadAllText(TokenPath).Trim();
        var listener = new HttpListener();
        var port = 3333;
        while (true)
        {
            try { listener.Prefixes.Clear(); listener.Prefixes.Add($"http://127.0.0.1:{port}/"); listener.Start(); break; }
            catch (HttpListenerException) { port++; if (port > 3400) throw; }
        }
        File.WriteAllText(PortPath, port.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"Tide API dhe paneli lokal: http://127.0.0.1:{port}/");
        using var store = new Store();
        while (!shutdown.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync().WaitAsync(shutdown.Token); }
            catch (OperationCanceledException) { break; }
            await Handle(context, token, store, shutdown);
        }
        listener.Close();
    }

    static async Task Handle(HttpListenerContext context, string token, Store store, CancellationTokenSource shutdown)
    {
        try
        {
            var req = context.Request; var res = context.Response;
            if (req.Url?.AbsolutePath is "/" or "/index.html")
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tide.wwwroot.index.html")
                    ?? Assembly.GetExecutingAssembly().GetManifestResourceNames().Where(n => n.EndsWith("wwwroot.index.html", StringComparison.Ordinal)).Select(n => Assembly.GetExecutingAssembly().GetManifestResourceStream(n)).FirstOrDefault(s => s is not null)
                    ?? throw new FileNotFoundException("Paneli i Tide nuk u gjet.");
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var html = (await reader.ReadToEndAsync()).Replace("__TOKEN__", token, StringComparison.Ordinal);
                res.ContentType = "text/html; charset=utf-8";
                var bytes = Encoding.UTF8.GetBytes(html); res.ContentLength64 = bytes.Length; await res.OutputStream.WriteAsync(bytes); res.Close(); return;
            }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(req.Headers["Authorization"]?.Replace("Bearer ", "", StringComparison.OrdinalIgnoreCase) ?? ""), Encoding.UTF8.GetBytes(token)))
            { res.StatusCode = 401; await Write(res, new { error = "unauthorized" }); return; }
            var q = req.QueryString; var path = req.Url?.AbsolutePath.TrimEnd('/') ?? "";
            if (path == "/setup/apps" && req.HttpMethod == "GET")
            {
                var known = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                    ["msedge"]="Microsoft Edge", ["chrome"]="Google Chrome", ["firefox"]="Firefox", ["brave"]="Brave",
                    ["code"]="Visual Studio Code", ["devenv"]="Visual Studio", ["slack"]="Slack", ["ms-teams"]="Microsoft Teams",
                    ["teams"]="Microsoft Teams (classic)", ["outlook"]="Outlook", ["winword"]="Word", ["excel"]="Excel",
                    ["notepad"]="Notepad", ["discord"]="Discord", ["zoom"]="Zoom", ["idea64"]="IntelliJ IDEA"
                };
                var appFile = Path.Combine(Root, "apps.txt");
                var selected = File.Exists(appFile) ? File.ReadAllLines(appFile).Select(x=>x.Trim()).Where(x=>x.Length>0 && !x.StartsWith('#')).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var running = Process.GetProcesses().Select(p=>{try{return p.ProcessName;}catch{return "";}}).Where(x=>x.Length>0).ToArray();
                var apps = known.Keys.Union(running.Where(known.ContainsKey), StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(name=>new { name, label=known.GetValueOrDefault(name,name), selected=selected.Contains(name), running=running.Contains(name,StringComparer.OrdinalIgnoreCase) }).OrderBy(x=>x.label).ToArray();
                await Write(res, new { apps, configured=selected.Count>0 }); return;
            }
            if (path == "/setup/apps" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                var apps = body.RootElement.GetProperty("apps").EnumerateArray().Select(x=>x.GetString()?.Trim() ?? "").Where(x=>Regex.IsMatch(x,@"^[a-zA-Z0-9_.-]{1,80}$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                File.WriteAllLines(Path.Combine(Root,"apps.txt"),apps,new UTF8Encoding(false));
                File.Delete(Path.Combine(Root,"paused.flag"));
                await Write(res,new { message=$"U ruajtën {apps.Length} aplikacione." }); return;
            }
            if (path == "/control/state")
            { await Write(res,new { paused=File.Exists(Path.Combine(Root,"paused.flag")), running=true }); return; }
            if (path.StartsWith("/control/",StringComparison.Ordinal) && req.HttpMethod == "POST")
            {
                switch(path)
                {
                    case "/control/pause": File.WriteAllText(Path.Combine(Root,"paused.flag"),"1"); break;
                    case "/control/resume": File.Delete(Path.Combine(Root,"paused.flag")); break;
                    case "/control/stop": shutdown.Cancel(); break;
                    default: res.StatusCode=404; await Write(res,new { error="not_found" }); return;
                }
                await Write(res,new { ok=true }); return;
            }
            if (path == "/wiki/entity" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                var root = body.RootElement;
                var message = store.SaveEntity(root.GetProperty("name").GetString() ?? "", root.GetProperty("kind").GetString() ?? "topic", root.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "");
                await Write(res, new { message }); return;
            }
            object result = path switch
            {
                "/health" => new { status="ok", service="tide" },
                "/search" => new { query=q["q"] ?? "", results=store.Search(q["q"] ?? "", q["since"] ?? "") },
                "/snapshots" => new { snapshots=(q["ids"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(store.Open).ToArray() },
                "/wiki/search" => new { query=q["q"] ?? "", results=store.Entities(q["q"] ?? "") },
                "/wiki/entities" => new { entities=store.ListEntities(q["q"] ?? "") },
                "/wiki/page" => new { name=q["slug"] ?? "", page=store.Entity((q["slug"] ?? "").Replace('-', ' ')) },
                "/chronicle" => new { level=q["level"] ?? "day", period=q["period"] ?? DateTime.Today.ToString("yyyy-MM-dd"), summary=store.Summarize(q["level"] ?? "day", q["period"] ?? DateTime.Today.ToString("yyyy-MM-dd")) },
                "/time/report" => new { report=store.TimeReport(q["from"] ?? DateTime.Today.ToString("yyyy-MM-dd"), q["to"] ?? DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")) },
                "/recent-activity" => new { report=store.TimeReport(DateTime.Now.AddMinutes(-(int.TryParse(q["minutes"], out var mins) ? mins : 30)).ToString("yyyy-MM-dd HH:mm:ss"), DateTime.Now.AddSeconds(1).ToString("yyyy-MM-dd HH:mm:ss")) },
                _ => new { error="not_found" }
            };
            if (path is not ("/health" or "/search" or "/snapshots" or "/wiki/search" or "/wiki/entities" or "/wiki/page" or "/chronicle" or "/time/report" or "/recent-activity")) res.StatusCode = 404;
            await Write(res, result);
        }
        catch (Exception e) { try { context.Response.StatusCode = 500; await Write(context.Response, new { error=e.Message }); } catch { } }
    }

    static async Task Write(HttpListenerResponse response, object value)
    {
        response.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }
}
