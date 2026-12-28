using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Tide.Cloud.Data;

namespace Tide.Cloud.Tests;

// The real site on a throwaway database, with email kept in memory and made-up Paddle and Google values.
public sealed class CloudSite : WebApplicationFactory<Program>
{
    public const string Password = "Fjalekalim-Prove-123";
    public const string Founder = "themelues@example.invalid";
    const string WebhookSecret = "test-webhook-secret";
    readonly string directory = Directory.CreateTempSubdirectory("tide-cloud-").FullName;
    public Outbox Mail { get; } = new();
    // For tests that need the site set up in another way. Everything here is read when the site first starts.
    public Dictionary<string, string> Settings { get; init; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(directory, "app.db")}");
        builder.UseSetting("Paddle:WebhookSecret", WebhookSecret);
        builder.UseSetting("Plans:personal:MonthlyPriceId", "pri_personal_month");
        builder.UseSetting("Plans:professional:MonthlyPriceId", "pri_professional_month");
        builder.UseSetting("Google:ClientId", "test-client");
        builder.UseSetting("Google:ClientSecret", "test-secret");
        builder.UseSetting("Founders:Emails", $"dikush@example.invalid, {Founder}");
        // All tests come from one address, so the usual limits would stop them.
        builder.UseSetting("Limits:AttemptsPerMinute", "1000");
        builder.UseSetting("Limits:EmailsPerHour", "1000");
        foreach (var (name, value) in Settings) builder.UseSetting(name, value);
        builder.ConfigureTestServices(services =>
        {
            services.Configure<GoogleOptions>(GoogleDefaults.AuthenticationScheme, options => options.BackchannelHttpHandler = new PretendGoogle());
            services.AddSingleton<IEmailSender>(Mail);
            services.PostConfigure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
        });
    }

    public HttpClient Browser() => CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    public async Task<T> WithDb<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public async Task<IdentityUser> CreateUser(bool verified = true, string? address = null)
    {
        using var scope = Services.CreateScope();
        var email = address ?? $"{Guid.NewGuid():N}@example.invalid";
        var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = verified };
        var result = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().CreateAsync(user, Password);
        Assert.True(result.Succeeded);
        return user;
    }

    public static Task<HttpResponseMessage> Submit(HttpClient browser, string path, params (string Name, string Value)[] fields) => Submit(browser, path, path, fields);

    public static async Task<HttpResponseMessage> Submit(HttpClient browser, string page, string path, params (string Name, string Value)[] fields)
    {
        var form = await browser.GetStringAsync(page);
        var token = Regex.Match(form, "__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var values = fields.Select(x => KeyValuePair.Create(x.Name, x.Value)).Append(KeyValuePair.Create("__RequestVerificationToken", token));
        return await browser.PostAsync(path, new FormUrlEncodedContent(values));
    }

    public static Task<HttpResponseMessage> SignIn(HttpClient browser, IdentityUser user) =>
        Submit(browser, "/Login", ("Input.Email", user.Email!), ("Input.Password", Password));

    // Goes to "Google", comes back as this person and returns where the site sends the browser in the end.
    public static async Task<string?> SignInWithGoogle(HttpClient browser, object person, string page = "/Login")
    {
        var leave = await Submit(browser, page, "/ExternalLogin?returnUrl=%2FPricing");
        var asked = QueryHelpers.ParseQuery(leave.Headers.Location!.Query);
        Assert.Equal("accounts.google.com", leave.Headers.Location.Host);
        Assert.Equal("select_account", asked["prompt"]);
        Assert.DoesNotContain("profile", asked["scope"].ToString());
        var code = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(person));
        var back = await browser.GetAsync(QueryHelpers.AddQueryString("/signin-google", new Dictionary<string, string?> { ["code"] = code, ["state"] = asked["state"] }));
        return (await browser.GetAsync(back.Headers.Location)).Headers.Location?.ToString();
    }

    public async Task<HttpStatusCode> Webhook(object payload, string secret = WebhookSecret)
    {
        var body = JsonSerializer.Serialize(payload);
        var time = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{time}:{body}"))).ToLowerInvariant();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/paddle") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Paddle-Signature", $"ts={time};h1={signature}");
        using var browser = Browser();
        using var response = await browser.SendAsync(request);
        return response.StatusCode;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }
}

// Answers as Google would. The code itself carries who signed in, so tests do not share anything.
public sealed class PretendGoogle : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var body = request.Method == HttpMethod.Post
            ? JsonSerializer.Serialize(new { access_token = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancel))["code"].ToString(), token_type = "Bearer", expires_in = 3600 })
            : Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Headers.Authorization!.Parameter!));
        return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public sealed class Outbox : IEmailSender
{
    readonly ConcurrentQueue<(string To, string Body)> messages = new();
    public Task SendEmailAsync(string email, string subject, string htmlMessage) { messages.Enqueue((email, htmlMessage)); return Task.CompletedTask; }
    public string[] LinksFor(string email) => messages.Where(x => x.To == email)
        .Select(x => WebUtility.HtmlDecode(Regex.Match(x.Body, "href=\"([^\"]+)\"").Groups[1].Value)).ToArray();
}
