using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Tide.Cloud.Data;

namespace Tide.Cloud.Tests;

// The real site on a throwaway database, with email kept in memory and made-up Paddle values.
public sealed class CloudSite : WebApplicationFactory<Program>
{
    public const string Password = "Fjalekalim-Prove-123";
    const string WebhookSecret = "test-webhook-secret";
    readonly string directory = Directory.CreateTempSubdirectory("tide-cloud-").FullName;
    public Outbox Mail { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={Path.Combine(directory, "app.db")}");
        builder.UseSetting("Paddle:WebhookSecret", WebhookSecret);
        builder.UseSetting("Plans:personal:MonthlyPriceId", "pri_personal_month");
        builder.UseSetting("Plans:professional:MonthlyPriceId", "pri_professional_month");
        builder.ConfigureTestServices(services =>
        {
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

    public async Task<IdentityUser> CreateUser(bool verified = true)
    {
        using var scope = Services.CreateScope();
        var email = $"{Guid.NewGuid():N}@example.invalid";
        var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = verified };
        var result = await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().CreateAsync(user, Password);
        Assert.True(result.Succeeded);
        return user;
    }

    public static async Task<HttpResponseMessage> Submit(HttpClient browser, string path, params (string Name, string Value)[] fields)
    {
        var form = await browser.GetStringAsync(path);
        var token = Regex.Match(form, "__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var values = fields.Select(x => KeyValuePair.Create(x.Name, x.Value)).Append(KeyValuePair.Create("__RequestVerificationToken", token));
        return await browser.PostAsync(path, new FormUrlEncodedContent(values));
    }

    public static Task<HttpResponseMessage> SignIn(HttpClient browser, IdentityUser user) =>
        Submit(browser, "/Login", ("Input.Email", user.Email!), ("Input.Password", Password));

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

public sealed class Outbox : IEmailSender
{
    readonly ConcurrentQueue<(string To, string Body)> messages = new();
    public Task SendEmailAsync(string email, string subject, string htmlMessage) { messages.Enqueue((email, htmlMessage)); return Task.CompletedTask; }
    public string[] LinksFor(string email) => messages.Where(x => x.To == email)
        .Select(x => WebUtility.HtmlDecode(Regex.Match(x.Body, "href=\"([^\"]+)\"").Groups[1].Value)).ToArray();
}
