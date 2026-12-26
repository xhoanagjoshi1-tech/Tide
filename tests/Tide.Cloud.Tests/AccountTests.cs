using System.Net;
using Tide.Cloud.Models;

namespace Tide.Cloud.Tests;

public class AccountTests(CloudSite site) : IClassFixture<CloudSite>
{
    async Task Suspend(string userId) => await site.WithDb(async db =>
    {
        var profile = await db.UserProfiles.FindAsync(userId);
        if (profile is null) db.UserProfiles.Add(profile = new UserProfile { UserId = userId });
        profile.Suspended = true;
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Verified_account_signs_in()
    {
        var browser = site.Browser();
        var response = await CloudSite.SignIn(browser, await site.CreateUser());
        Assert.Equal("/Account", response.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Account")).StatusCode);
    }

    [Fact]
    public async Task Suspended_account_cannot_sign_in()
    {
        var user = await site.CreateUser();
        await Suspend(user.Id);
        var browser = site.Browser();
        var response = await CloudSite.SignIn(browser, user);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync("/Account")).StatusCode);
    }

    [Fact]
    public async Task Suspension_ends_a_session_that_is_already_open()
    {
        var user = await site.CreateUser();
        var browser = site.Browser();
        await CloudSite.SignIn(browser, user);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/Account")).StatusCode);

        await Suspend(user.Id);

        var response = await browser.GetAsync("/Account");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Login", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Unverified_account_can_get_a_new_link_and_use_it()
    {
        var user = await site.CreateUser(verified: false);
        var browser = site.Browser();
        Assert.Equal(HttpStatusCode.OK, (await CloudSite.SignIn(browser, user)).StatusCode);

        await CloudSite.Submit(browser, "/ResendVerification", ("Input.Email", user.Email!));
        await CloudSite.Submit(browser, "/ResendVerification", ("Input.Email", user.Email!));

        var link = Assert.Single(site.Mail.LinksFor(user.Email!));
        await browser.GetAsync(link);
        Assert.Equal("/Account", (await CloudSite.SignIn(browser, user)).Headers.Location?.ToString());
    }

    [Fact]
    public async Task Resending_does_not_reveal_which_addresses_have_accounts()
    {
        var verified = await site.CreateUser();
        var unverified = await site.CreateUser(verified: false);
        var pages = new List<string>();
        foreach (var email in new[] { verified.Email!, unverified.Email!, "askush@example.invalid" })
            pages.Add(await (await CloudSite.Submit(site.Browser(), "/ResendVerification", ("Input.Email", email))).Content.ReadAsStringAsync());

        Assert.Single(pages.Distinct());
        Assert.Empty(site.Mail.LinksFor(verified.Email!));
        Assert.Empty(site.Mail.LinksFor("askush@example.invalid"));
    }
}
