using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Answers like the portal and remembers everything Tide sent to it.
sealed class PretendPortal : IDisposable
{
    readonly HttpListener listener = new();
    public string Address { get; }
    public (string UserId, string Email) Person = ("u1", "ana@example.invalid");
    public HttpStatusCode UsageAnswer = HttpStatusCode.NoContent;
    public ConcurrentQueue<JsonObject> Connected { get; } = new();
    public BlockingCollection<(string Key, JsonObject Body)> Reports { get; } = new();

    public PretendPortal()
    {
        var port = new Random().Next(42000, 48000);
        Address = $"http://127.0.0.1:{port}";
        listener.Prefixes.Add(Address + "/");
        listener.Start();
        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                var context = await listener.GetContextAsync();
                var body = JsonNode.Parse(context.Request.InputStream)!.AsObject();
                if (context.Request.Url!.AbsolutePath == "/api/connect")
                {
                    Connected.Enqueue(body);
                    context.Response.ContentType = "application/json";
                    context.Response.OutputStream.Write(JsonSerializer.SerializeToUtf8Bytes(new { token = "key-" + Connected.Count, userId = Person.UserId, email = Person.Email }));
                }
                else
                {
                    context.Response.StatusCode = (int)UsageAnswer;
                    Reports.Add((context.Request.Headers["Authorization"]!, body));
                }
                context.Response.Close();
            }
        });
    }

    public JsonObject NextReport()
    {
        Assert.True(Reports.TryTake(out var report, TimeSpan.FromSeconds(10)), "Tide sent no counts.");
        return report.Body;
    }

    public void Dispose() => listener.Close();
}

[Collection("settings")]
public sealed class AccountTests : IDisposable
{
    readonly PretendPortal portal = new();
    RunningApi? api;
    HttpClient? page;

    public AccountTests()
    {
        Forget();
        Environment.SetEnvironmentVariable("TIDE_PORTAL", portal.Address);
    }

    public void Dispose()
    {
        page?.Dispose();
        api?.Dispose();
        Environment.SetEnvironmentVariable("TIDE_PORTAL", null);
        portal.Dispose();
        Forget();
    }

    static void Forget()
    {
        foreach (var name in new[] { "account.json", "sessions.json" }) File.Delete(Path.Combine(Store.DataDirectory, name));
        using var store = new Store();
        store.Wipe();
    }

    // The page as the browser has it: the right origin, and a session once Tide opened it.
    async Task<HttpClient> Page(string? session = null)
    {
        api ??= new RunningApi();
        page = new HttpClient { BaseAddress = api.Client.BaseAddress };
        page.DefaultRequestHeaders.Add("Origin", api.Client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        if (session == null)
        {
            var ticket = (string)(await Json(await api.Client.PostAsync("/ticket", null)))["ticket"]!;
            session = (string)(await Json(await Post("/auth/open", new { ticket })))["session"]!;
        }
        page.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session);
        return page;
    }

    async Task<HttpResponseMessage> Post(string path, object body)
    {
        var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body));
        content.Headers.ContentType = new("application/json");
        return await page!.PostAsync(path, content);
    }

    static async Task<JsonObject> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    async Task<bool> Inside() => (await page!.GetAsync("/health")).IsSuccessStatusCode;

    async Task<HttpResponseMessage> SignIn()
    {
        var url = new Uri((string)(await Json(await Post("/auth/start", new { isNew = false })))["url"]!);
        Assert.Equal(portal.Address + "/Connect", url.GetLeftPart(UriPartial.Path));
        var asked = url.Query.TrimStart('?').Split('&').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);
        Assert.Equal(api!.Client.BaseAddress!.Port.ToString(), asked["port"]);
        var answer = await Post("/auth/finish", new { state = asked["state"], code = "nje-here" });
        var sent = portal.Connected.Last();
        Assert.Equal("nje-here", (string)sent["code"]!);
        Assert.Equal(asked["challenge"], Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes((string)sent["verifier"]!))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        // The same answer from the portal cannot be used again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/finish", new { state = asked["state"], code = "nje-here" })).StatusCode);
        return answer;
    }

    [Fact]
    public async Task Dashboard_opens_only_with_a_ticket_from_tide_and_after_signing_in()
    {
        await Page();
        Assert.Equal(HttpStatusCode.Unauthorized, (await page!.PostAsync("/ticket", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/open", new { ticket = "i-shpikur" })).StatusCode);
        Assert.False(await Inside());
        var before = await page.GetFromJsonAsync<JsonObject>("/auth/status");
        Assert.True((bool)before!["known"]!);
        Assert.False((bool)before["signedIn"]!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/finish", new { state = "tjeter", code = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/counts", new { on = false })).StatusCode);

        var after = await Json(await SignIn());
        Assert.Equal("ana@example.invalid", (string)after["email"]!);
        Assert.True((bool)after["signedIn"]!);
        Assert.True(await Inside());
        Assert.StartsWith("/Register?ReturnUrl=%2FConnect", new Uri((string)(await Json(await Post("/auth/start", new { isNew = true })))["url"]!).PathAndQuery);
    }

    [Fact]
    public async Task Ticket_opens_the_dashboard_once()
    {
        await Page();
        var ticket = (string)(await Json(await api!.Client.PostAsync("/ticket", null)))["ticket"]!;
        Assert.Equal(HttpStatusCode.OK, (await Post("/auth/open", new { ticket })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/open", new { ticket })).StatusCode);
    }

    [Fact]
    public async Task Open_page_survives_a_restart_of_tide()
    {
        await Page();
        await SignIn();
        var session = page!.DefaultRequestHeaders.Authorization!.Parameter;
        api!.Dispose();
        api = null;
        Assert.DoesNotContain(session!, File.ReadAllText(Path.Combine(Store.DataDirectory, "sessions.json")));
        await Page(session);
        Assert.True(await Inside());
    }

    [Fact]
    public async Task Archive_stays_with_its_account_until_the_person_changes_it()
    {
        await Page();
        await SignIn();
        await Post("/auth/logout", new { forget = false });
        Assert.False(await Inside());

        portal.Person = ("u2", "beni@example.invalid");
        var refused = await SignIn();
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("ana@example.invalid", (string)(await Json(refused))["error"]!);
        Assert.False(await Inside());

        portal.Person = ("u1", "ana@example.invalid");
        await SignIn();
        Assert.True(await Inside());
        await Post("/auth/logout", new { forget = true });
        portal.Person = ("u2", "beni@example.invalid");
        await SignIn();
        Assert.True(await Inside());
    }

    [Fact]
    public async Task Only_counts_leave_the_computer()
    {
        using (var store = new Store())
        {
            store.Add("sekret-app", "Titull sekret", "tekst sekret", "https://sekret.example");
            store.TrackActivity("sekret-app", 600);
        }
        await Page();
        await SignIn();
        portal.NextReport();
        await page!.GetAsync("/find?q=fjala-sekrete");
        await page.GetAsync("/find?q=fjala-sekrete");
        await Post("/auth/counts", new { on = false });
        await Post("/auth/counts", new { on = true });

        var report = portal.NextReport();
        Assert.Equal(["version", "days"], report.Select(x => x.Key));
        Assert.DoesNotContain("sekret", report.ToJsonString());
        var day = Assert.Single(report["days"]!.AsArray())!.AsObject();
        Assert.Equal(["day", "minutes", "searches"], day.Select(x => x.Key));
        Assert.Equal((DateTime.Today.ToString("yyyy-MM-dd"), 10, 2), ((string)day["day"]!, (int)day["minutes"]!, (int)day["searches"]!));
        Assert.DoesNotContain("sekret", portal.Connected.Single().ToJsonString());
    }

    [Fact]
    public async Task Nothing_is_sent_while_the_counts_are_off_or_the_person_is_signed_out()
    {
        await Page();
        await SignIn();
        portal.NextReport();
        await Post("/auth/counts", new { on = false });
        var account = new Account();
        await account.Report();
        await Post("/auth/logout", new { forget = false });
        await SignIn();
        Assert.False((bool)(await page!.GetFromJsonAsync<JsonObject>("/auth/status"))!["counts"]!);
        await new Account().Report();
        Assert.False(portal.Reports.TryTake(out _, TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task Computer_disconnected_in_the_portal_must_sign_in_again()
    {
        await Page();
        portal.UsageAnswer = HttpStatusCode.Unauthorized;
        await SignIn();
        portal.NextReport();
        for (var i = 0; i < 50 && await Inside(); i++) await Task.Delay(50);
        Assert.False(await Inside());
        portal.UsageAnswer = HttpStatusCode.NoContent;
        await SignIn();
        Assert.True(await Inside());
    }

    [Fact]
    public async Task Portal_that_does_not_answer_says_so_and_changes_nothing()
    {
        await Page();
        var url = new Uri((string)(await Json(await Post("/auth/start", new { isNew = false })))["url"]!);
        var state = System.Text.RegularExpressions.Regex.Match(url.Query, "state=([^&]+)").Groups[1].Value;
        portal.Dispose();
        var answer = await Post("/auth/finish", new { state, code = "x" });
        Assert.Equal(HttpStatusCode.BadGateway, answer.StatusCode);
        Assert.Contains("internetin", (string)(await Json(answer))["error"]!);
        Assert.False(File.Exists(Path.Combine(Store.DataDirectory, "account.json")));
    }

    [Theory]
    [InlineData("http://example.invalid")]
    [InlineData("portal")]
    public void Portal_without_a_secure_connection_is_refused(string address)
    {
        Environment.SetEnvironmentVariable("TIDE_PORTAL", address);
        Assert.Throws<InvalidDataException>(() => new Account());
    }

    [Fact]
    public async Task Without_a_portal_the_ticket_is_enough()
    {
        Environment.SetEnvironmentVariable("TIDE_PORTAL", "");
        File.WriteAllText(Path.Combine(Store.DataDirectory, "account.json"), """{"Provider":"google","ClientId":"x","Secret":"y","Subject":"z"}"""); // From an earlier version.
        await Page();
        Assert.True(await Inside());
        Assert.False((bool)(await page!.GetFromJsonAsync<JsonObject>("/auth/status"))!["accounts"]!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post("/auth/start", new { isNew = false })).StatusCode);
    }
}

public class CountTests
{
    [Fact]
    public void Counts_cover_every_day_and_disappear_with_the_archive()
    {
        using var archive = new TestArchive();
        var today = DateOnly.FromDateTime(DateTime.Today);
        archive.Execute($"INSERT INTO activity(app,started_at,ended_at,seconds) VALUES('a','{today.AddDays(-2):yyyy-MM-dd} 10:00:00','x',3599),('b','{today.AddDays(-2):yyyy-MM-dd} 12:00:00','x',61),('c','{today.AddDays(-1):yyyy-MM-dd} 00:00:00','x',999999)");
        archive.Store.CountSearch();
        archive.Store.CountSearch();
        Assert.Equal([new(today.AddDays(-2), 61, 0), new(today.AddDays(-1), 1440, 0), new(today, 0, 2)], archive.Store.Counts(today.AddDays(-2), today));
        archive.Store.Wipe();
        Assert.All(archive.Store.Counts(today.AddDays(-2), today), x => Assert.Equal((0, 0), (x.Minutes, x.Searches)));
    }
}
