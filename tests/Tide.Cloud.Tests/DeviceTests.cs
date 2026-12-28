using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Models;
using Tide.Cloud.Services;

namespace Tide.Cloud.Tests;

public class DeviceTests(CloudSite site) : IClassFixture<CloudSite>
{
    const string Verifier = "nje-sekret-qe-e-di-vetem-tide-ne-kompjuter-0123";
    static readonly string Challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
    static readonly string State = new('s', 43);
    static string Page(int port = 3334) => $"/Connect?port={port}&state={State}&challenge={Challenge}&device=PC-PROVE";
    static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    async Task<string> Code(HttpClient browser)
    {
        var back = (await CloudSite.Submit(browser, Page())).Headers.Location!;
        Assert.Equal("http://127.0.0.1:3334/auth/return/tide", back.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(back.Query);
        Assert.Equal(State, query["state"]);
        return query["code"].ToString();
    }

    Task<HttpResponseMessage> Exchange(string code, string verifier = Verifier, string device = "pajisja-0001") =>
        site.Browser().PostAsJsonAsync("/api/connect", new { code, verifier, deviceId = device, name = "PC-PROVE", platform = "windows", version = "0.4.0" });

    async Task<(IdentityUser User, HttpClient Browser, string Token)> Connected(string device = "pajisja-0001")
    {
        var user = await site.CreateUser();
        var browser = site.Browser();
        await CloudSite.SignIn(browser, user);
        using var answer = await JsonDocument.ParseAsync(await (await Exchange(await Code(browser), device: device)).Content.ReadAsStreamAsync());
        Assert.Equal(user.Id, answer.RootElement.GetProperty("userId").GetString());
        Assert.Equal(user.Email, answer.RootElement.GetProperty("email").GetString());
        return (user, browser, answer.RootElement.GetProperty("token").GetString()!);
    }

    async Task<HttpStatusCode> Report(string token, params object[] days)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/usage") { Content = JsonContent.Create(new { version = "0.4.1", days }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await site.Browser().SendAsync(request)).StatusCode;
    }

    Task<List<UsageDay>> Days(string userId) => site.WithDb(db => db.UsageDays.Where(x => x.UserId == userId).OrderBy(x => x.Day).ToListAsync());

    [Fact]
    public async Task Connecting_asks_for_an_account_first_and_comes_back()
    {
        var browser = site.Browser();
        var login = (await browser.GetAsync(Page())).Headers.Location!;
        Assert.Equal("/Login", login.AbsolutePath);
        var user = await site.CreateUser();
        var next = await CloudSite.Submit(browser, login.PathAndQuery, ("Input.Email", user.Email!), ("Input.Password", CloudSite.Password));
        Assert.Equal(Page(), next.Headers.Location?.ToString());
        var page = await browser.GetStringAsync(Page());
        Assert.Contains("PC-PROVE", page);
        Assert.Contains(user.Email!, page);

        var other = await CloudSite.Submit(browser, Page(), Page() + "&handler=Switch");
        Assert.Contains("%2FConnect", other.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/Account")).StatusCode);
    }

    [Theory]
    [InlineData("/Connect")]
    [InlineData("/Connect?port=80&state=sssssssssssssssssssssssssssssssssssssssssss&challenge=sssssssssssssssssssssssssssssssssssssssssss")]
    [InlineData("/Connect?port=3334&state=shkurt&challenge=sssssssssssssssssssssssssssssssssssssssssss")]
    public async Task Broken_connect_address_leads_nowhere(string address)
    {
        var browser = site.Browser();
        await CloudSite.SignIn(browser, await site.CreateUser());
        Assert.DoesNotContain("Vazhdo te Tide", await browser.GetStringAsync(address));
        Assert.Equal(HttpStatusCode.OK, (await CloudSite.Submit(browser, address)).StatusCode);
    }

    [Fact]
    public async Task Code_works_once_and_only_with_its_secret()
    {
        var browser = site.Browser();
        await CloudSite.SignIn(browser, await site.CreateUser());
        var code = await Code(browser);
        Assert.Equal(HttpStatusCode.OK, (await Exchange(code)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Exchange(code)).StatusCode);

        code = await Code(browser);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Exchange(code, "sekret-tjeter")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Exchange(code)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Exchange(await Code(browser), device: "../x")).StatusCode);
    }

    [Fact]
    public void Code_expires()
    {
        var clock = new Clock();
        var codes = new ConnectCodes(clock);
        var late = codes.Issue("u", Challenge);
        clock.Now += TimeSpan.FromMinutes(6);
        Assert.Null(codes.Take(late, Verifier));
        Assert.Equal("u", codes.Take(codes.Issue("u", Challenge), Verifier));
    }

    [Fact]
    public async Task Newer_numbers_replace_the_older_ones_for_the_same_day()
    {
        var (user, _, token) = await Connected();
        Assert.Equal(HttpStatusCode.NoContent, await Report(token, new { day = Today.AddDays(-1), minutes = 60, searches = 2 }, new { day = Today, minutes = 5, searches = 0 }));
        Assert.Equal(HttpStatusCode.NoContent, await Report(token, new { day = Today, minutes = 90, searches = 7 }));
        var days = await Days(user.Id);
        Assert.Equal([(60, 2), (90, 7)], days.Select(x => (x.Minutes, x.Searches)));
        var device = await site.WithDb(db => db.Devices.SingleAsync(x => x.UserId == user.Id));
        Assert.Equal("0.4.1", device.AppVersion);
        Assert.DoesNotContain(token, device.TokenHash);
    }

    [Fact]
    public async Task Impossible_numbers_are_refused_whole()
    {
        var (user, _, token) = await Connected();
        var fine = new { day = Today, minutes = 1, searches = 1 };
        foreach (var wrong in new[] { new { day = Today, minutes = 2, searches = 1 }, new { day = Today.AddDays(5), minutes = 1, searches = 1 },
            new { day = Today.AddDays(-90), minutes = 1, searches = 1 }, new { day = Today.AddDays(-1), minutes = 1441, searches = 1 }, new { day = Today.AddDays(-1), minutes = -1, searches = 1 } })
            Assert.Equal(HttpStatusCode.BadRequest, await Report(token, fine, wrong));
        Assert.Empty(await Days(user.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, await Report("tjeter", fine));
        Assert.Equal(HttpStatusCode.Unauthorized, await Report("", fine));
    }

    [Fact]
    public async Task Disconnected_computer_and_suspended_account_can_no_longer_report()
    {
        var (user, browser, token) = await Connected();
        var (_, stranger, _) = await Connected();
        var id = (await site.WithDb(db => db.Devices.SingleAsync(x => x.UserId == user.Id))).Id;
        var day = new { day = Today, minutes = 1, searches = 1 };

        await CloudSite.Submit(stranger, "/Account", $"/Account?handler=Disconnect&id={id}");
        Assert.Equal(HttpStatusCode.NoContent, await Report(token, day));
        Assert.Contains("PC-PROVE", await browser.GetStringAsync("/Account"));
        await CloudSite.Submit(browser, "/Account", $"/Account?handler=Disconnect&id={id}");
        Assert.Equal(HttpStatusCode.Unauthorized, await Report(token, day));
        Assert.DoesNotContain("PC-PROVE", await browser.GetStringAsync("/Account"));

        // The same computer may be connected again.
        Assert.Equal(HttpStatusCode.OK, (await Exchange(await Code(browser))).StatusCode);

        var (blocked, _, key) = await Connected();
        await site.WithDb(async db => { (await db.UserProfiles.SingleAsync(x => x.UserId == blocked.Id)).Suspended = true; return await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Unauthorized, await Report(key, day));
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
