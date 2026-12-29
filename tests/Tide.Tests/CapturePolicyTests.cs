[Collection("settings")]
public class CapturePolicyTests : IDisposable
{
    static readonly string SitesFile = Path.Combine(Store.DataDirectory, "excluded-sites.txt");
    public CapturePolicyTests() => File.Delete(SitesFile);
    public void Dispose() => File.Delete(SitesFile);

    [Theory]
    [InlineData("https://www.bkt.com.al/individe")]
    [InlineData("https://ebanking.raiffeisen.al/")]
    [InlineData("https://www.intesasanpaolobank.al/")]
    [InlineData("https://online.tiranabank.al/login")]
    [InlineData("https://vault.bitwarden.com/#/vault")]
    [InlineData("https://ACCOUNTS.google.com/signin")]
    [InlineData("https://user@www.paypal.com:443/x")]
    [InlineData("https://e-albania.al/profile")]
    [InlineData("https://efiling.tatime.gov.al/")]
    [InlineData("https://mail.google.com/mail/u/0/")]
    [InlineData("https://web.whatsapp.com/")]
    [InlineData("edge://settings/passwords")]
    [InlineData("chrome-extension://abc/popup.html")]
    [InlineData("http://127.0.0.1:3333/")]
    [InlineData("http://localhost:3334/auth/return/tide")]
    [InlineData("")]
    public void Browser_page_is_not_archived(string url) => Assert.False(CapturePolicy.Allows("chrome", "Faqe", url));

    [Theory]
    [InlineData("https://github.com/x")]
    [InlineData("https://notpaypal.com/")]
    [InlineData("https://example.com/?next=https://paypal.com")]
    [InlineData("http://localhost:3000/")]
    [InlineData("file:///C:/dokument.pdf")]
    public void Ordinary_page_is_archived(string url) => Assert.True(CapturePolicy.Allows("msedge", "Faqe", url));

    [Theory]
    [InlineData("code", "Program.cs", true)]
    [InlineData("KeePassXC", "Baza ime", false)]
    [InlineData("1Password", "Vault", false)]
    [InlineData("code", "Ndrysho fjalëkalimin", false)]
    [InlineData("firefox", "Mozilla Firefox Private Browsing", false)]
    public void Apps_are_checked_without_an_address(string app, string title, bool allowed) =>
        Assert.Equal(allowed, CapturePolicy.Allows(app, title, CapturePolicy.IsBrowser(app) ? "https://example.com" : ""));

    [Theory]
    [InlineData("Banka - Google Chrome (Incognito)", true)]
    [InlineData("Banka - Google Chrome (E fshehtë)", true)]
    [InlineData("Banka - Microsoft Edge (InPrivate)", true)]
    [InlineData("Banka - Google Chrome", false)]
    [InlineData("Udhëzues për Chrome (2026) - Google Chrome", false)]
    [InlineData("Faqe - Google Chrome - Ana (Punë)", false)]
    public void Private_window_is_recognised_by_its_inner_name(string name, bool expected) => Assert.Equal(expected, Capture.IsPrivateName(name));

    [Theory]
    [InlineData("https://ana:sekret@example.com/a?token=abc&q=deti&code=9#pjesa", "https://example.com/a?q=deti")]
    [InlineData("https://www.youtube.com/watch?v=abc&utm_source=x", "https://www.youtube.com/watch?v=abc")]
    [InlineData("https://example.com/reset?key=1", "https://example.com/reset")]
    [InlineData("edge://settings", "")]
    public void Stored_address_drops_sensitive_parts(string url, string expected) => Assert.Equal(expected, CapturePolicy.CleanUrl(url));

    [Fact]
    public void Saved_sites_replace_the_defaults_and_accept_pasted_addresses()
    {
        Assert.Null(CapturePolicy.SaveSites(["https://www.Example.com/rruga?x=1", " spitali.al ", "", "example.com"]));
        Assert.Equal(["example.com", "spitali.al"], CapturePolicy.Sites);
        Assert.False(CapturePolicy.Allows("chrome", "x", "https://portal.spitali.al/"));
        Assert.True(CapturePolicy.Allows("chrome", "x", "https://www.paypal.com/"));
    }

    [Theory]
    [InlineData("dy fjalë")]
    [InlineData("*")]
    [InlineData("https://")]
    public void Unreadable_site_is_reported_and_nothing_changes(string line)
    {
        CapturePolicy.SaveSites(["spitali.al"]);
        Assert.Equal(line, CapturePolicy.SaveSites(["example.com", line]));
        Assert.Equal(["spitali.al"], CapturePolicy.Sites);
    }
}
