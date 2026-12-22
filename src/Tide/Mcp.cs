using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

static class Mcp
{
    public static void Run(Store store)
    {
        var utf8 = new UTF8Encoding(false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };

        while (input.ReadLine() is { } line)
        {
            var msg = JsonNode.Parse(line)!;
            var id = msg["id"];
            if (id is null) continue;

            object? result = (string?)msg["method"] switch
            {
                "initialize" => new
                {
                    protocolVersion = (string?)msg["params"]?["protocolVersion"],
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "tide", version = "0.1" }
                },
                "ping" => new { },
                "tools/list" => new
                {
                    tools = new[] { new
                    {
                        name = "search_memory",
                        description = "Kërkon në tekstin që përdoruesi ka parë në ekran.",
                        inputSchema = new
                        {
                            type = "object",
                            properties = new
                            {
                                query = new { type = "string", description = "Fjalë kyçe" },
                                since = new { type = "string", description = "Data fillestare, yyyy-MM-dd" }
                            },
                            required = new[] { "query" }
                        }
                    } }
                },
                "tools/call" => new
                {
                    content = new[] { new
                    {
                        type = "text",
                        text = store.Search(
                            (string?)msg["params"]?["arguments"]?["query"] ?? "",
                            (string?)msg["params"]?["arguments"]?["since"] ?? "")
                    } }
                },
                _ => null
            };

            output.WriteLine(result is null
                ? JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code = -32601, message = "Method not found" } })
                : JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }));
        }
    }
}