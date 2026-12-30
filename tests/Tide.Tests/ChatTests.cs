using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Stands in for Claude on this computer. It answers with what each test prepares and keeps every request it receives.
sealed class PretendClaude : IDisposable
{
    public sealed class Request(string key, string text)
    {
        static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        public string Key => key;
        public string Text { get; } = JsonNode.Parse(text)!.ToJsonString(Readable);
        public string Said => Json["messages"]!.ToJsonString(Readable);
        public JsonObject Json { get; } = JsonNode.Parse(text)!.AsObject();
        public JsonArray Messages => Json["messages"]!.AsArray();
        public JsonNode Result => Messages[^1]!["content"]![0]!["content"]!;
    }
    public delegate Task Reply(Request request, HttpListenerResponse response);

    readonly HttpListener listener;
    public ConcurrentQueue<Request> Requests { get; } = new();
    public ConcurrentQueue<Reply> Replies { get; } = new();
    public Exception? Problem { get; private set; }

    public PretendClaude(params Reply[] replies)
    {
        foreach (var reply in replies) Replies.Enqueue(reply);
        for (var port = 3500; ; port++)
        {
            listener = new();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { listener.Start(); } catch (HttpListenerException) when (port < 3600) { continue; }
            Environment.SetEnvironmentVariable("TIDE_CLAUDE_URL", $"http://127.0.0.1:{port}");
            break;
        }
        _ = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); } catch (Exception) { return; }
                _ = Task.Run(async () =>
                {
                    using var body = new StreamReader(context.Request.InputStream);
                    var request = new Request((context.Request.Headers["Authorization"] ?? "").Replace("Bearer ", ""), await body.ReadToEndAsync());
                    Requests.Enqueue(request);
                    try
                    {
                        context.Response.SendChunked = true;
                        await (Replies.TryDequeue(out var reply) ? reply : Fails(500))(request, context.Response);
                        context.Response.Close();
                    }
                    catch (Exception e) { Problem = e; context.Response.Abort(); }
                });
            }
        });
    }

    public static Reply Fails(int status, string message = "no") => async (_, response) =>
    {
        response.StatusCode = status;
        response.Headers["x-should-retry"] = "false";
        response.ContentType = "application/json";
        await response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new { type = "error", error = new { type = "invalid_request_error", message } }));
    };

    public static object Text(string text) => new { type = "text", text };
    public static object Thinking(string signature) => new { type = "thinking", thinking = "", signature };
    public static object Use(string name, object input, string id = "toolu_1") => new { type = "tool_use", id, name, input };
    public static object Cited(string text, string source, string passage) => new { type = "cited", text, source, passage };

    public static Reply Says(params object[] blocks) => Says(_ => blocks);
    public static Reply Says(Func<Request, object[]> say, string? stop = null) => async (request, response) =>
    {
        var blocks = say(request).Select(x => JsonSerializer.SerializeToNode(x)!.AsObject()).ToList();
        await Write(response, new { type = "message_start", message = new { id = "msg_1", type = "message", role = "assistant", model = "claude-haiku-5-5", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 100, output_tokens = 1 } } });
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            string Get(string name) => (string)block[name]!;
            object[] deltas = Get("type") switch
            {
                "text" => [new { type = "text_delta", text = Get("text") }],
                "cited" => [new { type = "text_delta", text = Get("text") }, new { type = "citations_delta", citation = new { type = "search_result_location", source = Get("source"), title = "x", cited_text = Get("passage"), search_result_index = 0, start_block_index = 0, end_block_index = 1 } }],
                "thinking" => [new { type = "signature_delta", signature = Get("signature") }],
                _ => [new { type = "input_json_delta", partial_json = block["input"]!.ToJsonString() }]
            };
            object start = Get("type") switch
            {
                "text" => new { type = "text", text = "" },
                "cited" => new { type = "text", text = "", citations = Array.Empty<object>() },
                "thinking" => new { type = "thinking", thinking = "", signature = "" },
                _ => new { type = "tool_use", id = Get("id"), name = Get("name"), input = new { } }
            };
            await Write(response, new { type = "content_block_start", index = i, content_block = start });
            foreach (var delta in deltas) await Write(response, new { type = "content_block_delta", index = i, delta });
            await Write(response, new { type = "content_block_stop", index = i });
        }
        await Write(response, new { type = "message_delta", delta = new { stop_reason = stop ?? (blocks.Any(x => (string)x["type"]! == "tool_use") ? "tool_use" : "end_turn"), stop_sequence = (string?)null }, usage = new { output_tokens = 20 } });
        await Write(response, new { type = "message_stop" });
    };

    public static async Task Write(HttpListenerResponse response, object what)
    {
        var json = JsonSerializer.SerializeToNode(what)!;
        await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes($"event: {json["type"]}\ndata: {json.ToJsonString()}\n\n"));
        await response.OutputStream.FlushAsync();
    }

    public void Dispose()
    {
        listener.Close();
        Environment.SetEnvironmentVariable("TIDE_CLAUDE_URL", null);
    }
}

[Collection("settings")]
public sealed class ChatTests : IClassFixture<RunningApi>, IDisposable
{
    const string Key = "sk-ant-api03-prove-prove-prove-prove";
    readonly RunningApi api;
    readonly TestArchive archive = new(Store.DataDirectory, keep: true);

    public ChatTests(RunningApi api)
    {
        this.api = api;
        archive.Store.Wipe();
        ChatSettings.Load().With("whatsapp", false).Save();
        ChatSettings.Key = Key;
        (ChatSettings.Load() with { Allowed = true, DailyLimit = 50 }).Save();
    }

    public void Dispose()
    {
        archive.Store.Wipe();
        archive.Dispose();
        ChatSettings.Key = null;
        File.Delete(Path.Combine(Store.DataDirectory, "chat.json"));
    }

    static string Today => DateTime.Today.ToString("yyyy-MM-dd");

    async Task<List<JsonObject>> Ask(string question, long chat = 0)
    {
        var response = await api.Client.PostAsJsonAsync("/chat/ask", new { question, chat });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => JsonNode.Parse(x)!.AsObject()).ToList();
    }
    static string Kind(JsonObject what) => (string)what["type"]!;
    async Task<int> Chats() => (await api.Client.GetFromJsonAsync<JsonObject>("/chats"))!["chats"]!.AsArray().Count;

    long Add(string app, string title, string body, DateTime? at = null)
    {
        archive.AddCapture(at ?? DateTime.Today.AddHours(9), app, title, body);
        return archive.Store.MemoriesOn((at ?? DateTime.Today).Date).Where(x => x.App == app && x.Title == title).Max(x => x.Id);
    }

    [Fact]
    public async Task Nothing_is_sent_without_permission_and_a_key()
    {
        using var claude = new PretendClaude();
        (ChatSettings.Load() with { Allowed = false }).Save();
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync("/chat/ask", new { question = "Çfarë bëra dje?" })).StatusCode);
        (ChatSettings.Load() with { Allowed = true }).Save();
        ChatSettings.Key = null;
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync("/chat/ask", new { question = "Çfarë bëra dje?" })).StatusCode);
        Assert.Empty(claude.Requests);
    }

    [Fact]
    public void It_is_off_until_the_person_allows_it()
    {
        File.Delete(Path.Combine(Store.DataDirectory, "chat.json"));
        Assert.False(ChatSettings.Load().Allowed);
        File.WriteAllText(Path.Combine(Store.DataDirectory, "chat.json"), "{ i prishur");
        Assert.False(ChatSettings.Load().Allowed);
    }

    [Fact]
    public async Task Claude_searches_and_answers_with_the_place_it_read()
    {
        var id = Add("code", "Buxheti i verës", "Biletat për Himarë kushtuan 240 euro.");
        using var claude = new PretendClaude(
            PretendClaude.Says(PretendClaude.Thinking("firma-1"), PretendClaude.Use("search_memories", new { query = "bileta Himarë" })),
            PretendClaude.Says(PretendClaude.Text("Biletat kushtuan "), PretendClaude.Cited("240 euro", $"tide:{id}", "Biletat për Himarë kushtuan 240 euro."), PretendClaude.Text(".")));

        var events = await Ask("Sa kushtuan biletat?");

        Assert.Equal(["step", "text", "text", "cite", "text", "done"], events.Select(Kind));
        Assert.Equal(("search_memories", "bileta Himarë", 1), ((string)events[0]["tool"]!, (string)events[0]["query"]!, (int)events[0]["found"]!));
        var source = Assert.Single(events[^1]["answer"]!["sources"]!.AsArray())!;
        Assert.Equal((1, id, "code", "Buxheti i verës", "Biletat për Himarë kushtuan 240 euro."),
            ((int)source["number"]!, (long)source["id"]!, (string)source["app"]!, (string)source["title"]!, (string)source["passage"]!));
        Assert.Equal(["Biletat kushtuan ", "240 euro", "."], events[^1]["answer"]!["segments"]!.AsArray().Select(x => (string)x!["text"]!));

        var requests = claude.Requests.ToArray();
        Assert.All(requests, x => Assert.Equal(Key, x.Key));
        Assert.Equal("claude-haiku-5-5", (string)requests[0].Json["model"]!);
        Assert.Contains("Sa kushtuan biletat?", requests[0].Said);
        // Claude's own words come back to it exactly, with the thinking it signed.
        Assert.Equal("firma-1", (string)requests[1].Messages[1]!["content"]![0]!["signature"]!);
        var sent = Assert.Single(requests[1].Result.AsArray())!;
        Assert.Equal(("search_result", $"tide:{id}", true), ((string)sent["type"]!, (string)sent["source"]!, (bool)sent["citations"]!["enabled"]!));
        // What the person can read under the answer is what was sent.
        var shown = events[^1]["answer"]!["sent"]![0]!["pieces"]![0]!;
        Assert.Equal(sent["content"]!.AsArray().Select(x => (string)x!["text"]!), shown["texts"]!.AsArray().Select(x => (string)x!));

        var opened = await api.Client.GetFromJsonAsync<JsonObject>($"/chats/open?id={events[^1]["chat"]}");
        Assert.Equal(events[^1]["answer"]!.ToJsonString(), Assert.Single(opened!["exchanges"]!.AsArray())!["answer"]!.ToJsonString());
    }

    [Fact]
    public async Task Programs_that_were_kept_out_are_never_sent()
    {
        var secret = Add("WhatsApp.Root", "Zyxmira", "Zyxfjalë private për festën");
        Add("code", "Plani i festës", "Zyxfjalë e hapur për festën");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(Store.DataDirectory, "tide.db")};Pooling=False"))
        {
            db.Open();
            using var add = db.CreateCommand();
            add.CommandText = $"INSERT INTO activity(app,started_at,ended_at,seconds) VALUES('WhatsApp.Root','{Today} 09:00:00','{Today} 10:00:00',3600),('code','{Today} 10:00:00','{Today} 12:00:00',7200)";
            add.ExecuteNonQuery();
        }
        using var claude = new PretendClaude(
            PretendClaude.Says(PretendClaude.Use("search_memories", new { query = "zyxfjalë festa" }, "a"), PretendClaude.Use("read_memory", new { id = $"tide:{secret}" }, "b"),
                PretendClaude.Use("list_day", new { date = Today }, "c"), PretendClaude.Use("time_spent", new { from = Today, to = Today }, "d")),
            PretendClaude.Says(PretendClaude.Text("U krye.")));

        var events = await Ask("Çfarë dihet për festën?");

        var all = string.Join('\n', claude.Requests.Select(x => x.Text));
        Assert.Contains("Zyxfjalë e hapur", all);
        Assert.Contains("Programe të tjera: 1 orë 0 min", all);
        Assert.DoesNotContain("WhatsApp", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Zyxmira", all);
        Assert.DoesNotContain("private", all);
        Assert.Equal([1, 0, 2, 1], events.Where(x => Kind(x) == "step").Select(x => (int)x["found"]!));
    }

    [Fact]
    public async Task Secrets_kept_by_an_older_version_are_hidden_on_the_way_out()
    {
        Add("code", "Pagesa", "Zyxpagesa me kartën 4111 1111 1111 1111 u bë");
        using var claude = new PretendClaude(PretendClaude.Says(PretendClaude.Use("search_memories", new { query = "zyxpagesa" })), PretendClaude.Says(PretendClaude.Text("Po.")));
        await Ask("A u bë pagesa? password: hunter2secret");
        Assert.All(claude.Requests, x => { Assert.DoesNotContain("4111", x.Text); Assert.DoesNotContain("hunter2", x.Text); });
        Assert.Contains(Redactor.Card, claude.Requests.Last().Said);
    }

    [Fact]
    public async Task Pages_of_an_excluded_site_stay_here_also_when_they_were_captured_before()
    {
        var sites = CapturePolicy.Sites;
        archive.Store.Add("chrome", "Zyxbuxheti i shtëpisë - Google Chrome", "zyxbuxheti i hapur", "https://example.com/buxheti");
        archive.Store.Add("chrome", "Zyxbuxheti te spitali - Google Chrome", "zyxbuxheti i mbyllur", "https://www.spitali.al/fatura");
        var closed = archive.Store.MemoriesOn(DateTime.Today).Single(x => x.Title.Contains("spitali")).Id;
        using var claude = new PretendClaude(
            PretendClaude.Says(PretendClaude.Use("search_memories", new { query = "zyxbuxheti" }, "a"), PretendClaude.Use("list_day", new { date = Today }, "b"), PretendClaude.Use("read_memory", new { id = $"tide:{closed}" }, "c")),
            PretendClaude.Says(PretendClaude.Text("U krye.")));
        try
        {
            CapturePolicy.SaveSites([.. sites, "spitali.al"]);
            await Ask("Sa është buxheti?");
        }
        finally { CapturePolicy.SaveSites(sites); }
        Assert.Contains("zyxbuxheti i hapur", claude.Requests.Last().Said);
        Assert.DoesNotContain("spitali", claude.Requests.Last().Said);
        Assert.DoesNotContain("zyxbuxheti i mbyllur", claude.Requests.Last().Said);
    }

    [Fact]
    public async Task Questions_stop_at_the_daily_limit()
    {
        using var claude = new PretendClaude(PretendClaude.Says(PretendClaude.Text("Përshëndetje.")));
        (ChatSettings.Load() with { DailyLimit = 20 }).Save();
        archive.Execute($"INSERT INTO chat_questions VALUES('{Today}',19)");
        Assert.Equal("done", Kind((await Ask("E njëzeta"))[^1]));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await api.Client.PostAsJsonAsync("/chat/ask", new { question = "Një më shumë" })).StatusCode);
        Assert.Single(claude.Requests);
    }

    [Fact]
    public async Task A_follow_up_takes_the_earlier_answers_but_not_what_was_read_for_them()
    {
        var id = Add("slack", "Ekipi", "Zyxtakimi është të enjten në orën 10");
        using var claude = new PretendClaude(
            PretendClaude.Says(PretendClaude.Use("search_memories", new { query = "zyxtakimi" })), PretendClaude.Says(PretendClaude.Cited("Të enjten.", $"tide:{id}", "Zyxtakimi është të enjten në orën 10")),
            PretendClaude.Says(PretendClaude.Text("Në orën 10.")), PretendClaude.Says(PretendClaude.Text("Nuk e di.")));
        var chat = (long)(await Ask("Kur është takimi?"))[^1]["chat"]!;
        Assert.Equal(chat, (long)(await Ask("Në çfarë ore?", chat))[^1]["chat"]!);
        var second = claude.Requests.ToArray()[2];
        Assert.Equal(["user", "assistant", "user"], second.Messages.Select(x => (string)x!["role"]!));
        Assert.Contains($"tide:{id}", second.Said);
        Assert.DoesNotContain("orën 10", second.Said);

        // An answer that came from a program the person has kept out since then is not sent again.
        await api.Client.PostAsJsonAsync("/chat/settings", new { app = "slack", send = false });
        await Ask("Po tani?", chat);
        await api.Client.PostAsJsonAsync("/chat/settings", new { app = "slack", send = true });
        var third = claude.Requests.ToArray()[3];
        Assert.DoesNotContain("enjten", third.Said);
        Assert.DoesNotContain($"tide:{id}", third.Said);
    }

    [Fact]
    public async Task Every_question_ends_with_an_answer()
    {
        Add("code", "Shënim", "zyxrreth");
        using var claude = new PretendClaude();
        for (var i = 1; i < 8; i++) claude.Replies.Enqueue(PretendClaude.Says(PretendClaude.Text("Po shoh…"), PretendClaude.Use("search_memories", new { query = "zyxrreth" })));
        claude.Replies.Enqueue(PretendClaude.Says(PretendClaude.Text("Kjo është gjithçka.")));
        var events = await Ask("Rreth e rrotull");
        // Words written before a search are not the answer.
        Assert.Equal(7, events.Count(x => Kind(x) == "clear"));
        Assert.Equal("Kjo është gjithçka.", (string)Assert.Single(events[^1]["answer"]!["segments"]!.AsArray())!["text"]!);
        Assert.Equal(["auto", "none"], new[] { claude.Requests.ToArray()[6], claude.Requests.ToArray()[7] }.Select(x => (string)x.Json["tool_choice"]!["type"]!));
    }

    [Theory]
    [InlineData(401, "no", "çelës")]
    [InlineData(400, "Your credit balance is too low to access the Anthropic API.", "Kredia")]
    [InlineData(402, "no", "Kredia")]
    [InlineData(429, "no", "kufiri")]
    [InlineData(529, "no", "nuk po përgjigjet")]
    public async Task Problems_are_told_in_plain_words_and_nothing_is_kept(int status, string body, string told)
    {
        using var claude = new PretendClaude(PretendClaude.Fails(status, body));
        var last = (await Ask("Pyetje"))[^1];
        Assert.Equal("error", Kind(last));
        Assert.Contains(told, (string)last["message"]!);
        Assert.Equal(0, await Chats());
    }

    [Fact]
    public async Task A_refusal_and_an_empty_answer_are_told_and_a_cut_one_is_marked()
    {
        using var claude = new PretendClaude(PretendClaude.Says(_ => [], "refusal"), PretendClaude.Says(_ => []), PretendClaude.Says(_ => [PretendClaude.Text("Gjysmë")], "max_tokens"));
        Assert.Equal("error", Kind((await Ask("Një"))[^1]));
        Assert.Equal("error", Kind((await Ask("Dy"))[^1]));
        Assert.True((bool)(await Ask("Tre"))[^1]["answer"]!["unfinished"]!);
    }

    [Fact]
    public async Task A_source_that_was_not_sent_is_not_shown()
    {
        using var claude = new PretendClaude(PretendClaude.Says(PretendClaude.Cited("Shpikje", "tide:999999", "Shpikje")));
        var answer = (await Ask("Pyetje"))[^1]["answer"]!;
        Assert.Empty(answer["sources"]!.AsArray());
        Assert.Empty(answer["segments"]![0]!["sources"]!.AsArray());
    }

    [Fact]
    public async Task A_memory_deleted_while_Claude_answers_leaves_no_conversation()
    {
        var id = Add("code", "Për fshirje", "zyxmidis teksti");
        using var claude = new PretendClaude(
            PretendClaude.Says(PretendClaude.Use("search_memories", new { query = "zyxmidis" })),
            async (request, response) => { archive.Store.DeleteMemory(id); await PretendClaude.Says(PretendClaude.Cited("Teksti", $"tide:{id}", "zyxmidis teksti"))(request, response); });
        Assert.Equal(0, (long)(await Ask("Çfarë shkruan?"))[^1]["chat"]!);
        Assert.Equal(0, await Chats());
        Assert.DoesNotContain("zyxmidis", archive.Bytes());
    }

    [Fact]
    public async Task Stopping_the_question_stops_Claude()
    {
        var (pings, left) = (0, new TaskCompletionSource<Exception>());
        using var claude = new PretendClaude(async (_, response) =>
        {
            try
            {
                await PretendClaude.Write(response, new { type = "message_start", message = new { id = "msg_1", type = "message", role = "assistant", model = "x", content = Array.Empty<object>(), stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 1, output_tokens = 1 } } });
                while (true) { await Task.Delay(100); await PretendClaude.Write(response, new { type = "ping" }); pings++; }
            }
            catch (Exception e) { left.TrySetResult(e); }
        });
        using var stop = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/chat/ask") { Content = JsonContent.Create(new { question = "Pyetje e gjatë" }) };
        using (var response = await api.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token)) { await Task.Delay(300); stop.Cancel(); }
        Assert.IsType<HttpListenerException>(await left.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.True(pings > 1);
        Assert.Equal(0, await Chats());
    }

    [Fact]
    public async Task Conversations_are_listed_and_deleted_only_on_request()
    {
        using var claude = new PretendClaude(PretendClaude.Says(PretendClaude.Text("Një.")), PretendClaude.Says(PretendClaude.Text("Dy.")));
        var first = (long)(await Ask("E para"))[^1]["chat"]!;
        await Ask("E dyta");
        Assert.Equal(2, await Chats());
        Assert.Equal(HttpStatusCode.InternalServerError, (await api.Client.PostAsJsonAsync("/chats/delete", new { })).StatusCode);
        Assert.Equal(2, await Chats());
        await api.Client.PostAsJsonAsync("/chats/delete", new { id = first });
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.GetAsync($"/chats/open?id={first}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Client.PostAsJsonAsync("/chat/ask", new { question = "Vazhdo", chat = first })).StatusCode);
        await api.Client.PostAsJsonAsync("/chats/delete", new { all = true });
        Assert.Equal(0, await Chats());
        Assert.DoesNotContain("E dyta", archive.Bytes());
    }

    [Fact]
    public async Task The_key_never_comes_back_whole_and_a_strange_one_is_refused()
    {
        var state = await (await api.Client.PostAsJsonAsync("/chat/key", new { key = $"  {Key}  " })).Content.ReadAsStringAsync();
        Assert.DoesNotContain(Key, state);
        Assert.Equal(Key[^4..], (string)JsonNode.Parse(state)!["key"]!);
        Assert.Equal(Key, ChatSettings.Key);
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Key))[..20], File.ReadAllText(Path.Combine(Store.DataDirectory, "claude-key")));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.Client.PostAsJsonAsync("/chat/key", new { key = "fjalëkalimi im" })).StatusCode);
        Assert.Equal(Key, ChatSettings.Key);
        await api.Client.PostAsJsonAsync("/chat/key", new { key = "" });
        Assert.Null(ChatSettings.Key);
    }

    [Theory]
    [InlineData("/chat")]
    [InlineData("/chats")]
    [InlineData("/chats/open?id=1")]
    public async Task Conversations_need_the_token(string path)
    {
        using var anonymous = new HttpClient { BaseAddress = api.Client.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
    }

    [Fact]
    public void Text_from_the_archive_goes_to_no_other_address()
    {
        Environment.SetEnvironmentVariable("TIDE_CLAUDE_URL", "http://evil.example");
        try { Assert.Equal("https://api.anthropic.com", Assistant.Address); }
        finally { Environment.SetEnvironmentVariable("TIDE_CLAUDE_URL", null); }
    }
}

public class ChatArchiveTests
{
    static readonly Answer Nothing = new([new("Përgjigje zyxbisedë", [])], [], [], 0, false);
    static readonly ChatSettings All = new(true, [], 50);
    static Dictionary<string, JsonElement> Input(object input) => JsonSerializer.SerializeToElement(input).Deserialize<Dictionary<string, JsonElement>>()!;
    static long IdOf(TestArchive archive, DateTime day) => archive.Store.MemoriesOn(day).Single().Id;

    [Fact]
    public void A_conversation_goes_with_any_memory_it_used()
    {
        using var archive = new TestArchive();
        archive.AddCapture(DateTime.Today.AddHours(9), "code", "Shënim", "teksti");
        var id = IdOf(archive, DateTime.Today);
        var with = archive.Store.SaveExchange(0, "zyxpyetje", Nothing, [id], []);
        var without = archive.Store.SaveExchange(0, "tjetër", Nothing, [], []);
        archive.Store.DeleteMemory(id);
        Assert.Empty(archive.Store.Chat(with));
        Assert.Single(archive.Store.Chat(without));
        Assert.Equal(1, archive.Count("chat_exchanges"));
        Assert.Equal(0, archive.Count("chat_memories"));
        Assert.DoesNotContain("zyxpyetje", archive.Bytes());
    }

    [Fact]
    public void A_deleted_period_takes_the_conversations_about_its_time()
    {
        using var archive = new TestArchive();
        archive.Store.SaveExchange(0, "Java", Nothing, [], [("2026-12-01", "2026-12-07")]);
        var other = archive.Store.SaveExchange(0, "Tjetër", Nothing, [], [("2026-12-08", "2026-12-08")]);
        archive.Store.DeletePeriod(new(2026, 12, 7), new(2026, 12, 7));
        Assert.Equal(other, Assert.Single(archive.Store.Chats()).Id);
    }

    [Fact]
    public void Old_conversations_leave_with_the_retention()
    {
        using var archive = new TestArchive();
        var old = archive.Store.SaveExchange(0, "E vjetër", Nothing, [], []);
        archive.Execute($"UPDATE chats SET updated_at='{DateTime.Today.AddDays(-40):yyyy-MM-dd} 10:00:00' WHERE id={old}");
        var recent = archive.Store.SaveExchange(0, "E re", Nothing, [], []);
        archive.Store.ApplyRetention(30);
        Assert.Equal(recent, Assert.Single(archive.Store.Chats()).Id);
        archive.Store.Wipe();
        Assert.Empty(archive.Store.Chats());
        Assert.DoesNotContain("zyxbisedë", archive.Bytes());
    }

    [Fact]
    public void A_long_text_is_searched_by_its_best_parts_and_read_in_order()
    {
        using var archive = new TestArchive();
        var lines = Enumerable.Range(0, 400).Select(i => $"Rreshti {i} flet për punë të zakonshme dhe asgjë tjetër.").ToList();
        lines[250] = "Kodi i derës së zyxgarazhit është poshtë shkallëve.";
        archive.AddCapture(DateTime.Today.AddHours(9), "code", "Shënime", string.Join('\n', lines));
        var tools = new ArchiveTools(archive.Store, All);

        var piece = Assert.Single(tools.Use("search_memories", Input(new { query = "zyxgarazhi" })).Found.Pieces);
        Assert.Contains(piece.Texts, x => x.Contains("zyxgarazhit"));
        Assert.True(piece.Texts.Sum(x => x.Length) <= 1500);

        var read = new List<string>();
        for (var part = 1; part <= 4; part++) read.AddRange(Assert.Single(tools.Use("read_memory", Input(new { id = piece.Source, part })).Found.Pieces).Texts);
        Assert.Equal(lines.Take(330), string.Join('\n', read).Split('\n').Take(330));
    }

    [Fact]
    public void Search_keeps_to_the_days_and_understands_wrong_input()
    {
        using var archive = new TestArchive();
        archive.AddCapture(new(2026, 12, 1, 9, 0, 0), "code", "E para", "zyxditë");
        archive.AddCapture(new(2026, 12, 5, 9, 0, 0), "code", "E dyta", "zyxditë");
        var tools = new ArchiveTools(archive.Store, All);
        Assert.Equal("E para", Assert.Single(tools.Use("search_memories", Input(new { query = "zyxditë", from = "2026-12-01", to = "2026-12-04" })).Found.Pieces).Title);
        foreach (var (tool, input) in new (string, object)[] { ("search_memories", new { query = "zyxditë", from = "dje" }), ("search_memories", new { }), ("search_memories", new { query = new[] { 1 } }), ("list_day", new { }),
            ("list_day", new { date = "2026-11-01" }), ("time_spent", new { from = "2026-12-05", to = "2026-12-01" }), ("time_spent", new { from = "2026-12-05" }), ("read_memory", new { id = "tide:x" }), ("read_memory", new { }), ("other", new { }) })
        {
            var (found, note) = tools.Use(tool, Input(input));
            Assert.Empty(found.Pieces);
            Assert.NotEqual("", note);
        }
    }

    [Fact]
    public void One_question_cannot_take_the_whole_archive()
    {
        using var archive = new TestArchive();
        archive.AddCapture(DateTime.Today.AddHours(9), "code", "Libër", string.Join('\n', Enumerable.Range(0, 3000).Select(i => $"Fjalia numër {i} e një libri shumë të gjatë.")));
        var tools = new ArchiveTools(archive.Store, All);
        var id = IdOf(archive, DateTime.Today);
        for (var part = 1; part <= 20; part++) tools.Use("read_memory", Input(new { id, part }));
        Assert.InRange(tools.Sent.SelectMany(x => x.Pieces).SelectMany(x => x.Texts).Sum(x => x.Length), 50_000, 67_000);
        Assert.NotEqual("", tools.Use("read_memory", Input(new { id })).Note);
    }

    [Theory]
    [InlineData("whatsapp", "WhatsApp.Root", false)]
    [InlineData("whatsapp", "net.whatsapp.WhatsApp", false)]
    [InlineData("signal", "Signal", false)]
    [InlineData("signal", "signalrgb", true)]
    public void A_program_is_known_by_its_name(string never, string app, bool send) => Assert.Equal(send, new ChatSettings(true, [never], 50).MaySend(app));
}
