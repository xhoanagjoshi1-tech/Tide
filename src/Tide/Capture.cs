using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

static class Capture
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    static readonly string AppsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tide", "apps.txt");
    static readonly string[] SkipTitles = { "incognito", "inprivate", "private browsing", "password" };

    public static (string App, string Title, string Text)? Read()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !File.Exists(AppsFile)) return null;

        var window = AutomationElement.FromHandle(hwnd);
        var app = Process.GetProcessById(window.Current.ProcessId).ProcessName;
        var title = window.Current.Name;
        var allowed = File.ReadAllLines(AppsFile).Select(a => a.Trim().ToLower());
        if (!allowed.Contains(app.ToLower()) || SkipTitles.Any(t => title.ToLower().Contains(t)))
            return null;

        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.IsPasswordProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(TextPattern.Pattern);
        AutomationElementCollection found;
        using (cache.Activate()) found = window.FindAll(TreeScope.Descendants, condition);

        var lines = new List<string>();
        var seen = new HashSet<string>();
        foreach (AutomationElement el in found)
        {
            if (el.Cached.IsPassword || el.Cached.IsOffscreen) continue;
            var text = el.Cached.Name;
            if (el.TryGetCachedPattern(TextPattern.Pattern, out var p))
                text = string.Join("\n", ((TextPattern)p).GetVisibleRanges().Select(r => r.GetText(5000)));
            text = text.Trim();
            if (text.Length > 1 && seen.Add(text)) lines.Add(text);
        }
        return lines.Count == 0 ? null : (app, title, string.Join("\n", lines));
    }
}