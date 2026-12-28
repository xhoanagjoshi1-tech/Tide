using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

[Collection("settings")]
public class ProgramTests(RunningApi api) : IClassFixture<RunningApi>
{
    [Fact]
    public async Task The_dashboard_learns_the_version()
    {
        var program = await api.Client.GetFromJsonAsync<JsonObject>("/app");

        Assert.Equal(LocalApi.Version, (string)program!["version"]!);
        Assert.False((bool)program["installed"]!);
    }

#if WINDOWS
    [Fact]
    public async Task A_copy_that_is_not_installed_leaves_Windows_alone()
    {
        var before = Autostart.On();

        var program = await (await api.Client.PostAsJsonAsync("/app", new { autostart = !before, updates = false })).Content.ReadFromJsonAsync<JsonObject>();

        Assert.Equal(before, Autostart.On());
        Assert.True((bool)program!["updates"]!);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("background", true)]
    [InlineData("updated", true)]
    [InlineData("--veloapp-install", true)]
    [InlineData("mcp", false)]
    [InlineData("daemon", false)]
    [InlineData("search", false)]
    public void Only_a_start_by_the_person_or_the_installer_opens_the_program(string? command, bool opens) =>
        Assert.Equal(opens, DesktopApp.Handles(command));
#endif
}

[Collection("settings")]
public class AddressTests
{
    [Fact]
    public async Task Tide_returns_to_the_address_of_the_last_time()
    {
        var file = Path.Combine(Store.DataDirectory, "effective-port");
        await File.WriteAllTextAsync(file, "3387");
        using var shutdown = new CancellationTokenSource();

        var server = LocalApi.Run(shutdown);

        Assert.Equal("3387", await File.ReadAllTextAsync(file));
        shutdown.Cancel();
        await server;
    }
}

#if WINDOWS
public sealed class AutostartTests : IDisposable
{
    // A place of its own, so the tests never change what starts on this computer.
    readonly string root = $@"Software\TideTests-{Guid.NewGuid():N}\";

    [Fact]
    public void Starts_with_Windows_only_while_it_is_on()
    {
        Assert.False(Autostart.On(root));

        Autostart.Set(true, root);
        Assert.True(Autostart.On(root));
        using (var run = Registry.CurrentUser.OpenSubKey(root + "Run"))
            Assert.Equal($"\"{Environment.ProcessPath}\" background", run!.GetValue("Tide"));

        Autostart.Set(false, root);
        Assert.False(Autostart.On(root));
    }

    [Fact]
    public void Respects_the_choice_made_in_Task_Manager()
    {
        Autostart.Set(true, root);
        using (var choices = Registry.CurrentUser.CreateSubKey(root + @"Explorer\StartupApproved\Run"))
            choices.SetValue("Tide", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.False(Autostart.On(root));

        Autostart.Set(true, root);
        Assert.True(Autostart.On(root));
    }

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(root.TrimEnd('\\'), throwOnMissingSubKey: false);
}
#endif
