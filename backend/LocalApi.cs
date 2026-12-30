using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using System.Text.RegularExpressions;

static class LocalApi
{
    static readonly string Root = Store.DataDirectory;
    static readonly string TokenPath = Path.Combine(Root, "api-token");
    static readonly string PortPath = Path.Combine(Root, "effective-port");
    // The dashboard reads camelCase names; records such as EntityInfo would otherwise be sent as PascalCase.
    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static readonly string Version = typeof(LocalApi).Assembly.GetName().Version!.ToString(3);

    // The desktop program already holds the mark that Tide is running. Otherwise it is taken here.
    public static async Task Run(CancellationTokenSource shutdown, bool openPanel = false, FileStream? running = null)
    {
        Directory.CreateDirectory(Root);
        if (!File.Exists(Path.Combine(Root, "apps.txt")))
            File.WriteAllText(Path.Combine(Root, "paused.flag"), "1");

        // The address of the last time comes first, so that a page left open finds Tide again after an update.
        var ports = Enumerable.Range(3333, 68).ToList();
        if (File.Exists(PortPath) && int.TryParse(File.ReadAllText(PortPath), out var last) && ports.Remove(last)) ports.Insert(0, last);
        var (listener, port) = Listen(ports);
        var account = new Account();
        var auth = new DashboardAuth(port, account);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(TokenPath, token, new UTF8Encoding(false));
        File.WriteAllText(PortPath, port.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"Tide API dhe paneli lokal: http://127.0.0.1:{port}/");
        using var held = running ?? Daemon.Hold();
        _ = Task.Factory.StartNew(() => Meaning.ReadArchive(shutdown.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        _ = Task.Run(() => account.KeepReporting(shutdown.Token));
        if (openPanel) DesktopPanel.Open(port, auth.Ticket());
        var requests = new List<Task>();
        while (!shutdown.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync().WaitAsync(shutdown.Token); }
            catch (OperationCanceledException) { break; }
            // A slow request, such as a large deletion, must not hold up the others.
            requests.RemoveAll(x => x.IsCompleted);
            requests.Add(Task.Run(() => Handle(context, token, port, shutdown, auth)));
        }
        await Task.WhenAny(Task.WhenAll(requests), Task.Delay(TimeSpan.FromSeconds(10)));
        listener.Close();
    }

    static (HttpListener, int) Listen(List<int> ports)
    {
        foreach (var port in ports)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { listener.Start(); return (listener, port); }
            catch (HttpListenerException) { listener.Close(); }
        }
        throw new IOException("Të gjitha adresat e brendshme të Tide janë të zëna nga programe të tjera.");
    }

    static async Task Handle(HttpListenerContext context, string token, int port, CancellationTokenSource shutdown, DashboardAuth auth)
    {
        try
        {
            var req = context.Request; var res = context.Response;
            res.Headers["Cache-Control"] = "no-store";
            res.Headers["Referrer-Policy"] = "no-referrer";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'none'; style-src 'self' 'unsafe-inline'";
            // A web page can point its own name at this computer. Its requests then still carry that name.
            if (req.UserHostName != $"127.0.0.1:{port}" && req.UserHostName != $"localhost:{port}")
            { res.StatusCode = 403; await Write(res, new { error = "unknown_host" }); return; }
            var q = req.QueryString; var path = req.Url?.AbsolutePath.TrimEnd('/') ?? "";
            var asset = path is "" or "/auth/return/tide" ? "index.html" : path[1..];
            // Dashboard files are the only public paths with an extension.
            if (Regex.IsMatch(asset, @"^[A-Za-z-]+\.(html|css|js|svg|woff2|txt)$") &&
                Assembly.GetExecutingAssembly().GetManifestResourceStream("Tide.UI." + asset) is { } page)
            {
                using var stream = page;
                res.ContentType = Path.GetExtension(asset) switch {
                    ".css" => "text/css; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".svg" => "image/svg+xml",
                    ".woff2" => "font/woff2", ".txt" => "text/plain; charset=utf-8", _ => "text/html; charset=utf-8"
                };
                res.ContentLength64 = stream.Length;
                await stream.CopyToAsync(res.OutputStream);
                res.Close();
                return;
            }
            var header = req.Headers["Authorization"] ?? "";
            var key = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : "";
            if (path.StartsWith("/auth/", StringComparison.Ordinal))
            {
                object resultAuth;
                try { resultAuth = await auth.Handle(req, path, key); }
                catch (UnauthorizedAccessException) { res.StatusCode=401; resultAuth=new { error="unauthorized" }; }
                catch (RefusedException e) { res.StatusCode=409; resultAuth=new { error=e.Message }; }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
                { res.StatusCode=502; resultAuth=new { error="Nuk u lidhëm me faqen e Tide. Kontrollo internetin dhe provo sërish." }; }
                catch (Exception) { res.StatusCode=400; resultAuth=new { error="auth_failed" }; }
                await Write(res, resultAuth);
                return;
            }
            if (!auth.Valid(key) && !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(token)))
            { res.StatusCode = 401; await Write(res, new { error = "unauthorized" }); return; }
            if (path == "/ticket" && req.HttpMethod == "POST") { await Write(res, new { ticket=auth.Ticket() }); return; }
            using var store = new Store();
            if (path == "/find") store.CountSearch();
            if (path.StartsWith("/chat", StringComparison.Ordinal) && await ChatApi.Handle(context, store, path, shutdown.Token) is var (status, reply))
            {
                if (reply != null) { res.StatusCode = status; await Write(res, reply); }
                return;
            }
            if (path == "/setup/apps" && req.HttpMethod == "GET")
            {
#if !WINDOWS
                var running = Capture.Running();
                var known = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                    ["com.apple.TextEdit"]="TextEdit", ["com.apple.Safari"]="Safari",
                    ["com.google.Chrome"]="Google Chrome", ["com.microsoft.VSCode"]="Visual Studio Code",
                    ["com.apple.Notes"]="Notes", ["org.mozilla.firefox"]="Firefox"
                };
                foreach (var id in running) known.TryAdd(id,id);
#else
                var known = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
                    ["msedge"]="Microsoft Edge", ["chrome"]="Google Chrome", ["firefox"]="Firefox", ["brave"]="Brave",
                    ["code"]="Visual Studio Code", ["devenv"]="Visual Studio", ["slack"]="Slack", ["ms-teams"]="Microsoft Teams",
                    ["teams"]="Microsoft Teams (classic)", ["outlook"]="Outlook", ["winword"]="Word", ["excel"]="Excel",
                    ["notepad"]="Notepad", ["discord"]="Discord", ["zoom"]="Zoom", ["idea64"]="IntelliJ IDEA"
                };
                var running = Process.GetProcesses().Select(p=>{try{return p.ProcessName;}catch{return "";}}).Where(x=>x.Length>0).ToArray();
#endif
                var appFile = Path.Combine(Root, "apps.txt");
                var selected = File.Exists(appFile) ? File.ReadAllLines(appFile).Select(x=>x.Trim()).Where(x=>x.Length>0 && !x.StartsWith('#')).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var apps = known.Keys.Union(selected, StringComparer.OrdinalIgnoreCase).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(name=>new { name, label=known.GetValueOrDefault(name,name), selected=selected.Contains(name), running=running.Contains(name,StringComparer.OrdinalIgnoreCase) }).OrderBy(x=>x.label).ToArray();
                await Write(res, new { apps, configured=selected.Count>0, interval=CaptureSchedule.Interval, events=OperatingSystem.IsMacOS() }); return;
            }
            if (path == "/setup/apps" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                var apps = body.RootElement.GetProperty("apps").EnumerateArray().Select(x=>x.GetString()?.Trim() ?? "").Where(x=>Regex.IsMatch(x,@"^[a-zA-Z0-9_.-]{1,80}$")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var interval = body.RootElement.TryGetProperty("interval", out var value) ? value.GetInt32() : CaptureSchedule.Interval;
                if (interval is not (500 or 1000 or 5000))
                { res.StatusCode=400; await Write(res,new { error="Interval i pavlefshëm" }); return; }
                File.WriteAllLines(Path.Combine(Root,"apps.txt"),apps,new UTF8Encoding(false));
                if (apps.Length == 0) File.WriteAllText(Path.Combine(Root,"paused.flag"),"1");
                CaptureSchedule.Save(interval);
                await Write(res,new { message=$"U ruajtën {apps.Length} aplikacione." }); return;
            }
            if (path == "/home" && req.HttpMethod == "GET")
            {
                if (Date(q["day"]) is not { } day || day > DateTime.Today)
                { res.StatusCode=400; await Write(res, new {error="invalid_day"}); return; }
                await Write(res, store.Home(day)); return;
            }
            if (path == "/memories" && req.HttpMethod == "GET")
            {
                if (Date(q["before"]) is not { } newest)
                { res.StatusCode=400; await Write(res,new { error="invalid_day" }); return; }
                var (days, older) = store.MemoryDays(newest, Math.Clamp(int.TryParse(q["days"], out var count) ? count : 4, 1, 14), q["topic"]?.Trim() ?? "");
                await Write(res,new { days, older, storyteller=Store.HasModel }); return;
            }
            if (path == "/memory" && req.HttpMethod == "GET")
            {
                var memory = long.TryParse(q["id"], out var id) ? store.OpenMemory(id) : null;
                if (memory == null) { res.StatusCode=404; await Write(res,new { error="Ky kujtim nuk gjendet më." }); return; }
                await Write(res,memory); return;
            }
            if (path == "/memory/delete" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                await Write(res,new { captures=store.DeleteMemory(body.RootElement.GetProperty("id").GetInt64()) }); return;
            }
            if (path == "/time" && req.HttpMethod == "GET")
            {
                if (Date(q["from"]) is not { } first || Date(q["to"]) is not { } last || first > last)
                { res.StatusCode=400; await Write(res,new { error="invalid_day" }); return; }
                var (apps, days) = store.Time(first, last);
                await Write(res,new { apps, days }); return;
            }
            if (path == "/counts" && req.HttpMethod == "GET")
            {
                var today = DateOnly.FromDateTime(DateTime.Today);
                await Write(res,new { version=Version, days=store.Counts(today.AddDays(-13), today) }); return;
            }
            if (path == "/tasks" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                var input=body.RootElement;
                var ok=store.ChangeTask(input.GetProperty("action").GetString() ?? "",
                    input.TryGetProperty("id",out var id) ? id.GetInt64() : 0,
                    input.TryGetProperty("title",out var title) ? title.GetString()?.Trim() ?? "" : "");
                if (!ok) res.StatusCode=400;
                await Write(res,new {ok}); return;
            }
            if (path == "/control/state" || (path == "/control/resume" && req.HttpMethod == "POST"))
            {
                var file = Path.Combine(Root, "apps.txt");
                var configured = File.Exists(file) && File.ReadLines(file).Any(line =>
                    !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#') &&
                    (!OperatingSystem.IsMacOS() || line.Contains('.')));
                var resume = path == "/control/resume";
                var pause = Path.Combine(Root,"paused.flag");
                var permitted = true;
#if !WINDOWS
                if (configured) permitted = Capture.HasPermission(resume);
#endif
                if (resume && configured && permitted) { File.Delete(pause); CaptureSchedule.Changed.Set(); }
                await Write(res,new { ok=!resume || (configured && permitted), paused=File.Exists(pause), configured, permitted, running=true });
                return;
            }
            if (path.StartsWith("/control/",StringComparison.Ordinal) && req.HttpMethod == "POST")
            {
                switch(path)
                {
                    case "/control/pause": File.WriteAllText(Path.Combine(Root,"paused.flag"),"1"); CaptureSchedule.Changed.Set(); break;
                    case "/control/stop": shutdown.Cancel(); break;
                    default: res.StatusCode=404; await Write(res,new { error="not_found" }); return;
                }
                await Write(res,new { ok=true }); return;
            }
            if (path == "/privacy")
            {
                if (req.HttpMethod == "POST")
                {
                    using var body = await JsonDocument.ParseAsync(req.InputStream);
                    var days = body.RootElement.GetProperty("retentionDays").GetInt32();
                    var sites = body.RootElement.GetProperty("sites").EnumerateArray().Select(x=>x.GetString() ?? "").ToArray();
                    if (!CapturePolicy.RetentionChoices.Contains(days))
                    { res.StatusCode=400; await Write(res,new { error="Afat ruajtjeje i pavlefshëm." }); return; }
                    if (CapturePolicy.SaveSites(sites) is { } unreadable)
                    { res.StatusCode=400; await Write(res,new { error=$"Kjo faqe nuk kuptohet: {unreadable}" }); return; }
                    CapturePolicy.SaveRetention(days);
                    store.ApplyRetention(days); // The person has just agreed to it, so it does not wait for the hourly cleanup.
                }
                await Write(res,new { sites=CapturePolicy.Sites, retentionDays=CapturePolicy.RetentionDays }); return;
            }
            if (path is "/archive/count" or "/archive/delete" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                if (Date(body.RootElement.GetProperty("from").GetString()) is not { } first || Date(body.RootElement.GetProperty("to").GetString()) is not { } last || first > last)
                { res.StatusCode=400; await Write(res,new { error="Zgjidh një periudhë të vlefshme." }); return; }
                await Write(res,new { captures = path == "/archive/count" ? store.CountPeriod(first,last) : store.DeletePeriod(first,last) }); return;
            }
            if (path is "/meaning" or "/meaning/install" or "/meaning/remove" && req.HttpMethod == (path == "/meaning" ? "GET" : "POST"))
            {
                if (path == "/meaning/install") Meaning.Install();
                if (path == "/meaning/remove") Meaning.Remove(store);
                await Write(res,Meaning.State(store)); return;
            }
            if (path is "/app" or "/app/look" or "/app/restart")
            {
#if WINDOWS
                if (req.HttpMethod == "POST" && Updates.Installed)
                {
                    using var body = await JsonDocument.ParseAsync(req.InputStream);
                    if (body.RootElement.TryGetProperty("autostart", out var start)) Autostart.Set(start.GetBoolean());
                    if (body.RootElement.TryGetProperty("updates", out var updates)) Updates.Allowed = updates.GetBoolean();
                    if (path == "/app/look") _ = Updates.Look();
                    if (path == "/app/restart") Updates.Restart(shutdown);
                }
                await Write(res,Updates.State); return;
#else
                await Write(res,new { version=Version, installed=false }); return;
#endif
            }
            if (path == "/wiki/entity" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                var root = body.RootElement;
                var message = store.SaveEntity(root.GetProperty("name").GetString() ?? "", root.GetProperty("kind").GetString() ?? "topic", root.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "");
                await Write(res, new { message }); return;
            }
            if (path == "/wiki/topic/delete" && req.HttpMethod == "POST")
            {
                using var body = await JsonDocument.ParseAsync(req.InputStream);
                await Write(res,new { ok=store.DeleteTopic(body.RootElement.GetProperty("name").GetString() ?? "") }); return;
            }
            object? result = path switch
            {
                "/health" => new { status="ok", service="tide" },
                "/search" => new { query=q["q"] ?? "", results=store.Search(q["q"] ?? "", q["since"] ?? "", Meaning.Of(q["q"] ?? "")) },
                "/find" => new { findings=store.Find(q["q"] ?? "", Meaning.Of(q["q"] ?? "")), words=store.Forms(q["q"] ?? ""), meaning=Meaning.Installed },
                "/archive/older" => new { captures=store.CountOlder(int.TryParse(q["days"], out var days) ? days : 0) },
                "/wiki/topics" => new { topics=store.Topics() },
                "/snapshots" => new { snapshots=(q["ids"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(store.Open).ToArray() },
                "/wiki/search" => new { query=q["q"] ?? "", results=store.Entities(q["q"] ?? "") },
                "/wiki/entities" => new { entities=store.ListEntities(q["q"] ?? "") },
                "/wiki/page" when q["name"] is { Length: > 0 } name => new { name, page=store.Entity(name) },
                "/wiki/page" => new { name=q["slug"] ?? "", page=store.Entity((q["slug"] ?? "").Replace('-', ' ')) },
                "/chronicle" => new { level=q["level"] ?? "day", period=q["period"] ?? DateTime.Today.ToString("yyyy-MM-dd"), summary=store.Summarize(q["level"] ?? "day", q["period"] ?? DateTime.Today.ToString("yyyy-MM-dd")) },
                "/time/report" => new { report=store.TimeReport(q["from"] ?? DateTime.Today.ToString("yyyy-MM-dd"), q["to"] ?? DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")) },
                "/recent-activity" => new { report=store.TimeReport(DateTime.Now.AddMinutes(-(int.TryParse(q["minutes"], out var mins) ? mins : 30)).ToString("yyyy-MM-dd HH:mm:ss"), DateTime.Now.AddSeconds(1).ToString("yyyy-MM-dd HH:mm:ss")) },
                _ => null
            };
            if (result == null) res.StatusCode = 404;
            await Write(res, result ?? new { error="not_found" });
        }
        catch (Exception e) { try { context.Response.StatusCode = 500; await Write(context.Response, new { error=e.Message }); } catch { } }
    }

    static DateTime? Date(string? text) => DateTime.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.None, out var day) ? day : null;

    static async Task Write(HttpListenerResponse response, object value)
    {
        response.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }
}
