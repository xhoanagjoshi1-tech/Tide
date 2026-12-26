using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

public sealed class RunningApi : IDisposable
{
    readonly CancellationTokenSource shutdown = new();
    readonly HttpListener blocker = new();
    readonly Task server;
    public HttpClient Client { get; }
    public string Token { get; }

    public RunningApi()
    {
        // Another program, such as Goldfish, may already own the first port.
        blocker.Prefixes.Add("http://127.0.0.1:3333/");
        try { blocker.Start(); } catch (HttpListenerException) { }
        server = LocalApi.Run(shutdown);
        Token = File.ReadAllText(Path.Combine(Store.DataDirectory, "api-token"));
        Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{File.ReadAllText(Path.Combine(Store.DataDirectory, "effective-port"))}") };
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }

    public void Dispose()
    {
        shutdown.Cancel();
        server.Wait(TimeSpan.FromSeconds(5));
        Client.Dispose();
        try { blocker.Close(); } catch (ObjectDisposedException) { }
    }
}

public class LocalApiTests(RunningApi api) : IClassFixture<RunningApi>
{
    [Fact]
    public void Dashboard_starts_when_the_first_port_is_taken() => Assert.NotEqual(3333, api.Client.BaseAddress!.Port);

    [Fact]
    public async Task Entities_use_the_names_the_dashboard_reads()
    {
        await api.Client.PostAsJsonAsync("/wiki/entity", new { name = "Tide-Cloud", kind = "project", summary = "Portali" });

        var data = await api.Client.GetFromJsonAsync<JsonObject>("/wiki/entities?q=Tide-Cloud");

        var entity = Assert.Single(data!["entities"]!.AsArray())!.AsObject();
        Assert.Equal(["name", "kind", "summary", "firstSeen", "lastSeen", "snapshotCount"], entity.Select(x => x.Key));
    }

    [Theory]
    [InlineData("Projekti-Alfa")]
    [InlineData("Çlirim Hoxha")]
    public async Task Entity_page_opens_by_exact_name(string name)
    {
        using (var store = new Store()) store.Add("code", "Shënime " + name, $"Takim për {name} nesër");
        await api.Client.PostAsJsonAsync("/wiki/entity", new { name, kind = "topic", summary = "" });

        var data = await api.Client.GetFromJsonAsync<JsonObject>("/wiki/page?name=" + Uri.EscapeDataString(name));

        Assert.Contains($"Takim për {name}", (string)data!["page"]!);
    }

    [Theory]
    [InlineData("/search?q=x")]
    [InlineData("/wiki/entities")]
    [InlineData("/snapshots?ids=1")]
    public async Task Archive_requires_the_token(string path)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/app.js")]
    [InlineData("/auth.js")]
    public async Task Public_files_do_not_contain_the_token(string path)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        Assert.DoesNotContain(api.Token, await anonymous.GetStringAsync(path));
    }
}
