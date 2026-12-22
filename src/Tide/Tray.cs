using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Windows.Forms;

static class Tray
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide");

    public static void Run()
    {
        var thread = new Thread(() => System.Windows.Forms.Application.Run(new TideContext()));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
    }

    sealed class TideContext : ApplicationContext
    {
        readonly NotifyIcon icon;
        readonly ToolStripMenuItem toggle;
        public TideContext()
        {
            toggle = new ToolStripMenuItem(); toggle.Click += (_, _) => Toggle();
            var menu = new ContextMenuStrip();
            menu.Items.Add("Hap panelin Tide", null, (_, _) => OpenDashboard());
            menu.Items.Add(toggle);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Ndalo Tide", null, (_, _) => Stop());
            icon = new NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Text = "Tide · Arkivi lokal", ContextMenuStrip = menu, Visible = true };
            icon.DoubleClick += (_, _) => OpenDashboard();
            UpdateToggle();
        }

        void UpdateToggle() => toggle.Text = File.Exists(Path.Combine(Root,"paused.flag")) ? "Vazhdo kapjen" : "Pauzo kapjen";
        void Toggle()
        {
            var paused = Path.Combine(Root,"paused.flag");
            if (File.Exists(paused)) File.Delete(paused); else File.WriteAllText(paused,"1");
            UpdateToggle();
        }
        void OpenDashboard()
        {
            var portFile = Path.Combine(Root,"effective-port");
            if (File.Exists(portFile)) Process.Start(new ProcessStartInfo($"http://127.0.0.1:{File.ReadAllText(portFile).Trim()}/") { UseShellExecute=true });
        }
        void Stop()
        {
            try
            {
                var port = File.ReadAllText(Path.Combine(Root,"effective-port")).Trim();
                var token = File.ReadAllText(Path.Combine(Root,"api-token")).Trim();
                using var client = new HttpClient(); client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",token);
                client.PostAsync($"http://127.0.0.1:{port}/control/stop",new StringContent("{}")).GetAwaiter().GetResult();
            }
            catch { }
            icon.Visible=false; icon.Dispose(); ExitThread();
        }
        protected override void ExitThreadCore() { icon.Visible=false; icon.Dispose(); base.ExitThreadCore(); }
    }
}
