using System.IO;
using System.Net.Sockets;
using System.Windows.Forms;
using Velopack;

// Tide the way a person starts it: from the shortcut, together with Windows or from the installer.
// One program reads, answers the dashboard and keeps the icon by the clock.
static class DesktopApp
{
    // Started without opening the panel, and started again by the updater.
    public const string Background = "background", Updated = "updated";

    public static bool Handles(string? command) =>
        command is null or Background or Updated || command.StartsWith("--velo", StringComparison.OrdinalIgnoreCase);

    public static void Run(string[] args)
    {
        // The installer starts Tide for a moment to finish its work. Such a start ends inside this call, before the archive is touched.
        // Updates wait until it is certain that no other Tide is running.
        VelopackApp.Build().SetArgs(args).SetAutoApplyOnStartup(false)
            .OnAfterInstallFastCallback(_ => Autostart.Set(true))
            .OnBeforeUninstallFastCallback(_ => Autostart.Set(false))
            .Run();
        Updates.Open();

        var openPanel = !args.Contains(Background);
        Directory.CreateDirectory(Store.DataDirectory);
        using var running = Daemon.Hold();
        if (running == null)
        {
            if (openPanel && Answers()) DesktopPanel.Open();
            return;
        }
        // An update that fails starts the old version again, and that one must not try at once and go round in circles.
        if (!args.Contains(Updated) && Updates.ApplyAtStart(args)) return;

        KeepErrors();
        using var shutdown = new CancellationTokenSource();
        var tray = Tray.Show(shutdown);
        try
        {
            Updates.Start(shutdown);
            Recorder.RunWithDashboard(shutdown, openPanel, running);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            MessageBox.Show("Tide u ndal nga një gabim:\n\n" + e.Message + "\n\nHollësitë janë te " + ErrorsPath, "Tide", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        shutdown.Cancel();
        tray.Join(2000); // Takes the icon away.
    }

    // Right after the computer starts, the other Tide may still be opening the archive.
    static bool Answers()
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                using var client = new TcpClient();
                client.Connect("127.0.0.1", int.Parse(File.ReadAllText(Path.Combine(Store.DataDirectory, "effective-port"))));
                return true;
            }
            catch (Exception e) when (e is SocketException or IOException or FormatException) { Thread.Sleep(250); }
        }
        return false;
    }

    static readonly string ErrorsPath = Path.Combine(Store.DataDirectory, "errors.log");

    // Without a console nobody would see what went wrong. The file stays on this computer and starts over at one megabyte.
    static void KeepErrors()
    {
        try
        {
            var file = new FileInfo(ErrorsPath);
            Console.SetError(new StreamWriter(ErrorsPath, append: file.Exists && file.Length < 1_000_000) { AutoFlush = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
