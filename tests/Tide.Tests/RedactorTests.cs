using System.Diagnostics;

public class RedactorTests
{
    // Built from parts so that secret scanners do not flag this file.
    static readonly string GitHubToken = "ghp_" + "a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6q7R8";
    static readonly string AwsKey = "AKIA" + "IOSFODNN7EXAMPLE";

    [Theory]
    [InlineData("Karta 4111 1111 1111 1111 skadon 12/29", "4111", Redactor.Card)]
    [InlineData("4111-1111-1111-1111", "1111", Redactor.Card)]
    [InlineData("Visa 4111111111111111.", "4111", Redactor.Card)]
    [InlineData("4111 1111 1111 1111 123", "4111", Redactor.Card)]
    [InlineData("Amex 3782 822463 10005", "822463", Redactor.Card)]
    [InlineData("5555 5555 5555 4444", "5555", Redactor.Card)]
    [InlineData("Paguaj te AL47 2121 1009 0000 0002 3569 8741 SHUMA 500", "2121", Redactor.Iban)]
    [InlineData("IBAN: DE89370400440532013000", "3704", Redactor.Iban)]
    [InlineData("SSN 078-05-1120", "078-05", Redactor.PersonalNumber)]
    [InlineData("Numri personal: I05101999Q", "I05101999", Redactor.PersonalNumber)]
    [InlineData("NID J95512123A, Tiranë", "J95512123", Redactor.PersonalNumber)]
    [InlineData("nid j95512123a", "j95512123", Redactor.PersonalNumber)]
    [InlineData("Numri personal: J93512123A", "J93512123", Redactor.PersonalNumber)]
    [InlineData("Nr. personal / Personal No.\nJ98512123A", "J98512123", Redactor.PersonalNumber)]
    [InlineData("Numri personal (NID): j93512123a", "j93512123", Redactor.PersonalNumber)]
    [InlineData("Password: hunter22", "hunter22", Redactor.Password)]
    [InlineData("Fjalëkalimi: Tirana2026!", "Tirana2026", Redactor.Password)]
    [InlineData("DB_PASSWORD=s3cr3t-vlera", "s3cr3t", Redactor.Password)]
    [InlineData("""{"password": "dy fjale sekrete"}""", "sekrete", Redactor.Password)]
    [InlineData("Server=x;Password=abc123;Port=1", "abc123", Redactor.Password)]
    [InlineData("postgres://admin:shumeSekret@db.example/x", "shumeSekret", Redactor.Password)]
    [InlineData("api_key = 9f8e7d6c5b4a39281706", "9f8e7d6c", Redactor.Key)]
    [InlineData("Authorization: Bearer abcdef0123456789abcdef", "abcdef0123", Redactor.Key)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIEabc\nxyz\n-----END RSA PRIVATE KEY-----", "MIIE", Redactor.Key)]
    [InlineData("-----BEGIN PRIVATE KEY-----\nMIIEabc e prerë", "MIIE", Redactor.Key)]
    public void Secrets_are_masked(string text, string secret, string marker)
    {
        var clean = Redactor.Clean(text);
        Assert.DoesNotContain(secret, clean);
        Assert.Contains(marker, clean);
        Assert.Equal(clean, Redactor.Clean(clean));
    }

    [Fact]
    public void Service_tokens_are_masked()
    {
        foreach (var token in new[] { GitHubToken, AwsKey, "sk-" + "ant-api03-abcdefghij0123456789", "eyJ" + "hbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2lnbmF0dXJhMTIz" })
            Assert.Equal($"para {Redactor.Key} pas", Redactor.Clean($"para {token} pas"));
    }

    [Theory]
    [InlineData("Telefono +355 69 123 4567 ose 042 234 567")]
    [InlineData("Takimi më 2026-12-26 në orën 18:05, dhoma 412")]
    [InlineData("commit 76c1e52a675d11ff61301bb2c796d4f27dd5afd8")]
    [InlineData("Porosia 4111111111111112 dhe fatura 1234567890123456")]
    [InlineData("Vitet 2023 2024 2025 2026 2027")]
    [InlineData("1766769600000 është koha në milisekonda")]
    [InlineData("class=\"sk-loading-spinner-container-large\"")]
    [InlineData("CancellationToken cancellationToken = default")]
    [InlineData("options.Password.RequiredLength = 12")]
    [InlineData("Harrove fjalëkalimin? Kliko këtu")]
    [InlineData("ana@example.com · Ana Doda")]
    [InlineData("NIPT L41501011G dhe K11715005L")]
    [InlineData("NIPT J93512123A")]
    [InlineData("AL PACINO DHE ROBERT DE NIRO")]
    [InlineData("")]
    public void Ordinary_text_is_untouched(string text) => Assert.Equal(text, Redactor.Clean(text));

    [Theory]
    [InlineData("4 1 2 3 ")]
    [InlineData("AL47 2121 ")]
    [InlineData("password password=")]
    [InlineData("-----BEGIN PRIVATE KEY----- ")]
    [InlineData("aaaaaaaaaa")]
    public void Large_text_does_not_stall_the_recorder(string pattern)
    {
        var text = string.Concat(Enumerable.Repeat(pattern, 200_000 / pattern.Length));
        var time = Stopwatch.StartNew();
        Redactor.Clean(text);
        Assert.True(time.Elapsed < TimeSpan.FromSeconds(3), $"{time.Elapsed}");
    }
}
