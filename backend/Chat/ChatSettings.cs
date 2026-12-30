using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// What the person allowed. No text leaves this computer before they switch the chat on and give a key.
sealed record ChatSettings(bool Allowed, string[] Never, int DailyLimit)
{
    public static readonly int[] Limits = [20, 50, 100];

    // Conversations with other people stay here unless the person decides otherwise.
    static readonly string[] Messengers = ["whatsapp", "signal", "telegram", "viber", "messenger"];
    static readonly string SettingsPath = Path.Combine(Store.DataDirectory, "chat.json"), KeyPath = Path.Combine(Store.DataDirectory, "claude-key");

    public static ChatSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath) && JsonSerializer.Deserialize<ChatSettings>(File.ReadAllText(SettingsPath)) is { Never: not null } saved && Limits.Contains(saved.DailyLimit)) return saved;
        }
        catch (JsonException) { } // After a damaged file the person is asked again.
        return new(false, Messengers, 50);
    }

    public void Save() => PrivateFile.Write(SettingsPath, JsonSerializer.Serialize(this));

    // "whatsapp" also stands for "WhatsApp.Root" on Windows and "net.whatsapp.WhatsApp" on a Mac.
    static bool Means(string rule, string app) => app.Equals(rule, StringComparison.OrdinalIgnoreCase) || app.Split('.').Contains(rule, StringComparer.OrdinalIgnoreCase);

    public bool MaySend(string app) => !Never.Any(rule => Means(rule, app));

    public ChatSettings With(string app, bool send) => MaySend(app) == send ? this
        : this with { Never = send ? Never.Where(rule => !Means(rule, app)).ToArray() : [.. Never, app] };

    public static string? Key
    {
        get
        {
            try { return File.Exists(KeyPath) ? Encoding.UTF8.GetString(Unlock(Convert.FromBase64String(File.ReadAllText(KeyPath)))) : null; }
            catch (Exception e) when (e is FormatException or CryptographicException) { return null; } // It was copied from another computer or account.
        }
        set
        {
            if (value == null) File.Delete(KeyPath);
            else PrivateFile.Write(KeyPath, Convert.ToBase64String(Lock(Encoding.UTF8.GetBytes(value))));
        }
    }

#if WINDOWS
    // Only this Windows account can read it back.
    static byte[] Lock(byte[] key) => ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
    static byte[] Unlock(byte[] key) => ProtectedData.Unprotect(key, null, DataProtectionScope.CurrentUser);
#else
    // The file itself is readable only by this person.
    static byte[] Lock(byte[] key) => key;
    static byte[] Unlock(byte[] key) => key;
#endif
}
