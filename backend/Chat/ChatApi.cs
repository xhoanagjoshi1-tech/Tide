using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

// The part of the local API that the conversations use.
static class ChatApi
{
    static readonly TimeSpan Longest = TimeSpan.FromMinutes(3);

    // Nothing for a path that is not about conversations. The answer to a question has already been written when Reply is null.
    public static async Task<(int Status, object? Reply)?> Handle(HttpListenerContext context, Store store, string path, CancellationToken shutdown)
    {
        var req = context.Request;
        async Task<JsonElement> Body()
        {
            using var body = await JsonDocument.ParseAsync(req.InputStream, cancellationToken: shutdown);
            return body.RootElement.Clone();
        }
        switch (req.HttpMethod, path)
        {
            case ("GET", "/chat"): return (200, State(store));
            case ("GET", "/chats"): return (200, new { chats = store.Chats() });
            case ("GET", "/chats/open"):
                return long.TryParse(req.QueryString["id"], out var open) && store.Chat(open) is { Count: > 0 } exchanges
                    ? (200, new { exchanges }) : (404, new { error = "Kjo bisedë nuk gjendet më." });
            case ("POST", "/chats/delete"):
                // Everything is deleted only when that is said in so many words.
                var which = await Body();
                return which.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.True ? (200, new { deleted = store.DeleteChats(null) })
                    : (200, new { deleted = store.DeleteChats(which.GetProperty("id").GetInt64()) });
            case ("POST", "/chat/settings"): return Change(await Body(), store);
            case ("POST", "/chat/key"):
                var key = (await Body()).GetProperty("key").GetString()?.Trim() ?? "";
                if (key != "" && !Regex.IsMatch(key, @"^sk-ant-[A-Za-z0-9_-]{20,400}\z")) return (400, new { error = "Ky nuk duket si çelës i Claude Console. Fillon me sk-ant-." });
                ChatSettings.Key = key == "" ? null : key;
                return (200, State(store));
            case ("POST", "/chat/ask"): return await Ask(context, await Body(), store, shutdown);
            default: return null;
        }
    }

    static object State(Store store)
    {
        var settings = ChatSettings.Load();
        return new
        {
            allowed = settings.Allowed, key = ChatSettings.Key is { } key ? key[^4..] : null, limit = settings.DailyLimit, limits = ChatSettings.Limits, asked = store.QuestionsToday,
            apps = store.TrackedApps().Select(name => new { name, send = settings.MaySend(name) }), chats = store.Chats().Count
        };
    }

    static (int, object?) Change(JsonElement change, Store store)
    {
        var settings = ChatSettings.Load();
        if (change.TryGetProperty("allowed", out var allowed)) settings = settings with { Allowed = allowed.GetBoolean() };
        if (change.TryGetProperty("limit", out var limit))
        {
            if (!ChatSettings.Limits.Contains(limit.GetInt32())) return (400, new { error = "Kufi i pavlefshëm." });
            settings = settings with { DailyLimit = limit.GetInt32() };
        }
        if (change.TryGetProperty("app", out var app)) settings = settings.With(app.GetString() ?? "", change.GetProperty("send").GetBoolean());
        settings.Save();
        return (200, State(store));
    }

    static async Task<(int, object?)?> Ask(HttpListenerContext context, JsonElement body, Store store, CancellationToken shutdown)
    {
        // A secret typed into the question stays here too.
        var question = Redactor.Clean(body.GetProperty("question").GetString()?.Trim() ?? "");
        var chat = body.TryGetProperty("chat", out var id) ? id.GetInt64() : 0;
        var settings = ChatSettings.Load();
        if (!settings.Allowed || ChatSettings.Key is not { } key) return (403, new { error = "Biseda me arkivin është e fikur." });
        if (question.Length is 0 or > 2000) return (400, new { error = "Shkruaj një pyetje deri në 2000 shkronja." });
        var before = chat == 0 ? [] : store.Chat(chat);
        if (chat != 0 && before.Count == 0) return (404, new { error = "Kjo bisedë nuk gjendet më." });
        if (!store.CountQuestion(settings.DailyLimit)) return (429, new { error = $"Ke bërë {settings.DailyLimit} pyetje sot, sa kufiri që ke vendosur te cilësimet." });
        store.CountSearch(); // For the person this is one search, however often Claude looks.

        var response = context.Response;
        response.ContentType = "application/x-ndjson; charset=utf-8";
        response.SendChunked = true;
        // Gone when the person closed the page or pressed stop, so that Claude is not asked for more.
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
        stop.CancelAfter(Longest);
        using var writing = new SemaphoreSlim(1);
        async Task Send(byte[] line)
        {
            await writing.WaitAsync(gone.Token);
            try { await response.OutputStream.WriteAsync(line, gone.Token); await response.OutputStream.FlushAsync(gone.Token); }
            catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException) { gone.Cancel(); throw new OperationCanceledException(gone.Token); }
            finally { writing.Release(); }
        }
        Task Tell(object what) => Send([.. JsonSerializer.SerializeToUtf8Bytes(what, LocalApi.Json), (byte)'\n']);
        // While Claude is thinking nothing is written, and only writing shows whether anyone still listens.
        var listening = Task.Run(async () => { while (true) { await Task.Delay(1500, stop.Token); await Send([(byte)'\n']); } });
        try
        {
            object last;
            try
            {
                var assistant = new Assistant(store, settings, key, Tell);
                var answer = await assistant.Ask(question, before, stop.Token);
                last = new { type = "done", chat = store.SaveExchange(chat, question, answer, assistant.Memories, assistant.Days), question, answer };
            }
            catch (ChatException e) { last = new { type = "error", message = e.Message }; }
            catch (OperationCanceledException) when (!gone.IsCancellationRequested) { last = new { type = "error", message = "Claude po vonohej shumë dhe pyetja u ndërpre. Provo sërish." }; }
            await Tell(last);
        }
        catch (OperationCanceledException) { }
        finally
        {
            stop.Cancel();
            try { await listening; } catch (OperationCanceledException) { }
            try { response.Close(); } catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException or InvalidOperationException) { }
        }
        return (200, null);
    }
}
