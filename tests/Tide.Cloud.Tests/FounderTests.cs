using System.Net;
using System.Text.RegularExpressions;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Tests;

public class FounderTests(CloudSite site) : IClassFixture<CloudSite>, IAsyncLifetime
{
    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // Three people: one busy on two computers, one quiet this month, one who never connected.
    public async Task InitializeAsync() => await site.WithDb(async db =>
    {
        if (db.Users.Any(x => x.Email == "ana@example.invalid")) return 0;
        var ana = await Person(db, "ana@example.invalid", 3);
        await Person(db, "beni@example.invalid", 100);
        await Person(db, "cela@example.invalid", 40);
        db.Devices.Add(new() { UserId = ana, DeviceId = "nje", DeviceName = "PC", Platform = "windows", AppVersion = "0.4.0", TokenHash = "a" });
        db.UsageDays.AddRange(
            new UsageDay { UserId = ana, DeviceId = "nje", Day = Today, Minutes = 90, Searches = 4 },
            new UsageDay { UserId = ana, DeviceId = "dy", Day = Today, Minutes = 30, Searches = 1 },
            new UsageDay { UserId = ana, DeviceId = "nje", Day = Today.AddDays(-2), Minutes = 60, Searches = 0 },
            new UsageDay { UserId = ana, DeviceId = "nje", Day = Today.AddDays(-3), Minutes = 0, Searches = 0 },
            new UsageDay { UserId = "u-beni@example.invalid", DeviceId = "tre", Day = Today.AddDays(-45), Minutes = 600, Searches = 9 });
        return await db.SaveChangesAsync();
    });

    static async Task<string> Person(ApplicationDbContext db, string email, int daysAgo)
    {
        var id = "u-" + email;
        db.Users.Add(new() { Id = id, UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(), EmailConfirmed = true });
        db.UserProfiles.Add(new() { UserId = id, CreatedAtUtc = DateTime.UtcNow.AddDays(-daysAgo) });
        await db.SaveChangesAsync();
        return id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    async Task<HttpClient> Founder()
    {
        var known = await site.WithDb(db => Task.FromResult(db.Users.SingleOrDefault(x => x.Email == CloudSite.Founder)));
        var browser = site.Browser();
        await CloudSite.SignIn(browser, known ?? await site.CreateUser(address: CloudSite.Founder));
        return browser;
    }

    static string[] Row(string page, string email) => Regex.Match(page, $"<tr>\\s*<td>{Regex.Escape(email)}.*?</tr>", RegexOptions.Singleline).Value is { Length: > 0 } row
        ? Regex.Matches(row, "<td[^>]*>(.*?)</td>", RegexOptions.Singleline).Select(x => Regex.Replace(WebUtility.HtmlDecode(x.Groups[1].Value), "<[^>]+>|\\s+", " ").Trim()).ToArray() : [];

    static string Tile(string page, string name) => Regex.Match(WebUtility.HtmlDecode(page), $"<span>{name}</span><strong>([^<]*)</strong>").Groups[1].Value;

    [Fact]
    public async Task Only_founders_open_the_dashboard()
    {
        Assert.Equal("/Login", (await site.Browser().GetAsync("/Admin")).Headers.Location!.AbsolutePath);
        var browser = site.Browser();
        await CloudSite.SignIn(browser, await site.CreateUser());
        var refused = await browser.GetAsync("/Admin");
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Equal("/Account", refused.Headers.Location!.AbsolutePath);
        Assert.DoesNotContain("/Admin", await browser.GetStringAsync("/Account"));

        var founder = await Founder();
        Assert.Equal(HttpStatusCode.OK, (await founder.GetAsync("/Admin")).StatusCode);
        Assert.Contains("/Admin", await founder.GetStringAsync("/Account"));
    }

    [Fact]
    public async Task Shows_how_much_each_person_used_tide()
    {
        var page = await (await Founder()).GetStringAsync("/Admin");
        var ana = Row(page, "ana@example.invalid");
        Assert.Equal([Today.ToString("dd.MM.yyyy"), "2", "3.0", "5"], ana[3..7].Select(x => x.Replace(',', '.')));
        Assert.Contains("0.4.0", ana[7]);
        var beni = Row(page, "beni@example.invalid");
        Assert.Equal([Today.AddDays(-45).ToString("dd.MM.yyyy"), "0"], beni[3..5]);
        Assert.Equal("–", Row(page, "cela@example.invalid")[3]);
        Assert.Equal("1", Tile(page, "Aktivë sot"));
        Assert.Equal("1", Tile(page, "Aktivë në 30 ditë"));
        Assert.Equal("3", Tile(page, "Orë në 30 ditë"));
        Assert.Equal("5", Tile(page, "Kërkime në 30 ditë"));

        var weeks = await (await Founder()).GetStringAsync("/Admin?range=jave");
        Assert.Equal("1", Row(weeks, "beni@example.invalid")[4]);
        Assert.Equal(24, Regex.Matches(weeks, "<g data-label").Count);
        Assert.Equal(60, Regex.Matches(page, "<g data-label").Count);
    }

    [Theory]
    [InlineData("email", "ana,beni,cela")]
    [InlineData("", "ana,cela,beni")]
    [InlineData("aktiv", "ana,beni,cela")]
    [InlineData("dite", "ana,beni,cela")]
    [InlineData("ore", "ana,beni,cela")]
    [InlineData("kerkime", "ana,beni,cela")]
    [InlineData("hyrja", "ana,beni,cela")]
    public async Task Sorts_by_every_column(string sort, string order)
    {
        var page = await (await Founder()).GetStringAsync($"/Admin?q=@EXAMPLE.INVALID&sort={sort}");
        Assert.Equal(order, string.Join(",", Regex.Matches(page, "<td>(ana|beni|cela)@").Select(x => x.Groups[1].Value)));
    }

    [Fact]
    public async Task Search_narrows_the_list_and_never_breaks_the_page()
    {
        var founder = await Founder();
        var page = await founder.GetStringAsync("/Admin?q=beni");
        Assert.Contains("beni@", page);
        Assert.DoesNotContain("ana@", page);
        Assert.DoesNotContain("<script>alert", await founder.GetStringAsync("/Admin?q=" + Uri.EscapeDataString("\"><script>alert(1)</script>") + "&p=99"));
    }
}
