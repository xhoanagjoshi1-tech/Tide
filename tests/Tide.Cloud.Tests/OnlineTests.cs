using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Tide.Cloud.Services;

namespace Tide.Cloud.Tests;

// The portal as people on the internet meet it: behind a tunnel, restarted, and tried too often.
public sealed class OnlineTests : IDisposable
{
    const string Address = "https://tide.example.invalid";
    readonly string folder = Directory.CreateTempSubdirectory("tide-online-").FullName;

    // Asks the way a tunnel does: plain http on this computer, with the real scheme and visitor in the headers.
    static HttpClient Tunnel(CloudSite site, string visitor = "203.0.113.7", string scheme = "https", string host = "tide.example.invalid")
    {
        var browser = site.CreateClient(new() { BaseAddress = new Uri($"http://{host}"), AllowAutoRedirect = false, HandleCookies = false });
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", visitor);
        browser.DefaultRequestHeaders.Add("X-Forwarded-Proto", scheme);
        return browser;
    }

    static async Task<HttpResponseMessage> Post(HttpClient browser, string path, params (string Name, string Value)[] fields)
    {
        var page = await browser.GetAsync(path);
        page.EnsureSuccessStatusCode();
        var token = System.Text.RegularExpressions.Regex.Match(await page.Content.ReadAsStringAsync(), "__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields.Select(x => KeyValuePair.Create(x.Name, x.Value)).Append(new("__RequestVerificationToken", token))) };
        request.Headers.Add("Cookie", string.Join("; ", page.Headers.GetValues("Set-Cookie").Select(x => x.Split(';')[0])));
        return await browser.SendAsync(request);
    }

    [Fact]
    public async Task Links_carry_the_public_address()
    {
        using var site = new CloudSite { Settings = { ["Portal:Address"] = Address } };
        var browser = Tunnel(site);
        var email = $"{Guid.NewGuid():N}@example.invalid";
        var answer = await Post(browser, "/Register", ("Input.Email", email), ("Input.Password", CloudSite.Password), ("Input.ConfirmPassword", CloudSite.Password));
        Assert.Equal("/RegisterConfirmation", answer.Headers.Location?.ToString());
        Assert.All(answer.Headers.GetValues("Set-Cookie"), cookie => Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith(Address + "/VerifyEmail?", Assert.Single(site.Mail.LinksFor(email)));

        var leave = await CloudSite.Submit(site.CreateClient(new() { BaseAddress = new Uri(Address), AllowAutoRedirect = false }), "/Login", "/ExternalLogin");
        Assert.Equal(Address + "/signin-google", QueryHelpers.ParseQuery(leave.Headers.Location!.Query)["redirect_uri"]);
    }

    [Theory]
    [InlineData("http", "tide.example.invalid")]
    [InlineData("https", "tjeter.example.invalid")]
    [InlineData("http", "localhost")]
    public async Task Any_other_way_in_leads_to_the_public_address(string scheme, string host)
    {
        using var site = new CloudSite { Settings = { ["Portal:Address"] = Address } };
        var browser = Tunnel(site, scheme: scheme, host: host);
        Assert.Equal(Address + "/Login?ReturnUrl=%2FAdmin", (await browser.GetAsync("/Login?ReturnUrl=%2FAdmin")).Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/ForgotPassword", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/health")).StatusCode);
    }

    [Theory]
    [InlineData("http://tide.example.invalid")]
    [InlineData("tide.example.invalid")]
    [InlineData("https://tide.example.invalid/portali")]
    public void Address_that_would_break_links_stops_the_start(string address)
    {
        using var site = new CloudSite { Settings = { ["Portal:Address"] = address } };
        Assert.ThrowsAny<InvalidOperationException>(() => site.CreateClient());
    }

    [Fact]
    public async Task People_stay_signed_in_after_a_restart()
    {
        string cookie;
        using (var before = new CloudSite { Settings = { ["Portal:Folder"] = folder } })
        {
            var user = await before.CreateUser();
            var answer = await CloudSite.SignIn(before.Browser(), user);
            cookie = answer.Headers.GetValues("Set-Cookie").Single(x => x.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0];
        }
        using var after = new CloudSite { Settings = { ["Portal:Folder"] = folder } };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account");
        request.Headers.Add("Cookie", cookie);
        using var browser = after.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(request)).StatusCode);
        Assert.True(File.Exists(Path.Combine(folder, "portal.db")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(folder, "keys"), "*.xml"));
    }

    [Fact]
    public async Task Settings_come_from_the_folder()
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ "Portal": { "Address": "{{Address}}" } }""");
        using var site = new CloudSite { Settings = { ["Portal:Folder"] = folder } };
        Assert.Equal(Address + "/Login", (await Tunnel(site, scheme: "http").GetAsync("/Login")).Headers.Location?.ToString());
    }

    [Fact]
    public async Task Guessing_is_stopped_for_that_visitor_only()
    {
        using var site = new CloudSite { Settings = { ["Portal:Address"] = Address, ["Limits:AttemptsPerMinute"] = "3" } };
        var guess = new[] { ("Input.Email", "dikush@example.invalid"), ("Input.Password", "gabim") };
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Post(Tunnel(site), "/Login", guess)).StatusCode);

        // A made-up earlier visitor and another spelling of the page do not help.
        foreach (var (visitor, path) in new[] { ("203.0.113.7", "/Login"), ("198.51.100.1, 203.0.113.7", "/login/") })
        {
            var stopped = await Post(Tunnel(site, visitor), path, guess);
            Assert.Equal(HttpStatusCode.TooManyRequests, stopped.StatusCode);
            Assert.InRange(stopped.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
            Assert.Contains("Prit pak dhe provo sërish.", WebUtility.HtmlDecode(await stopped.Content.ReadAsStringAsync()));
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Tunnel(site).PostAsync("/api/connect", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Tunnel(site).GetAsync("/Login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(Tunnel(site, "203.0.113.8"), "/Login", guess)).StatusCode);
    }

    [Fact]
    public async Task Emails_are_limited_by_the_hour_and_by_the_person()
    {
        using var site = new CloudSite { Settings = { ["Portal:Address"] = Address, ["Limits:EmailsPerHour"] = "3" } };
        var user = await site.CreateUser();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Redirect, (await Post(Tunnel(site), "/ForgotPassword", ("Input.Email", user.Email!))).StatusCode);
        Assert.Single(site.Mail.LinksFor(user.Email!));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(Tunnel(site), "/ResendVerification", ("Input.Email", user.Email!))).StatusCode);
    }

    [Theory]
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff::9", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    public void Visitor_is_a_home_not_a_single_address(string one, string other, bool same) =>
        Assert.Equal(same, RequestLimits.Visitor(IPAddress.Parse(one)) == RequestLimits.Visitor(IPAddress.Parse(other)));

    [Fact]
    public async Task Missing_page_answers_in_words()
    {
        using var site = new CloudSite();
        var answer = await site.Browser().GetAsync("/nuk-ka");
        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        Assert.Contains("Kjo faqe nuk gjendet", await answer.Content.ReadAsStringAsync());
        var tide = await site.Browser().PostAsync("/api/usage", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal((HttpStatusCode.Unauthorized, ""), (tide.StatusCode, await tide.Content.ReadAsStringAsync()));
    }

    [Fact]
    public void Backup_is_daily_checked_and_kept_for_two_weeks()
    {
        var database = Path.Combine(folder, "portal.db");
        Ask(database, "PRAGMA journal_mode=WAL; CREATE TABLE prova(x); INSERT INTO prova VALUES (1)");
        var clock = new Clock { Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero) };
        var backups = new Backups(database, Path.Combine(folder, "backups"), clock, NullLogger<Backups>.Instance);
        backups.MakeBeforeChange();
        for (var day = 0; day < 16; day++, clock.Now = clock.Now.AddDays(1)) { backups.MakeDaily(); backups.MakeDaily(); }

        var files = Directory.GetFiles(Path.Combine(folder, "backups")).Select(x => Path.GetFileName(x)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["para-ndryshimit-2026-12-01-120000.db", .. Enumerable.Range(3, 14).Select(x => $"portal-2026-12-{x:00}.db")], files);

        // Written before the copy of the last day and not after it.
        Ask(database, "INSERT INTO prova VALUES (2)");
        Assert.Equal(1L, Ask(Path.Combine(folder, "backups", "portal-2026-12-16.db"), "SELECT count(*) FROM prova"));
        backups.MakeDaily();
        Assert.Equal(2L, Ask(Path.Combine(folder, "backups", "portal-2026-12-17.db"), "SELECT count(*) FROM prova"));
    }

    [Fact]
    public async Task Running_portal_makes_its_own_backup()
    {
        using var site = new CloudSite { Settings = { ["Portal:Folder"] = folder } };
        var user = await site.CreateUser();
        for (var i = 0; i < 100 && Copies().Length == 0; i++) await Task.Delay(50);
        Assert.Equal("ok", Ask(Assert.Single(Copies()), "PRAGMA quick_check"));
        string[] Copies() => Directory.Exists(Path.Combine(folder, "backups")) ? Directory.GetFiles(Path.Combine(folder, "backups"), "*.db") : [];
    }

    static object? Ask(string database, string question)
    {
        using var connection = new SqliteConnection($"Data Source={database};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = question;
        return command.ExecuteScalar();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
