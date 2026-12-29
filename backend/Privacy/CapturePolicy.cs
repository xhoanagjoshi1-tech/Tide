using System.IO;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

sealed record Captured(string App, string Title, string Text, string Url);

// Decides what may be archived and for how long.
static class CapturePolicy
{
    static readonly string SitesFile = Path.Combine(Store.DataDirectory, "excluded-sites.txt");
    static readonly string RetentionFile = Path.Combine(Store.DataDirectory, "retention-days");

    public static readonly int[] RetentionChoices = { 0, 30, 90, 180, 365 };

    public static readonly string[] DefaultSites =
    {
        "*bank*",
        "bankacredins.com", "bkt.com.al", "bkt-ks.com", "bpbbank.com", "credins.al", "abi.al", "easypay.al", "fibank.al",
        "nlb-kos.com", "raiffeisen.al", "raiffeisen-kosovo.com", "teb-kos.com",
        "n26.com", "payoneer.com", "paypal.com", "revolut.com", "wise.com",
        "1password.com", "bitwarden.com", "dashlane.com", "keepersecurity.com", "lastpass.com", "nordpass.com",
        "pass.proton.me", "passwords.google.com",
        "accounts.google.com", "appleid.apple.com", "login.live.com", "login.microsoftonline.com",
        "e-albania.al", "tatime.gov.al",
        // Private conversations stay out while the archive is not encrypted. The person can remove them from the list.
        "mail.google.com", "web.whatsapp.com"
    };

    static readonly string[] SecretApps = { "1password", "bitwarden", "dashlane", "enpass", "keepass", "lastpass", "nordpass", "protonpass" };

    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium",
        "com.google.Chrome", "com.apple.Safari", "org.mozilla.firefox", "com.microsoft.edgemac", "com.brave.Browser",
        "com.operasoftware.Opera", "com.vivaldi.Vivaldi", "company.thebrowser.Browser"
    };

    static readonly string[] PrivateTitles =
    {
        "incognito", "inprivate", "private browsing", "shfletim privat", "navigazione anonima", "privater modus",
        "navigation privée", "navegación privada", "password", "fjalëkalim"
    };

    static readonly HashSet<string> SafeQueryKeys = new(StringComparer.OrdinalIgnoreCase) { "q", "v", "id", "list", "p", "page" };

    public static bool IsBrowser(string app) => Browsers.Contains(app);

    // A browser page is archived only when its address is known, so an unreadable address can never let a bank through.
    public static bool Allows(string app, string title, string url)
    {
        if (SecretApps.Any(x => app.Contains(x, StringComparison.OrdinalIgnoreCase))) return false;
        if (PrivateTitles.Any(x => title.Contains(x, StringComparison.OrdinalIgnoreCase))) return false;
        if (!IsBrowser(app)) return true;
        return IsPage(url, out var page) && !IsDashboard(page) && !Sites.Any(rule => Matches(page.IdnHost, rule));
    }

    // Tide's own window shows old captures. Reading it would archive them again, even right after they were deleted.
    static bool IsDashboard(Uri page) => page.IsLoopback && page.Port is >= 3333 and <= 3400;

    public static bool IsPage(string url, out Uri page) =>
        Uri.TryCreate(url, UriKind.Absolute, out page!) && page.Scheme is "http" or "https" or "file";

    internal static bool Matches(string host, string rule) => rule.Contains('*')
        ? FileSystemName.MatchesSimpleExpression(rule, host)
        : host.Equals(rule, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + rule, StringComparison.OrdinalIgnoreCase);

    // Addresses can carry sign-in codes and reset tokens, so only harmless query values are kept.
    public static string CleanUrl(string url)
    {
        if (!IsPage(url, out var page)) return "";
        var query = page.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(x => SafeQueryKeys.Contains(x.Split('=')[0]));
        var kept = string.Join('&', query);
        return Redactor.Clean(page.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped) + (kept == "" ? "" : "?" + kept));
    }

    public static string[] Sites => File.Exists(SitesFile)
        ? File.ReadAllLines(SitesFile).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray()
        : DefaultSites;

    // Accepts a domain, a pattern such as *bank*, or a pasted address. Returns the first line it cannot read, or null.
    public static string? SaveSites(IEnumerable<string> lines)
    {
        var rules = new List<string>();
        foreach (var line in lines.Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var rule = line.ToLowerInvariant();
            if (rule.Contains("://")) rule = Uri.TryCreate(rule, UriKind.Absolute, out var address) ? address.IdnHost : "";
            else rule = rule.Split('/')[0];
            if (rule.StartsWith("www.")) rule = rule[4..];
            if (!Regex.IsMatch(rule, @"^(?=.*[\p{L}\p{N}])[\p{L}\p{N}.*-]{1,253}$")) return line;
            rules.Add(rule);
        }
        File.WriteAllLines(SitesFile, rules.Distinct(), new UTF8Encoding(false));
        return null;
    }

    // Zero keeps captures until the user deletes them.
    public static int RetentionDays => File.Exists(RetentionFile) && int.TryParse(File.ReadAllText(RetentionFile), out var days)
        && RetentionChoices.Contains(days) ? days : 0;

    public static void SaveRetention(int days) => File.WriteAllText(RetentionFile, days.ToString());
}
