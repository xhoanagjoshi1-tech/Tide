using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Tide.Cloud.Services;

// One-time codes that carry a sign-in from the browser to Tide on the same computer. A code is useless
// without the secret that only the Tide which started the sign-in holds.
public sealed class ConnectCodes(TimeProvider clock)
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<string, Pending> codes = new();

    public string Issue(string userId, string challenge)
    {
        var now = clock.GetUtcNow();
        foreach (var old in codes.Where(x => x.Value.Expires < now)) codes.TryRemove(old.Key, out _);
        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        codes[code] = new Pending(userId, challenge, now + Lifetime);
        return code;
    }

    public string? Take(string code, string verifier) =>
        codes.TryRemove(code, out var pending) && pending.Expires >= clock.GetUtcNow() && Matches(pending.Challenge, verifier) ? pending.UserId : null;

    static bool Matches(string challenge, string verifier) => CryptographicOperations.FixedTimeEquals(
        Encoding.ASCII.GetBytes(challenge), Encoding.ASCII.GetBytes(WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))));

    sealed record Pending(string UserId, string Challenge, DateTimeOffset Expires);
}
