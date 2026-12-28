using Microsoft.Data.Sqlite;

namespace Tide.Cloud.Services;

// One checked copy of the database for each day the portal runs, and one before a new version changes it.
public sealed class Backups(string database, string folder, TimeProvider clock, ILogger<Backups> logger) : BackgroundService
{
    const int DaysKept = 14, ChangesKept = 5;

    // Looks often instead of waiting a whole day, because a laptop sleeps.
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), clock);
        do
        {
            try { MakeDaily(); }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { logger.LogError(e, "Kopja rezervë nuk u bë."); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public void MakeDaily() => Make($"portal-{clock.GetLocalNow():yyyy-MM-dd}.db", "portal-????-??-??.db", DaysKept);

    public void MakeBeforeChange()
    {
        if (File.Exists(database)) Make($"para-ndryshimit-{clock.GetLocalNow():yyyy-MM-dd-HHmmss}.db", "para-ndryshimit-*.db", ChangesKept);
    }

    void Make(string name, string others, int kept)
    {
        var path = Path.Combine(Directory.CreateDirectory(folder).FullName, name);
        if (File.Exists(path)) return;
        var unfinished = path + ".tmp";
        File.Delete(unfinished);
        using (var from = Open(database, SqliteOpenMode.ReadWrite))
        using (var to = Open(unfinished, SqliteOpenMode.ReadWriteCreate))
        {
            from.BackupDatabase(to);
            Ask(to, "PRAGMA journal_mode=DELETE");
            if (Ask(to, "PRAGMA quick_check") is not "ok") throw new IOException("Kopja rezervë doli e dëmtuar.");
        }
        File.Move(unfinished, path);
        logger.LogInformation("Kopja rezervë u bë: {Path}", path);
        // Older copies go only after a new one is safely in place. The names sort by date.
        foreach (var old in Directory.GetFiles(folder, others).OrderDescending(StringComparer.Ordinal).Skip(kept)) File.Delete(old);
    }

    static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    static string? Ask(SqliteConnection connection, string question)
    {
        using var command = connection.CreateCommand();
        command.CommandText = question;
        return command.ExecuteScalar() as string;
    }
}
