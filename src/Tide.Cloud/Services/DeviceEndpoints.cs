using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Tide.Cloud.Data;
using Tide.Cloud.Models;

namespace Tide.Cloud.Services;

// What Tide on a computer may ask the portal: connect to an account, and report usage counts.
public static partial class DeviceEndpoints
{
    const int OldestDay = 60;

    public static void Map(WebApplication app)
    {
        var small = new RequestSizeLimitAttribute(16 * 1024);
        app.MapPost("/api/connect", Connect).WithMetadata(small);
        app.MapPost("/api/usage", Report).WithMetadata(small);
    }

    static async Task<IResult> Connect(ConnectRequest request, ConnectCodes codes, ApplicationDbContext db, CancellationToken cancel)
    {
        if (!DeviceIdShape().IsMatch(request.DeviceId ?? "")) return Results.BadRequest(new { error = "device_invalid" });
        var userId = codes.Take(request.Code ?? "", request.Verifier ?? "");
        var user = userId is null ? null : await db.Users.FindAsync([userId], cancel);
        if (user is null || await db.UserProfiles.AnyAsync(x => x.UserId == userId && x.Suspended, cancel)) return Results.Unauthorized();

        var device = await db.Devices.SingleOrDefaultAsync(x => x.UserId == userId && x.DeviceId == request.DeviceId, cancel);
        if (device is null) db.Devices.Add(device = new TideDevice { UserId = user.Id, DeviceId = request.DeviceId! });
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        device.TokenHash = Hash(token);
        device.DeviceName = Short(request.Name, 80);
        device.Platform = request.Platform is "windows" or "macos" ? request.Platform : "";
        device.AppVersion = Short(request.Version, 32);
        device.LastSeenAtUtc = DateTime.UtcNow;
        device.Revoked = false;
        await db.SaveChangesAsync(cancel);
        return Results.Ok(new { token, userId, email = user.Email });
    }

    // The newest numbers for a day replace the ones sent before, so sending twice never counts twice.
    static async Task<IResult> Report(UsageReport report, HttpRequest http, ApplicationDbContext db, CancellationToken cancel)
    {
        var header = http.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return Results.Unauthorized();
        var hash = Hash(header["Bearer ".Length..]);
        var device = await db.Devices.SingleOrDefaultAsync(x => x.TokenHash == hash && !x.Revoked, cancel);
        if (device is null || await db.UserProfiles.AnyAsync(x => x.UserId == device.UserId && x.Suspended, cancel)) return Results.Unauthorized();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // A computer east of here may already be in tomorrow.
        DateOnly first = today.AddDays(-OldestDay), last = today.AddDays(1);
        var days = report.Days ?? [];
        if (days.Length > OldestDay + 2 || days.DistinctBy(x => x.Day).Count() != days.Length
            || days.Any(x => x.Day < first || x.Day > last || x.Minutes is < 0 or > 1440 || x.Searches is < 0 or > 100_000))
            return Results.BadRequest(new { error = "usage_invalid" });

        var known = await db.UsageDays.Where(x => x.UserId == device.UserId && x.DeviceId == device.DeviceId && x.Day >= first).ToDictionaryAsync(x => x.Day, cancel);
        foreach (var day in days)
        {
            if (!known.TryGetValue(day.Day, out var row)) db.UsageDays.Add(row = new UsageDay { UserId = device.UserId, DeviceId = device.DeviceId, Day = day.Day });
            row.Minutes = day.Minutes;
            row.Searches = day.Searches;
        }
        device.LastSeenAtUtc = DateTime.UtcNow;
        device.AppVersion = Short(report.Version, 32);
        await db.SaveChangesAsync(cancel);
        return Results.NoContent();
    }

    static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    static string Short(string? text, int length) => (text = (text ?? "").Trim()).Length > length ? text[..length] : text;

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")] private static partial Regex DeviceIdShape();
}

public sealed record ConnectRequest(string? Code, string? Verifier, string? DeviceId, string? Name, string? Platform, string? Version);
public sealed record UsageReport(string? Version, UsageCount[]? Days);
public sealed record UsageCount(DateOnly Day, int Minutes, int Searches);
