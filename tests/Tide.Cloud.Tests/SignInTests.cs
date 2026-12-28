using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Services;

namespace Tide.Cloud.Tests;

public class SignInTests(CloudSite site) : IClassFixture<CloudSite>
{
    static object Person(string email, bool verified = true, string? id = null) => new { sub = id ?? Guid.NewGuid().ToString("N"), email, email_verified = verified };
    static string Gmail() => $"{Guid.NewGuid():N}@gmail.com";
    static async Task<bool> Inside(HttpClient browser) => (await browser.GetAsync("/Account")).StatusCode == HttpStatusCode.OK;
    Task<IdentityUser?> Find(string email) => site.WithDb(db => db.Users.SingleOrDefaultAsync(x => x.Email == email));

    [Fact]
    public async Task Google_makes_an_account_once_and_then_opens_the_same_one()
    {
        var person = Person(Gmail());
        var email = (string)person.GetType().GetProperty("email")!.GetValue(person)!;
        for (var time = 0; time < 2; time++)
        {
            var browser = site.Browser();
            Assert.Equal("/Pricing", await CloudSite.SignInWithGoogle(browser, person, time == 0 ? "/Register" : "/Login"));
            Assert.True(await Inside(browser));
        }
        var user = await Find(email);
        Assert.True(user!.EmailConfirmed);
        Assert.Null(user.PasswordHash);
        var profile = await site.WithDb(db => db.UserProfiles.SingleAsync(x => x.UserId == user.Id));
        Assert.NotNull(profile.LastSignInAtUtc);
        Assert.Empty(site.Mail.LinksFor(email));
    }

    [Fact]
    public async Task Whoever_registered_an_address_without_proving_it_loses_it_to_its_owner()
    {
        var email = Gmail();
        var stranger = site.Browser();
        await CloudSite.Submit(stranger, "/Register", ("Input.Email", email), ("Input.Password", CloudSite.Password), ("Input.ConfirmPassword", CloudSite.Password));
        var owner = site.Browser();
        Assert.Equal("/Pricing", await CloudSite.SignInWithGoogle(owner, Person(email)));

        // Neither the page that was waiting for the email nor the password works any more.
        Assert.StartsWith("/Login", (await stranger.GetAsync("/RegisterConfirmation?handler=Continue")).Headers.Location!.ToString());
        await CloudSite.Submit(stranger, "/Login", ("Input.Email", email), ("Input.Password", CloudSite.Password));
        Assert.False(await Inside(stranger));
        Assert.True(await Inside(owner));
    }

    [Fact]
    public async Task Google_joins_an_existing_account_only_where_it_answers_for_the_mailbox()
    {
        var known = await site.CreateUser(address: Gmail());
        Assert.Equal("/Pricing", await CloudSite.SignInWithGoogle(site.Browser(), Person(known.Email!)));

        var elsewhere = await site.CreateUser();
        var browser = site.Browser();
        Assert.StartsWith("/Login", await CloudSite.SignInWithGoogle(browser, Person(elsewhere.Email!)));
        Assert.Contains("Hyr me fjalëkalimin", WebUtility.HtmlDecode(await browser.GetStringAsync("/Login")));
        Assert.False(await Inside(browser));

        var company = await site.CreateUser();
        Assert.Equal("/Pricing", await CloudSite.SignInWithGoogle(site.Browser(), new { sub = "ws-1", email = company.Email, email_verified = true, hd = "example.invalid" }));
    }

    [Fact]
    public async Task An_address_google_did_not_verify_gets_no_account()
    {
        var email = Gmail();
        Assert.StartsWith("/Login", await CloudSite.SignInWithGoogle(site.Browser(), Person(email, verified: false)));
        Assert.Null(await Find(email));
    }

    [Fact]
    public async Task Suspended_account_cannot_use_google_either()
    {
        var person = Person(Gmail());
        var browser = site.Browser();
        await CloudSite.SignInWithGoogle(browser, person);
        await site.WithDb(async db =>
        {
            var email = (string)person.GetType().GetProperty("email")!.GetValue(person)!;
            var user = await db.Users.SingleAsync(x => x.Email == email);
            (await db.UserProfiles.SingleAsync(x => x.UserId == user.Id)).Suspended = true;
            return await db.SaveChangesAsync();
        });
        var again = site.Browser();
        Assert.StartsWith("/Login", await CloudSite.SignInWithGoogle(again, person));
        Assert.False(await Inside(again));
    }

    [Fact]
    public async Task Cancelling_at_google_returns_to_the_sign_in_page_and_keeps_where_the_person_was_going()
    {
        var browser = site.Browser();
        var leave = await CloudSite.Submit(browser, "/Login", "/ExternalLogin?returnUrl=%2FPricing");
        var state = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(leave.Headers.Location!.Query)["state"].ToString();
        var back = await browser.GetAsync($"/signin-google?error=access_denied&state={Uri.EscapeDataString(state)}");
        var login = (await browser.GetAsync(back.Headers.Location)).Headers.Location!.ToString();
        Assert.Equal("/Login?ReturnUrl=%2FPricing", login);
        Assert.Contains("nuk u krye", await browser.GetStringAsync(login));
    }

    [Fact]
    public async Task Browser_that_registered_continues_by_itself_once_the_link_is_opened_elsewhere()
    {
        var email = $"{Guid.NewGuid():N}@example.invalid";
        var browser = site.Browser();
        var registered = await CloudSite.Submit(browser, "/Register", "/Register?returnUrl=%2FPricing",
            ("Input.Email", email), ("Input.Password", CloudSite.Password), ("Input.ConfirmPassword", CloudSite.Password));
        Assert.Equal("/RegisterConfirmation", registered.Headers.Location?.ToString());
        Assert.Contains(email, await browser.GetStringAsync("/RegisterConfirmation"));
        Assert.Contains("false", await browser.GetStringAsync("/RegisterConfirmation?handler=Status"));
        Assert.StartsWith("/Login", (await browser.GetAsync("/RegisterConfirmation?handler=Continue")).Headers.Location!.ToString());

        var phone = site.Browser();
        await phone.GetAsync(Assert.Single(site.Mail.LinksFor(email)));
        Assert.False(await Inside(phone));
        Assert.Contains("false", await phone.GetStringAsync("/RegisterConfirmation?handler=Status"));

        Assert.Contains("true", await browser.GetStringAsync("/RegisterConfirmation?handler=Status"));
        Assert.Equal("/Pricing", (await browser.GetAsync("/RegisterConfirmation?handler=Continue")).Headers.Location?.ToString());
        Assert.True(await Inside(browser));
    }

    [Fact]
    public async Task New_password_by_email_also_proves_the_address()
    {
        var user = await site.CreateUser(verified: false);
        await CloudSite.Submit(site.Browser(), "/ForgotPassword", ("Input.Email", user.Email!));
        var link = Assert.Single(site.Mail.LinksFor(user.Email!));
        var browser = site.Browser();
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(link).Query);
        await CloudSite.Submit(browser, link, "/ResetPassword", ("Input.Email", user.Email!), ("Input.Token", query["token"].ToString()),
            ("Input.Password", CloudSite.Password + "x"), ("Input.ConfirmPassword", CloudSite.Password + "x"));
        await CloudSite.Submit(browser, "/Login", ("Input.Email", user.Email!), ("Input.Password", CloudSite.Password + "x"));
        Assert.True(await Inside(browser));
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        var browser = site.Browser();
        await CloudSite.SignIn(browser, await site.CreateUser());
        await CloudSite.Submit(browser, "/Account", "/Logout");
        Assert.False(await Inside(browser));
    }

    [Fact]
    public void Link_in_the_console_can_be_copied() => Assert.Equal("Hap:\n\nhttp://localhost/VerifyEmail?userId=1&token=a%2Bb",
        TideEmailSender.Readable("<p>Hap:</p><p><a href=\"http://localhost/VerifyEmail?userId=1&amp;token=a%2Bb\">Verifiko</a></p>"));

    [Theory]
    [InlineData("/")]
    [InlineData("/Pricing")]
    [InlineData("/Privacy")]
    [InlineData("/Login")]
    [InlineData("/Register")]
    [InlineData("/RegisterConfirmation")]
    [InlineData("/ResendVerification")]
    [InlineData("/ForgotPassword")]
    [InlineData("/ForgotPasswordConfirmation")]
    [InlineData("/ResetPassword")]
    [InlineData("/ResetPasswordConfirmation")]
    [InlineData("/VerifyEmail")]
    [InlineData("/Error")]
    public async Task Page_opens_without_an_account(string path) => Assert.Equal(HttpStatusCode.OK, (await site.Browser().GetAsync(path)).StatusCode);
}
