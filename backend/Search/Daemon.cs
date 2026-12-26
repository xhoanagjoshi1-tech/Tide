using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

// Claude and the command line run as separate programs. They ask the Tide that is already running,
// so the model is in memory once and not in each of them.
static class Daemon
{
    static readonly string LockPath = Path.Combine(Store.DataDirectory, "running.lock");

    // Held until the program ends. The system lets go of it even when the program crashes.
    // Another program may be looking at this very moment, so Tide tries for a fifth of a second when it starts.
    public static FileStream? Hold(int attempts = 10)
    {
        while (true)
        {
            try { return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException)
            {
                if (--attempts <= 0) return null;
                Thread.Sleep(20);
            }
        }
    }

    // Without this check the question could reach another program that took the port after Tide stopped.
    static bool Runs()
    {
        if (!File.Exists(LockPath)) return false;
        using var free = Hold(attempts: 1);
        return free == null;
    }

    public static string Search(Store store, string question, string since = "")
    {
        try
        {
            if (Meaning.Installed && Runs())
            {
                using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Read("api-token"));
                var address = $"http://127.0.0.1:{Read("effective-port")}/search?q={Uri.EscapeDataString(question)}&since={Uri.EscapeDataString(since)}";
                using var answer = JsonDocument.Parse(client.GetStringAsync(address).GetAwaiter().GetResult());
                if (answer.RootElement.GetProperty("results").GetString() is { } results) return results;
            }
        }
        // The words alone still find most of it.
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException) { Console.Error.WriteLine(e.Message); }
        return store.Search(question, since);
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Store.DataDirectory, file)).Trim();
}
