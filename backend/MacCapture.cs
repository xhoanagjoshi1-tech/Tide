using System.Diagnostics;
using System.Text.Json;

static class Capture
{
    static readonly string AppsFile = Path.Combine(Store.DataDirectory, "apps.txt");

    static string Invoke(IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "tide-ax"))
            { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(4500))
        {
            process.Kill();
            return "";
        }
        if (process.ExitCode == 2)
            Console.Error.WriteLine("Lejo Accessibility te System Settings > Privacy & Security.");
        return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : "";
    }

    public static bool HasPermission(bool prompt = false) =>
        Invoke(prompt ? new[] { "--permission", "--prompt" } : new[] { "--permission" }).Trim() == "yes";

    public static string[] Running() => Invoke(new[] { "--list" }).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    public static string[] Selected() => !File.Exists(AppsFile) ? Array.Empty<string>() :
        File.ReadAllLines(AppsFile).Where(x => x.Contains('.') && !x.StartsWith('#')).ToArray();

    public static Captured? Read()
    {
        var apps = Selected();
        if (apps.Length == 0) return null;
        var json = Invoke(apps);
        if (json.Length == 0) return null;
        var row = JsonSerializer.Deserialize<string[]>(json)!;
        var url = row.Length > 3 ? row[3] : "";
        return CapturePolicy.Allows(row[0], row[1], url) ? new Captured(row[0], row[1], row[2], CapturePolicy.CleanUrl(url)) : null;
    }
}
