using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Who may open the dashboard. Tide itself opens it with a one-time ticket, which only programs of this
// person can ask for. Where Tide has accounts, the person must also be signed in on this computer.
sealed class DashboardAuth
{
    record Attempt(string Session, string Verifier, DateTime Expires);
    readonly Dictionary<string, Attempt> attempts = new();
    readonly ConcurrentDictionary<string, DateTime> tickets = new();
    // Hashes of the keys. They are kept in a file, so that an update does not close a page that is open.
    readonly ConcurrentDictionary<string, DateTime> sessions = new();
    readonly SemaphoreSlim gate = new(1);
    readonly string sessionsPath = Path.Combine(Store.DataDirectory, "sessions.json");
    readonly string origin;
    readonly int port;
    readonly Account account;

    public DashboardAuth(int port, Account account)
    {
        (this.port, this.account) = (port, account);
        origin = $"http://127.0.0.1:{port}";
        try { if (File.Exists(sessionsPath)) sessions = new(JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(sessionsPath)) ?? []); }
        catch (JsonException) { }
        File.Delete(Path.Combine(Store.DataDirectory, "setup-code.txt")); // Earlier versions asked for a code from this file.
    }

    static string RandomKey() => Encode(RandomNumberGenerator.GetBytes(32));
    static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Hash(string key) => Encode(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public string Ticket()
    {
        var now = DateTime.UtcNow;
        foreach (var old in tickets.Where(x => x.Value < now)) tickets.TryRemove(old.Key, out _);
        var ticket = RandomKey();
        tickets[ticket] = now.AddMinutes(2);
        return ticket;
    }

    // Opened by Tide on this computer, but perhaps not signed in yet.
    bool Known(string session) => sessions.TryGetValue(Hash(session), out var expiry) && expiry > DateTime.UtcNow;
    public bool Valid(string session) => account.Open && Known(session);

    string Begin()
    {
        var key = RandomKey();
        sessions[Hash(key)] = DateTime.UtcNow.AddDays(30);
        foreach (var old in sessions.OrderByDescending(x => x.Value).Skip(50).Concat(sessions.Where(x => x.Value < DateTime.UtcNow)).ToArray()) sessions.TryRemove(old.Key, out _);
        PrivateFile.Write(sessionsPath, JsonSerializer.Serialize(sessions));
        return key;
    }

    object Status(string session)
    {
        var known = Known(session);
        return new
        {
            known, signedIn = Valid(session), accounts = account.Portal != null, mac = OperatingSystem.IsMacOS(),
            email = known ? account.Linked?.Email : null, counts = account.Linked?.CountsFrom != null,
            page = account.Portal == null ? null : new Uri(account.Portal, "/Account").ToString()
        };
    }

    public async Task<object> Handle(HttpListenerRequest request, string route, string session)
    {
        if (route == "/auth/status" && request.HttpMethod == "GET") return Status(session);
        if (request.HttpMethod != "POST" || request.Headers["Origin"] != origin ||
            request.ContentType != "application/json" || request.ContentLength64 is < 0 or > 16384)
            throw new UnauthorizedAccessException();
        using var body = await JsonDocument.ParseAsync(request.InputStream);
        string Text(string key) => body.RootElement.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
        bool Flag(string key) => body.RootElement.TryGetProperty(key, out var value) && value.GetBoolean();
        await gate.WaitAsync();
        try
        {
            if (route == "/auth/open")
                return tickets.TryRemove(Text("ticket"), out var expiry) && expiry > DateTime.UtcNow ? new { session = Begin() } : throw new UnauthorizedAccessException();
            if (!Known(session)) throw new UnauthorizedAccessException();
            switch (route)
            {
                case "/auth/start" when account.Portal != null: return new { url = Start(session, Flag("isNew")) };
                case "/auth/finish" when attempts.Remove(Text("state"), out var attempt) && attempt.Session == session && attempt.Expires > DateTime.UtcNow:
                    await account.Connect(Text("code"), attempt.Verifier);
                    return Status(session);
                case "/auth/logout" when Valid(session): account.SignOut(Flag("forget")); return Status(session);
                case "/auth/counts" when Valid(session): account.Count(Flag("on")); return Status(session);
                default: throw new UnauthorizedAccessException();
            }
        }
        finally { gate.Release(); }
    }

    // The portal sends its answer to this address with the same state, and its code opens only with the verifier.
    string Start(string session, bool isNew)
    {
        foreach (var old in attempts.Where(x => x.Value.Expires < DateTime.UtcNow).ToArray()) attempts.Remove(old.Key);
        if (attempts.Count >= 64) throw new InvalidOperationException();
        string state = RandomKey(), verifier = RandomKey();
        // Long enough to register and to find the email with the link.
        attempts[state] = new(session, verifier, DateTime.UtcNow.AddHours(2));
        var connect = $"/Connect?port={port}&state={state}&challenge={Hash(verifier)}&device={Uri.EscapeDataString(Environment.MachineName)}";
        return new Uri(account.Portal!, isNew ? "/Register?ReturnUrl=" + Uri.EscapeDataString(connect) : connect).ToString();
    }
}
