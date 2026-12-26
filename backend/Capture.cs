using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using Condition = System.Windows.Automation.Condition;

static class Capture
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    static readonly string AppsFile = Path.Combine(Store.DataDirectory, "apps.txt");

    public static Captured? Read() => Read(GetForegroundWindow());

    internal static Captured? Read(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !File.Exists(AppsFile)) return null;

        var window = AutomationElement.FromHandle(hwnd);
        using var process = Process.GetProcessById(window.Current.ProcessId);
        var app = process.ProcessName;
        var title = window.Current.Name;
        if (!File.ReadAllLines(AppsFile).Any(x => x.Trim().Equals(app, StringComparison.OrdinalIgnoreCase))) return null;

        // Chromium and Firefox windows, which include apps such as VS Code and Slack.
        if (window.Current.ClassName is "Chrome_WidgetWin_1" or "MozillaWindowClass") return ReadWeb(window, app, title);
        if (CapturePolicy.IsBrowser(app) || !CapturePolicy.Allows(app, title, "")) return null;
        return VisibleText(window) is { Length: > 0 } text ? new Captured(app, title, text, "") : null;
    }

    static Captured? ReadWeb(AutomationElement window, string app, string title)
    {
        var browser = CapturePolicy.IsBrowser(app);
        if (!browser && !CapturePolicy.Allows(app, title, "")) return null;
        // Chromium must show that the window is not private. Firefox marks private windows in the title.
        var isPrivate = browser && !app.Equals("firefox", StringComparison.OrdinalIgnoreCase);
        var addresses = new List<(AutomationElement Page, string Url)>();
        var text = new WebText
        {
            Root = name => isPrivate = isPrivate && IsPrivateName(name),
            Enter = (page, url) =>
            {
                if (!browser) return true;
                if (!CapturePolicy.IsPage(url, out _)) return false;
                if (isPrivate || !CapturePolicy.Allows(app, title, url)) return null;
                addresses.Add((page, url));
                return true;
            }
        };
        if (!text.Read(window) || text.ToString() is not { Length: > 0 } found) return null;
        // The user may have moved to an excluded page while the text was being read.
        if (addresses.Any(x => WebText.Address(x.Page.GetCurrentPropertyValue(ValuePattern.ValueProperty)) != x.Url)) return null;
        return new Captured(app, title, found, browser ? CapturePolicy.CleanUrl(addresses[0].Url) : "");
    }

    // Chrome does not mark Incognito in the window title. Chromium names the element inside the window
    // "… - Google Chrome (Incognito)" or "… - Microsoft Edge (InPrivate)", with the brackets in every language.
    internal static bool IsPrivateName(string name) =>
        Regex.IsMatch(name, @"(?:Chrome|Chromium|Edge|Brave|Opera|Vivaldi)[^-()]*\([^()]+\)\s*$", RegexOptions.CultureInvariant);

    static string VisibleText(AutomationElement window)
    {
        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));

        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsPasswordProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.FrameworkIdProperty);
        cache.Add(TextPattern.Pattern);
        AutomationElementCollection found;
        using (cache.Activate()) found = window.FindAll(TreeScope.Descendants, condition);

        var lines = new List<string>();
        // A document's text already holds the text of the elements inside it, which follow it in the list.
        bool Known(string text) => lines.Any(x => x.Contains(text, StringComparison.Ordinal));
        foreach (AutomationElement el in found)
        {
            if (el.Cached.IsPassword || el.Cached.IsOffscreen) continue;
            var text = el.Cached.Name.Trim();
            if (el.Cached.FrameworkId == "Chrome")
            {
                // A web page inside a desktop app, as in Teams.
                if (el.Cached.ControlType != ControlType.Document) continue;
                var page = new WebText();
                page.Read(el, inPage: true);
                text = page.ToString();
            }
            else if (el.TryGetCachedPattern(TextPattern.Pattern, out var pattern))
            {
                // Reading a pattern asks the other program again, so it is skipped for text that is already here.
                if (text.Length > 1 && Known(text)) continue;
                text = string.Join("\n", ((TextPattern)pattern).GetVisibleRanges().Select(r => r.GetText(5000))).Trim();
            }
            if (text.Length > 1 && !Known(text)) lines.Add(text);
        }
        return string.Join("\n", lines);
    }

    // Asking a browser for its visible text takes over 30 seconds on a long page. Walking the elements and
    // skipping everything scrolled out of view gives the same text quickly, and only from inside the page.
    sealed class WebText
    {
        // Elements whose words are not always repeated in a text element inside them.
        static readonly ControlType[] Labelled = { ControlType.Edit, ControlType.Hyperlink, ControlType.ListItem, ControlType.TreeItem,
            ControlType.DataItem, ControlType.TabItem, ControlType.HeaderItem };

        static readonly Condition OnScreen = new AndCondition(
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new PropertyCondition(AutomationElement.IsPasswordProperty, false));

        readonly StringBuilder text = new();
        Rect last = Rect.Empty;

        // Receives the name of the browser's root element, which comes before any page.
        public Action<string> Root { get; init; } = _ => { };
        // Decides for each page: true reads it, false skips it and null rejects the whole window.
        public Func<AutomationElement, string, bool?> Enter { get; init; } = (_, _) => true;

        public override string ToString() => text.ToString().Trim();
        public static string Address(object value) => value as string ?? "";

        public bool Read(AutomationElement parent, bool inPage = false)
        {
            var cache = new CacheRequest();
            foreach (var property in new[] { AutomationElement.NameProperty, AutomationElement.ClassNameProperty,
                AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, ValuePattern.ValueProperty })
                cache.Add(property);
            using (cache.Activate()) return Walk(parent, inPage);
        }

        bool Walk(AutomationElement parent, bool inPage)
        {
            foreach (AutomationElement element in parent.FindAll(TreeScope.Children, OnScreen))
            {
                var (type, name, at) = (element.Cached.ControlType, element.Cached.Name, element.Cached.BoundingRectangle);
                var value = Address(element.GetCachedPropertyValue(ValuePattern.ValueProperty));
                if (element.Cached.ClassName == "BrowserRootView") Root(name);
                if (inPage && type == ControlType.Text) { Append(name, at); continue; }

                var enters = !inPage && type == ControlType.Document;
                if (enters)
                {
                    var allowed = Enter(element, value);
                    if (allowed is null) return false;
                    if (allowed is false) continue;
                }
                var before = text.Length;
                if (!Walk(element, inPage || enters)) return false;
                if (inPage && text.Length == before && Labelled.Contains(type)) Append(type == ControlType.Edit ? value : name, at);
            }
            return true;
        }

        // Links and bold words are separate elements, so pieces on the same line are joined again.
        void Append(string piece, Rect at)
        {
            if (string.IsNullOrWhiteSpace(piece)) return;
            var sameLine = !last.IsEmpty && !at.IsEmpty && at.Top < last.Bottom - 2 && last.Top < at.Bottom - 2;
            if (text.Length > 0 && !sameLine) text.Append('\n');
            else if (text.Length > 0 && at.Left - last.Right > 2 && !char.IsWhiteSpace(text[^1]) && !char.IsWhiteSpace(piece[0])) text.Append(' ');
            text.Append(piece);
            last = at;
        }
    }
}
