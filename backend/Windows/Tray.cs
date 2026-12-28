using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

// The icon by the clock.
static class Tray
{
    static readonly string Paused = Path.Combine(Store.DataDirectory, "paused.flag"), Apps = Path.Combine(Store.DataDirectory, "apps.txt");

    public static Thread Show(CancellationTokenSource shutdown)
    {
        var thread = new Thread(() => Run(shutdown)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    static void Run(CancellationTokenSource shutdown)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Hap Tide", null, (_, _) => DesktopPanel.Open());
        var toggle = menu.Items.Add("", null, (_, _) => Toggle());
        var update = menu.Items.Add("", null, (_, _) => Updates.Restart(shutdown));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Ndalo Tide", null, (_, _) => shutdown.Cancel());
        // The dashboard changes the same things, so the menu looks at them each time it opens.
        menu.Opening += (_, _) =>
        {
            toggle.Text = File.Exists(Paused) ? "Nis regjistrimin" : "Ndalo regjistrimin";
            toggle.Enabled = File.Exists(Apps);
            update.Text = "Rinis dhe kalo në versionin " + Updates.Ready;
            update.Visible = Updates.Ready != null;
        };

        using var picture = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tide.ico")!;
        using var icon = new NotifyIcon { Icon = new Icon(picture, SystemInformation.SmallIconSize), Text = "Tide", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => DesktopPanel.Open();

        _ = menu.Handle; // Lets another thread reach this one.
        using var stop = shutdown.Token.Register(() => menu.BeginInvoke(Application.ExitThread));
        Application.Run();
        icon.Visible = false; // Otherwise the icon stays until the mouse passes over it.
    }

    static void Toggle()
    {
        if (File.Exists(Paused)) File.Delete(Paused); else File.WriteAllText(Paused, "1");
        CaptureSchedule.Changed.Set();
    }
}
