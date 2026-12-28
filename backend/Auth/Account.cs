using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;

// The Tide account this archive belongs to. The account opens the dashboard and receives a few counts:
// minutes and searches for each day, and the version. Nothing that was read ever goes there.
sealed class Account
{
    // Without a token the archive still belongs to the account, but the person is signed out.
    public sealed record Link(string UserId, string Email, string DeviceId, string? Token, DateOnly? CountsFrom, DateOnly? Reported);
    sealed record Answer(string Token, string UserId, string Email);

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    const int OldestDay = 59; // The portal takes no older days.
    readonly string path = Path.Combine(Store.DataDirectory, "account.json");
    readonly object changing = new();
    readonly SemaphoreSlim soon = new(0, 1);

    // Empty while Tide has no public address. Then there are no accounts and nothing is ever sent.
    public Uri? Portal { get; } = FindPortal();
    public Link? Linked { get; private set; }
    public bool Open => Portal == null || Linked?.Token != null;

    public Account()
    {
        try { if (File.Exists(path)) Linked = JsonSerializer.Deserialize<Link>(File.ReadAllText(path)) is { UserId: not null } link ? link : null; }
        catch (JsonException) { } // A damaged file only means signing in again.
    }

    static Uri? FindPortal()
    {
        var address = Environment.GetEnvironmentVariable("TIDE_PORTAL") ?? typeof(Account).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "TidePortal")?.Value;
        if (string.IsNullOrWhiteSpace(address)) return null;
        // Signing in over an open connection would show the key to anyone in between.
        return Uri.TryCreate(address, UriKind.Absolute, out var portal) && (portal.Scheme == "https" || portal is { Scheme: "http", IsLoopback: true })
            ? portal : throw new InvalidDataException("Adresa e portalit të Tide duhet të fillojë me https://");
    }

    Link? Change(Func<Link?, Link?> change)
    {
        lock (changing)
        {
            var next = change(Linked);
            if (next == Linked) return next;
            if (next == null) File.Delete(path); else PrivateFile.Write(path, JsonSerializer.Serialize(next));
            return Linked = next;
        }
    }

    public async Task Connect(string code, string verifier)
    {
        var device = Linked?.DeviceId ?? Guid.NewGuid().ToString();
        using var response = await Http.PostAsJsonAsync(new Uri(Portal!, "/api/connect"), new
        {
            code, verifier, deviceId = device, name = Environment.MachineName, platform = OperatingSystem.IsMacOS() ? "macos" : "windows", version = LocalApi.Version
        });
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new RefusedException("Hyrja zgjati shumë. Provo sërish.");
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<Answer>() ?? throw new HttpRequestException();
        var today = DateOnly.FromDateTime(DateTime.Today);
        Change(link => link != null && link.UserId != answer.UserId
            ? throw new RefusedException($"Ky arkiv i përket llogarisë {link.Email}. Hyr me atë.")
            // Days before signing in are never counted. Whoever switched the counts off keeps them off.
            : new(answer.UserId, answer.Email, device, answer.Token, link is { CountsFrom: null } ? null : today, null));
        ReportSoon();
    }

    // Signing out keeps the archive with its account. Forgetting lets another account take it.
    public void SignOut(bool forget) => Change(link => forget ? null : link == null ? null : link with { Token = null });

    public void Count(bool on)
    {
        Change(link => link == null || on == link.CountsFrom.HasValue ? link : link with { CountsFrom = on ? DateOnly.FromDateTime(DateTime.Today) : null, Reported = null });
        if (on) ReportSoon();
    }

    void ReportSoon() { try { soon.Release(); } catch (SemaphoreFullException) { } }

    public async Task KeepReporting(CancellationToken stop)
    {
        if (Portal == null) return;
        // The first minutes belong to the person who has just started the computer.
        var wait = TimeSpan.FromMinutes(2);
        try
        {
            while (true)
            {
                await soon.WaitAsync(wait, stop);
                wait = TimeSpan.FromHours(1);
                try { await Report(stop); }
                catch (Exception e) when (e is HttpRequestException or Microsoft.Data.Sqlite.SqliteException or OperationCanceledException && !stop.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task Report(CancellationToken stop = default)
    {
        if (Portal == null || Linked is not { Token: { } token, CountsFrom: { } from } link) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        // Days that were already sent whole are not sent again, so deleting old memories does not change them.
        var first = new[] { from, link.Reported ?? from, today.AddDays(-OldestDay) }.Max();
        if (first > today) return;
        List<DayCount> days;
        using (var store = new Store()) days = store.Counts(first, today);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Portal, "/api/usage")) { Content = JsonContent.Create(new { version = LocalApi.Version, days }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Switched off or signed out while the numbers were being read.
        if (Linked is not { CountsFrom: not null } now || now.Token != token) return;
        using var response = await Http.SendAsync(request, stop);
        // The person disconnected this computer in the portal.
        if (response.StatusCode == HttpStatusCode.Unauthorized) Change(x => x?.Token == token ? x with { Token = null } : x);
        else if (response.IsSuccessStatusCode) Change(x => x?.Token == token && x.CountsFrom != null ? x with { Reported = today } : x);
    }
}

// Says to the person, in their words, why something was refused.
sealed class RefusedException(string message) : Exception(message);

static class PrivateFile
{
    // Written whole or not at all, and readable only by this person.
    public static void Write(string path, string value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var writer = new StreamWriter(new FileStream(temp, options))) writer.Write(value);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
