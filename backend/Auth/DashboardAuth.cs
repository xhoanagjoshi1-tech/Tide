using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

sealed class DashboardAuth
{
    record Account(string Provider, string ClientId, string Secret, string Subject);
    record Attempt(Account Client, string Proof, string Verifier, DateTime Expires);
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536 };
    readonly Dictionary<string, Attempt> attempts = new();
    // Every request checks its session, also while someone signs in.
    readonly ConcurrentDictionary<string, DateTime> sessions = new();
    readonly SemaphoreSlim gate = new(1);
    readonly string accountPath = Path.Combine(Store.DataDirectory, "account.json");
    readonly string setupPath = Path.Combine(Store.DataDirectory, "setup-code.txt");
    readonly string origin;
    Account? owner;
    string? setup;

    public DashboardAuth(int port)
    {
        origin = $"http://127.0.0.1:{port}";
        if (File.Exists(accountPath))
            owner = JsonSerializer.Deserialize<Account>(File.ReadAllText(accountPath)) ?? throw new InvalidDataException();
        else setup = LoadSetupCode();
    }

    static string RandomKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    static void WritePrivate(string path, string value, bool overwrite = true)
    {
        var temp = path + "." + RandomKey();
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var writer = new StreamWriter(new FileStream(temp, options))) writer.Write(value);
        try { File.Move(temp, path, overwrite); }
        finally { File.Delete(temp); }
    }

    string LoadSetupCode()
    {
        if (!File.Exists(setupPath))
        {
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            try { WritePrivate(setupPath, code, overwrite: false); }
            catch (IOException) when (File.Exists(setupPath)) { /* Another instance created it. */ }
        }
        var existing = File.ReadAllText(setupPath).Trim().ToUpperInvariant();
        if (existing.Length != 24 || !existing.All(Uri.IsHexDigit))
            throw new InvalidDataException("Kodi në setup-code.txt nuk është i vlefshëm. Skedari nuk u ndryshua.");
        return existing;
    }

    public bool Valid(string key) => sessions.TryGetValue(key, out var expiry) && expiry > DateTime.UtcNow;

    string Issue()
    {
        var key = RandomKey();
        sessions[key] = DateTime.UtcNow.AddHours(8);
        return key;
    }

    string Callback(string provider) => origin + "/auth/return/" + provider;
    static string Encode(string input) => Uri.EscapeDataString(input);
    const string Microsoft = "https://login.microsoftonline.com/common/oauth2/v2.0/";

    // One at a time, so that two sign-ins cannot both become the first owner.
    public async Task<object> Handle(HttpListenerRequest request, string route, string session)
    {
        await gate.WaitAsync();
        try { return await Answer(request, route, session); }
        finally { gate.Release(); }
    }

    async Task<object> Answer(HttpListenerRequest request, string route, string session)
    {
        var now = DateTime.UtcNow;
        foreach (var key in sessions.Keys.Where(k => !Valid(k)).ToArray()) sessions.TryRemove(key, out _);
        foreach (var key in attempts.Keys.Where(k => attempts[k].Expires <= now).ToArray()) attempts.Remove(key);
        if (route == "/auth/status" && request.HttpMethod == "GET")
            return new { signedIn = Valid(session), provider = owner?.Provider, mac = OperatingSystem.IsMacOS(),
                microsoftRedirect = Callback("microsoft") };

        if (request.HttpMethod != "POST" || request.Headers["Origin"] != origin ||
            request.ContentType != "application/json" || request.ContentLength64 is < 0 or > 16384)
            throw new UnauthorizedAccessException();
        using var body = await JsonDocument.ParseAsync(request.InputStream);
        string Field(string key) => body.RootElement.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
        switch (route)
        {
            case "/auth/logout":
                sessions.TryRemove(session, out _);
                return new { ok = true };
            case "/auth/setup" when owner == null && setup != null:
                if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(setup), Encoding.UTF8.GetBytes(Field("code"))))
                    throw new UnauthorizedAccessException();
                return new { session = Issue() };
            case "/auth/start":
                var client = owner;
                if (client == null)
                {
                    if (!Valid(session)) throw new UnauthorizedAccessException();
                    client = new Account(Field("provider"), Field("clientId"), Field("secret"), "");
                    if (client.Provider == "google")
                    {
                        if (!client.ClientId.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) ||
                            string.IsNullOrWhiteSpace(client.Secret)) throw new InvalidDataException();
                    }
                    else if (client.Provider != "microsoft" || !Guid.TryParse(client.ClientId, out _))
                        throw new InvalidDataException();
                }
                if (attempts.Count >= 64) throw new InvalidOperationException();
                var state = RandomKey();
                var verifier = RandomKey();
                var proof = RandomKey();
                var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                    .TrimEnd('=').Replace('+','-').Replace('/','_');
                attempts[state] = new(client, proof, verifier, now.AddMinutes(10));
                var endpoint = client.Provider == "google" ? "https://accounts.google.com/o/oauth2/v2/auth" : Microsoft + "authorize";
                var url = endpoint + "?response_type=code&scope=openid%20profile&prompt=select_account&client_id=" +
                    Encode(client.ClientId) + "&redirect_uri=" + Encode(Callback(client.Provider)) +
                    "&state=" + state + "&code_challenge_method=S256&code_challenge=" + challenge;
                return new { url, proof };
            case "/auth/finish":
                if (!attempts.Remove(Field("state"), out var attempt) || Field("proof") != attempt.Proof ||
                    Field("provider") != attempt.Client.Provider || Field("code").Length == 0 ||
                    (owner == null && !Valid(session)) || (owner != null && owner != attempt.Client))
                    throw new UnauthorizedAccessException();
                var subject = await Identify(attempt, Field("code"));
                if (owner == null)
                {
                    var account = attempt.Client with { Subject = subject };
                    WritePrivate(accountPath, JsonSerializer.Serialize(account));
                    owner = account;
                    setup = null;
                    sessions.Clear();
                    attempts.Clear();
                }
                else if (owner.Subject != subject) throw new UnauthorizedAccessException();
                return new { session = Issue() };
            default: throw new UnauthorizedAccessException();
        }
    }

    async Task<string> Identify(Attempt attempt, string code)
    {
        var client = attempt.Client;
        var google = client.Provider == "google";
        var form = new Dictionary<string,string> {
            ["client_id"] = client.ClientId, ["code"] = code, ["grant_type"] = "authorization_code",
            ["redirect_uri"] = Callback(client.Provider), ["code_verifier"] = attempt.Verifier
        };
        if (google) form["client_secret"] = client.Secret;
        using var response = await Http.PostAsync(google ? "https://oauth2.googleapis.com/token" : Microsoft + "token",
            new FormUrlEncodedContent(form));
        response.EnsureSuccessStatusCode();
        using var tokens = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        using var request = new HttpRequestMessage(HttpMethod.Get, google
            ? "https://openidconnect.googleapis.com/v1/userinfo" : "https://graph.microsoft.com/oidc/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.RootElement.GetProperty("access_token").GetString());
        using var identity = await Http.SendAsync(request);
        identity.EnsureSuccessStatusCode();
        using var profile = JsonDocument.Parse(await identity.Content.ReadAsStringAsync());
        var subject = profile.RootElement.GetProperty("sub").GetString();
        return !string.IsNullOrWhiteSpace(subject) ? subject : throw new UnauthorizedAccessException();
    }
}
