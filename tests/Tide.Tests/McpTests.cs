using System.Text.Json.Nodes;

public class McpTests
{
    static JsonNode Send(Store store, string line) => JsonNode.Parse(Mcp.Handle(store, line)!)!;
    static JsonNode CallTool(Store store, string name, string arguments) =>
        Send(store, $$$"""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"{{{name}}}","arguments":{{{arguments}}}}}""");
    static string Text(JsonNode reply) => (string)reply["result"]!["content"]![0]!["text"]!;

    [Theory]
    [InlineData("""{"id":1}""")]
    [InlineData("""{"id":"1"}""")]
    public void Snapshot_opens_with_a_numeric_or_text_id(string arguments)
    {
        using var archive = new TestArchive();
        archive.Store.Add("code", "Plani", "përmbajtja e plotë");

        var reply = CallTool(archive.Store, "open_snapshot", arguments);

        Assert.Contains("përmbajtja e plotë", Text(reply));
        Assert.False((bool)reply["result"]!["isError"]!);
        Assert.Equal(7, (int)reply["id"]!);
    }

    [Theory]
    [InlineData("jo json")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")]
    public void Unreadable_messages_and_notifications_get_no_reply(string line)
    {
        using var archive = new TestArchive();
        Assert.Null(Mcp.Handle(archive.Store, line));
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":[]}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_memory","arguments":[1]}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_entity","arguments":{"name":{"a":1}}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":5}""")]
    public void Odd_requests_still_get_a_reply(string line)
    {
        using var archive = new TestArchive();
        Assert.Equal(1, (int)Send(archive.Store, line)["id"]!);
    }

    [Fact]
    public void Failing_or_unknown_tool_is_reported_as_an_error()
    {
        var archive = new TestArchive();
        Assert.True((bool)CallTool(archive.Store, "nuk_ekziston", "{}")["result"]!["isError"]!);
        archive.Dispose();
        Assert.True((bool)CallTool(archive.Store, "search_memory", """{"query":"x"}""")["result"]!["isError"]!);
    }
}
