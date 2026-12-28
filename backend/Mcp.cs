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
            if (Handle(store, line) is { } reply) output.WriteLine(reply);
    }

    // Returns the reply line, or null for notifications and unreadable input.
    // A bad message must never end the server: the client would lose Tide for the whole session.
    internal static string? Handle(Store store, string line)
    {
        JsonNode? id = null;
        try
        {
            if (JsonNode.Parse(line) is not JsonObject msg) return null;
            id = msg["id"];
            if (id is null) return null;
            object? result = Text(msg["method"]) switch
            {
                "initialize" => new { protocolVersion = Text((msg["params"] as JsonObject)?["protocolVersion"]) ?? "2024-11-05", capabilities = new { tools = new { listChanged = false } }, serverInfo = new { name = "tide", version = LocalApi.Version } },
                "ping" => new { },
                "tools/list" => new { tools = new object[] {
                    Tool("search_memory", "Kërkon në kapjet e arkivit Tide, sipas fjalëve dhe kuptimit.", new { query = new { type="string", description="Fjalë ose një pyetje e shkurtër" }, since = new { type="string", description="Data fillestare yyyy-MM-dd" } }, new[]{"query"}),
                    Tool("open_snapshot", "Hap tekstin e plotë të një kapjeje me ID ose prefiks hash.", new { id = new { type="string" } }, new[]{"id"}),
                    Tool("list_entities", "Liston njerëzit, projektet dhe temat e nxjerra nga kapjet.", new { query = new { type="string" } }, Array.Empty<string>()),
                    Tool("get_entity", "Shfaq kapjet e lidhura me një entitet.", new { name = new { type="string" } }, new[]{"name"}),
                    Tool("save_entity", "Krijon ose përditëson përshkrimin dhe llojin e një entiteti në arkivin lokal.", new { name = new { type="string" }, kind = new { type="string", description="person, project, topic, tool, org ose document" }, summary = new { type="string" } }, new[]{"name","kind"}),
                    Tool("summarize_period", "Krijon përmbledhje ditore ose javore nga kapjet lokale.", new { level = new { type="string" }, period = new { type="string" } }, new[]{"level","period"}),
                    Tool("activity_report", "Raporton kohën e gjurmuar sipas aplikacionit.", new { from = new { type="string" }, to = new { type="string" } }, new[]{"from","to"})
                } },
                "tools/call" => Call(store, msg["params"] as JsonObject),
                _ => null
            };
            return result is null
                ? JsonSerializer.Serialize(new { jsonrpc="2.0", id, error=new { code=-32601, message="Method not found" } })
                : JsonSerializer.Serialize(new { jsonrpc="2.0", id, result });
        }
        catch (Exception e)
        {
            return id is null ? null : JsonSerializer.Serialize(new { jsonrpc="2.0", id, error=new { code=-32603, message=e.Message } });
        }
    }

    // Models often send a number where the schema asks for a string, for example a snapshot ID.
    static string? Text(JsonNode? node) => node is JsonValue ? node.ToString() : null;

    static object Tool(string name, string description, object properties, string[] required) => new { name, description, inputSchema = new { type="object", properties, required } };

    static object Call(Store store, JsonObject? call)
    {
        var args = call?["arguments"] as JsonObject;
        string Arg(string name, string fallback = "") => Text(args?[name]) ?? fallback;
        static string Day(int offset = 0) => DateTime.Today.AddDays(offset).ToString("yyyy-MM-dd");
        try
        {
            return Text(call?["name"]) switch
            {
                "search_memory" => Reply(Search(store, Arg("query"), Arg("since"))),
                "open_snapshot" => Reply(store.Open(Arg("id"))),
                "list_entities" => Reply(store.Entities(Arg("query"))),
                "get_entity" => Reply(store.Entity(Arg("name"))),
                "save_entity" => Reply(store.SaveEntity(Arg("name"), Arg("kind", "topic"), Arg("summary"))),
                "summarize_period" => Reply(store.Summarize(Arg("level", "day"), Arg("period", Day()))),
                "activity_report" => Reply(store.TimeReport(Arg("from", Day()), Arg("to", Day(1)))),
                _ => Reply("Mjet i panjohur.", isError: true)
            };
        }
        catch (Exception e) { return Reply($"Mjeti dështoi: {e.Message}", isError: true); }
    }

    static string Search(Store store, string query, string since)
    {
        store.CountSearch();
        return Daemon.Search(store, query, since);
    }

    static object Reply(string text, bool isError = false) => new { content = new[] { new { type="text", text } }, isError };
}
