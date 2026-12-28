using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

static class DesktopPanel
{
    // Asks the Tide that is running for a ticket. Only programs of this person can read its key.
    public static void Open()
    {
        var file = Path.Combine(Store.DataDirectory, "effective-port");
        if (!File.Exists(file) || !int.TryParse(File.ReadAllText(file), out var port) || port is < 3333 or > 3400)
            return;
        var ticket = "";
        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/ticket") { Content = new StringContent("") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", File.ReadAllText(Path.Combine(Store.DataDirectory, "api-token")).Trim());
            using var response = http.Send(request);
            using var answer = JsonDocument.Parse(response.EnsureSuccessStatusCode().Content.ReadAsStream());
            ticket = answer.RootElement.GetProperty("ticket").GetString();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException or KeyNotFoundException) { }
        Open(port, ticket);
    }

    public static void Open(int port, string? ticket)
    {
        // The part after # never leaves the browser, and the page removes it at once.
        var url = $"http://127.0.0.1:{port}/" + (string.IsNullOrEmpty(ticket) ? "" : "#hyrja=" + ticket);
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
