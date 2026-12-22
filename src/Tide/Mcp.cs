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
            JsonNode? msg;
            try { msg = JsonNode.Parse(line); } catch { continue; }
            var id = msg?["id"];
            if (id is null) continue;
            var method = (string?)msg?["method"];
            object? result = method switch
            {
                "initialize" => new { protocolVersion = (string?)msg?["params"]?["protocolVersion"] ?? "2024-11-05", capabilities = new { tools = new { listChanged = false } }, serverInfo = new { name = "tide", version = "0.2.1" } },
                "ping" => new { },
                "tools/list" => new { tools = new object[] {
                    Tool("search_memory", "Kërkon në kapjet e arkivit Tide.", new { query = new { type="string", description="Fjalët për kërkim" }, since = new { type="string", description="Data fillestare yyyy-MM-dd" } }, new[]{"query"}),
                    Tool("open_snapshot", "Hap tekstin e plotë të një kapjeje me ID ose prefiks hash.", new { id = new { type="string" } }, new[]{"id"}),
                    Tool("list_entities", "Liston njerëzit, projektet dhe temat e nxjerra nga kapjet.", new { query = new { type="string" } }, Array.Empty<string>()),
                    Tool("get_entity", "Shfaq kapjet e lidhura me një entitet.", new { name = new { type="string" } }, new[]{"name"}),
                    Tool("save_entity", "Krijon ose përditëson përshkrimin dhe llojin e një entiteti në arkivin lokal.", new { name = new { type="string" }, kind = new { type="string", description="person, project, topic, tool, org ose document" }, summary = new { type="string" } }, new[]{"name","kind"}),
                    Tool("summarize_period", "Krijon përmbledhje ditore ose javore nga kapjet lokale.", new { level = new { type="string" }, period = new { type="string" } }, new[]{"level","period"}),
                    Tool("activity_report", "Raporton kohën e gjurmuar sipas aplikacionit.", new { from = new { type="string" }, to = new { type="string" } }, new[]{"from","to"})
                } },
                "tools/call" => Call(store, msg!),
                _ => null
            };
            output.WriteLine(result is null
                ? JsonSerializer.Serialize(new { jsonrpc="2.0", id, error=new { code=-32601, message="Method not found" } })
                : JsonSerializer.Serialize(new { jsonrpc="2.0", id, result }));
        }
    }

    static object Tool(string name, string description, object properties, string[] required) => new { name, description, inputSchema = new { type="object", properties, required } };

    static object Call(Store store, JsonNode msg)
    {
        var a = msg["params"]?["arguments"];
        var text = (string?)msg["params"]?["name"] switch
        {
            "search_memory" => store.Search((string?)a?["query"] ?? "", (string?)a?["since"] ?? ""),
            "open_snapshot" => store.Open((string?)a?["id"] ?? ""),
            "list_entities" => store.Entities((string?)a?["query"] ?? ""),
            "get_entity" => store.Entity((string?)a?["name"] ?? ""),
            "save_entity" => store.SaveEntity((string?)a?["name"] ?? "", (string?)a?["kind"] ?? "topic", (string?)a?["summary"] ?? ""),
            "summarize_period" => store.Summarize((string?)a?["level"] ?? "day", (string?)a?["period"] ?? DateTime.Today.ToString("yyyy-MM-dd")),
            "activity_report" => store.TimeReport((string?)a?["from"] ?? DateTime.Today.ToString("yyyy-MM-dd"), (string?)a?["to"] ?? DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")),
            _ => "Mjet i panjohur."
        };
        return new { content = new[] { new { type="text", text } } };
    }
}
