using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

public sealed class RunningApi : IDisposable
{
    readonly CancellationTokenSource shutdown = new();
    readonly HttpListener blocker = new();
    readonly Task server;
    public HttpClient Client { get; }
    public string Token { get; }

    public RunningApi()
    {
        // Another program, such as Goldfish, may already own the first port.
        blocker.Prefixes.Add("http://127.0.0.1:3333/");
        try { blocker.Start(); } catch (HttpListenerException) { }
        server = LocalApi.Run(shutdown);
        Token = File.ReadAllText(Path.Combine(Store.DataDirectory, "api-token"));
        Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{File.ReadAllText(Path.Combine(Store.DataDirectory, "effective-port"))}") };
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }

    public void Dispose()
    {
        shutdown.Cancel();
        server.Wait(TimeSpan.FromSeconds(5));
        Client.Dispose();
        try { blocker.Close(); } catch (ObjectDisposedException) { }
    }
}

[Collection("settings")]
public class LocalApiTests(RunningApi api) : IClassFixture<RunningApi>
{
    [Fact]
    public void Dashboard_starts_when_the_first_port_is_taken() => Assert.NotEqual(3333, api.Client.BaseAddress!.Port);

    [Fact]
    public async Task Entities_use_the_names_the_dashboard_reads()
    {
        await api.Client.PostAsJsonAsync("/wiki/entity", new { name = "Tide-Cloud", kind = "project", summary = "Portali" });

        var data = await api.Client.GetFromJsonAsync<JsonObject>("/wiki/entities?q=Tide-Cloud");

        var entity = Assert.Single(data!["entities"]!.AsArray())!.AsObject();
        Assert.Equal(["name", "kind", "summary", "firstSeen", "lastSeen", "snapshotCount"], entity.Select(x => x.Key));
    }

    [Theory]
    [InlineData("Projekti-Alfa")]
    [InlineData("Çlirim Hoxha")]
    public async Task Entity_page_opens_by_exact_name(string name)
    {
        using (var store = new Store()) store.Add("code", "Shënime " + name, $"Takim për {name} nesër");
        await api.Client.PostAsJsonAsync("/wiki/entity", new { name, kind = "topic", summary = "" });

        var data = await api.Client.GetFromJsonAsync<JsonObject>("/wiki/page?name=" + Uri.EscapeDataString(name));

        Assert.Contains($"Takim për {name}", (string)data!["page"]!);
    }

    [Theory]
    [InlineData("/search?q=x")]
    [InlineData("/wiki/entities")]
    [InlineData("/snapshots?ids=1")]
    [InlineData("/memories?before=2026-12-14")]
    [InlineData("/memory?id=1")]
    [InlineData("/find?q=x")]
    [InlineData("/time?from=2026-12-14&to=2026-12-14")]
    [InlineData("/wiki/topics")]
    [InlineData("/meaning")]
    [InlineData("/app")]
    public async Task Archive_requires_the_token(string path)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/app.js")]
    [InlineData("/auth.js")]
    public async Task Public_files_do_not_contain_the_token(string path)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        Assert.DoesNotContain(api.Token, await anonymous.GetStringAsync(path));
    }

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/style.css", "text/css")]
    [InlineData("/app.js", "text/javascript")]
    [InlineData("/sea.js", "text/javascript")]
    [InlineData("/icon.svg", "image/svg+xml")]
    [InlineData("/young-serif.woff2", "font/woff2")]
    public async Task Dashboard_needs_nothing_from_the_internet(string path, string type)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        var response = await anonymous.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(type, response.Content.Headers.ContentType!.MediaType);
        if (type.StartsWith("text/")) Assert.DoesNotMatch(@"(?:src|href|url|import|from)\s*[=(]?\s*[""']?https?://", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    [InlineData("/auth/status")]
    public async Task A_page_that_points_its_own_name_here_gets_nothing(string path)
    {
        async Task<HttpStatusCode> Ask(string host)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { Host = host } };
            return (await api.Client.SendAsync(request)).StatusCode;
        }
        var port = api.Client.BaseAddress!.Port;
        Assert.Equal(HttpStatusCode.Forbidden, await Ask("evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, await Ask($"evil.example:{port}"));
        Assert.Equal(HttpStatusCode.OK, await Ask($"localhost:{port}"));
    }

    [Fact]
    public async Task A_slow_request_does_not_hold_up_the_others()
    {
        Task<HttpResponseMessage> slow;
        using (var db = new SqliteConnection($"Data Source={Path.Combine(Store.DataDirectory, "tide.db")};Pooling=False"))
        {
            db.Open();
            using var writing = db.BeginTransaction();
            slow = api.Client.PostAsJsonAsync("/tasks", new { action = "add", title = "Pret arkivin" });
            for (var i = 0; i < 5; i++) (await api.Client.GetAsync("/wiki/topics").WaitAsync(TimeSpan.FromSeconds(5))).EnsureSuccessStatusCode();
            Assert.False(slow.IsCompleted);
        }
        (await slow).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Search_says_which_words_to_mark()
    {
        using (var store = new Store()) store.Add("code", "Udhëtimi", "Rrugët e Zyxmarës dhe plazhi");
        var data = await api.Client.GetFromJsonAsync<JsonObject>("/find?q=" + Uri.EscapeDataString("te Zyxmarën"));
        Assert.Equal("Udhëtimi", (string)Assert.Single(data!["findings"]!.AsArray())!["title"]!);
        Assert.Equal(["zyxmaren", "zyxmares"], data["words"]!.AsArray().Select(x => (string)x!));
    }

    // Claude and the command line are separate programs, so they ask this one. A model that cannot be opened must not stop the search.
    [Fact]
    public async Task Other_programs_ask_the_running_Tide_even_when_the_model_is_broken()
    {
        using (var store = new Store()) store.Add("code", "Vetëm te Tide që punon", "zyxdaemon");
        using var elsewhere = new TestArchive();
        Assert.Equal("Asnje rezultat.", Daemon.Search(elsewhere.Store, "zyxdaemon"));
        var folder = Directory.CreateDirectory(Path.Combine(Store.DataDirectory, "model")).FullName;
        foreach (var name in new[] { LanguageModel.Vocabulary, LanguageModel.Network }) File.WriteAllText(Path.Combine(folder, name), "jo model");
        try
        {
            Assert.Contains("Vetëm te Tide që punon", Daemon.Search(elsewhere.Store, "zyxdaemon"));
            Assert.NotEqual("", (string)(await api.Client.GetFromJsonAsync<JsonObject>("/meaning"))!["problem"]!);
        }
        finally { await api.Client.PostAsJsonAsync("/meaning/remove", new { }); }
        var state = await api.Client.GetFromJsonAsync<JsonObject>("/meaning");
        Assert.Equal((false, ""), ((bool)state!["installed"]!, (string)state["problem"]!));
    }

    [Fact]
    public async Task Memory_is_listed_opened_and_deleted()
    {
        using (var store = new Store()) store.Add("code", "Kujtim për API", "zyxapi teksti");
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var listed = await api.Client.GetFromJsonAsync<JsonObject>($"/memories?before={today}&days=1");
        var memory = listed!["days"]![0]!["memories"]!.AsArray().Single(x => (string)x!["title"]! == "Kujtim për API")!;
        Assert.Equal(["id", "app", "title", "from", "to", "captures"], memory.AsObject().Select(x => x.Key));

        var opened = await api.Client.GetFromJsonAsync<JsonObject>($"/memory?id={memory["id"]}");
        Assert.Equal("zyxapi teksti", (string)opened!["body"]!);

        var deleted = await (await api.Client.PostAsJsonAsync("/memory/delete", new { id = (long)memory["id"]! })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(1, (int)deleted!["captures"]!);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/memory?id={memory["id"]}")).StatusCode);
    }

    [Theory]
    [InlineData("/memories")]
    [InlineData("/time?from=2026-12-15&to=2026-12-14")]
    public async Task Unclear_dates_are_refused(string path) => Assert.Equal(HttpStatusCode.BadRequest, (await api.Client.GetAsync(path)).StatusCode);

    [Theory]
    [InlineData("/nothing")]
    [InlineData("/missing.js")]
    public async Task Unknown_path_is_not_found(string path) => Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync(path)).StatusCode);

    [Fact]
    public async Task Counts_for_a_tester_hold_only_numbers()
    {
        var data = await api.Client.GetFromJsonAsync<JsonObject>("/counts");
        var days = data!["days"]!.AsArray();
        Assert.Equal(14, days.Count);
        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd"), (string)days[^1]!["day"]!);
        Assert.All(days, x => Assert.Equal(["day", "minutes", "searches"], x!.AsObject().Select(y => y.Key)));
    }

    [Fact]
    public async Task Privacy_settings_are_saved_and_checked()
    {
        var saved = await api.Client.PostAsJsonAsync("/privacy", new { sites = new[] { "https://spitali.al/x" }, retentionDays = 90 });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var data = await api.Client.GetFromJsonAsync<JsonObject>("/privacy");
        Assert.Equal("spitali.al", (string)Assert.Single(data!["sites"]!.AsArray())!);
        Assert.Equal(90, (int)data["retentionDays"]!);

        Assert.Equal(HttpStatusCode.BadRequest, (await api.Client.PostAsJsonAsync("/privacy", new { sites = new[] { "dy fjalë" }, retentionDays = 90 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Client.PostAsJsonAsync("/privacy", new { sites = Array.Empty<string>(), retentionDays = 7 })).StatusCode);
        Assert.Equal(90, CapturePolicy.RetentionDays);
        CapturePolicy.SaveRetention(0);
    }

    [Fact]
    public async Task Shorter_retention_erases_old_captures_at_once()
    {
        using var archive = new TestArchive(Store.DataDirectory, keep: true);
        archive.AddCapture(DateTime.Today.AddDays(-40), "code", "Shumë i vjetër", "zyxretention");
        Assert.Equal(1, (int)(await api.Client.GetFromJsonAsync<JsonObject>("/archive/older?days=30"))!["captures"]!);
        (await api.Client.PostAsJsonAsync("/privacy", new { sites = Array.Empty<string>(), retentionDays = 30 })).EnsureSuccessStatusCode();
        Assert.Equal(0, (int)(await api.Client.GetFromJsonAsync<JsonObject>("/archive/older?days=30"))!["captures"]!);
        Assert.DoesNotContain("zyxretention", archive.Bytes());
        CapturePolicy.SaveRetention(0);
    }

    [Theory]
    [InlineData("2026-12-20", "2026-12-19")]
    [InlineData("", "2026-12-19")]
    [InlineData("2026-13-01", "2026-13-02")]
    public async Task Unclear_period_deletes_nothing(string from, string to) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Client.PostAsJsonAsync("/archive/delete", new { from, to })).StatusCode);

    [Fact]
    public async Task Period_is_counted_before_it_is_deleted()
    {
        using (var store = new Store()) store.Add("code", "Për fshirje", "zyxdelete");
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var counted = await (await api.Client.PostAsJsonAsync("/archive/count", new { from = today, to = today })).Content.ReadFromJsonAsync<JsonObject>();
        var deleted = await (await api.Client.PostAsJsonAsync("/archive/delete", new { from = today, to = today })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.True((long)counted!["captures"]! > 0);
        Assert.Equal((long)counted["captures"]!, (long)deleted!["captures"]!);
    }
}
