using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace Tide.Cloud.Services;

public sealed class TideEmailSender(IConfiguration configuration, IHostEnvironment environment, ILogger<TideEmailSender> logger) : IEmailSender
{
    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        var mode = configuration["Mail:Mode"] ?? (environment.IsDevelopment() ? "console" : "smtp");
        if (mode.Equals("console", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Development email to {Email}: {Subject}\n{Body}", email, subject, Readable(htmlMessage));
            return;
        }

        var host = configuration["Mail:Smtp:Host"];
        var from = configuration["Mail:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("SMTP email is not configured. Set Mail:Smtp:Host and Mail:From.");
        var message = new MailMessage(from, email, subject, htmlMessage) { IsBodyHtml = true };
        using (message)
        using (var smtp = new SmtpClient(host, configuration.GetValue("Mail:Smtp:Port", 587)))
        {
            smtp.EnableSsl = configuration.GetValue("Mail:Smtp:EnableSsl", true);
            var username = configuration["Mail:Smtp:Username"];
            var password = configuration["Mail:Smtp:Password"];
            if (!string.IsNullOrWhiteSpace(username)) smtp.Credentials = new NetworkCredential(username, password);
            await smtp.SendMailAsync(message);
        }
    }

    // The console shows the bare address, so it can be copied into a browser as it is.
    public static string Readable(string html) => WebUtility.HtmlDecode(
        Regex.Replace(Regex.Replace(html, "<a href=\"([^\"]*)\">[^<]*</a>", "$1"), "</?p>", "\n")).Trim();
}
