using System.Diagnostics;
using System.IO;

static class DesktopPanel
{
    public static void Open()
    {
        var file = Path.Combine(Store.DataDirectory, "effective-port");
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file), out var port) || port is < 3333 or > 3400)
            return;

        var url = $"http://127.0.0.1:{port}/";
        var browsers = OperatingSystem.IsMacOS()
            ? new[] { "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                      "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge" }
            : new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles,
                      Environment.SpecialFolder.LocalApplicationData }
                .SelectMany(folder => new[] { "Microsoft/Edge/Application/msedge.exe", "Google/Chrome/Application/chrome.exe" }
                    .Select(path => Path.Combine(Environment.GetFolderPath(folder), path))).ToArray();

        foreach (var browser in browsers.Where(File.Exists))
        {
            try
            {
                var start = new ProcessStartInfo(browser) { UseShellExecute = false };
                start.ArgumentList.Add("--app=" + url);
                start.ArgumentList.Add("--window-size=1280,850");
                using var process = Process.Start(start);
                if (process != null) return;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
