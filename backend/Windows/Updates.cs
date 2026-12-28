using System.IO;
using Velopack;
using Velopack.Sources;

// New versions of an installed Tide, from the latest release of the project on GitHub. The question says which version asks, and nothing else about the person.
static class Updates
{
    // The plain download address. The API of GitHub answers only sixty questions an hour from one internet connection.
    const string Latest = "https://github.com/xhoanagjoshi1-tech/Tide/releases/latest/download";
    static readonly string Off = Path.Combine(Store.DataDirectory, "updates-off.flag");
    static readonly SemaphoreSlim Gate = new(1);
    static readonly AutoResetEvent Changed = new(false);
    static UpdateManager? manager;
    static int progress;
    static bool looked;
    static string problem = "";

    // A copy started from the source code, or by one of the commands, has nothing to update.
    public static bool Installed => manager is { IsInstalled: true };

    public static void Open() => manager = Environment.GetEnvironmentVariable("TIDE_UPDATES") is { Length: > 0 } folder
        ? new(folder) // Tries an update before it is published.
        : new(new SimpleWebSource(Latest));

    // The version that is downloaded and waits for a new start.
    public static string? Ready => Installed ? manager!.UpdatePendingRestart?.Version.ToString() : null;

    public static bool Allowed
    {
        get => !File.Exists(Off);
        set
        {
            if (value) File.Delete(Off); else File.WriteAllText(Off, "1");
            Changed.Set();
        }
    }

    public static object State => new
    {
        version = LocalApi.Version, installed = Installed, autostart = Autostart.On(), updates = Allowed, looking = Gate.CurrentCount == 0, looked, progress, ready = Ready, problem
    };

    public static void Start(CancellationTokenSource shutdown)
    {
        if (!Installed) return;
        new Thread(() =>
        {
            // The first minute belongs to the person who has just started the computer.
            var wait = TimeSpan.FromMinutes(1);
            while (WaitHandle.WaitAny([shutdown.Token.WaitHandle, Changed], wait) != 0)
            {
                if (Allowed) Look().GetAwaiter().GetResult();
                wait = TimeSpan.FromHours(6);
            }
        }) { IsBackground = true }.Start();
    }

    public static async Task Look()
    {
        if (!Installed || !await Gate.WaitAsync(0)) return;
        try
        {
            problem = "";
            progress = 0;
            if (await manager!.CheckForUpdatesAsync() is { } found)
            {
                await manager.DownloadUpdatesAsync(found, x => progress = x);
                if (Ready == null) problem = "Versioni i ri u shkarkua, por nuk hapet. Shkarko instaluesin nga faqja e Tide në GitHub.";
            }
            looked = true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            problem = "Nuk u mor dot përditësimi. Kontrollo internetin dhe provo përsëri.";
        }
        finally { Gate.Release(); }
    }

    // Before the archive is opened. When there is an update, this Tide must end so that the updater can begin.
    public static bool ApplyAtStart(string[] args) => Apply(silent: args.Contains(DesktopApp.Background), [.. args, DesktopApp.Updated]);

    public static void Restart(CancellationTokenSource shutdown)
    {
        if (Apply(silent: true, [DesktopApp.Background, DesktopApp.Updated])) shutdown.Cancel();
    }

    // The updater waits until this Tide has closed the archive, replaces the program and starts it again.
    static bool Apply(bool silent, string[] args)
    {
        if (!Installed || manager!.UpdatePendingRestart is not { } update) return false;
        manager.WaitExitThenApplyUpdates(update, silent, restart: true, args);
        return true;
    }
}
