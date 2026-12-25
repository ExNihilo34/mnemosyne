using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Mnemosyne.Core;
using Mnemosyne.Core.Services;

namespace Mnemosyne.Tests;

/// <summary>Answers web requests from a script, so no test ever talks to a real AI service.</summary>
sealed class FakeWeb(params Func<JsonObject, HttpResponseMessage>[] answers) : HttpMessageHandler
{
    public List<JsonObject> Requests { get; } = [];
    public List<HttpRequestHeaders> Headers { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        Requests.Add(request.Content is null ? [] : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel))!.AsObject());
        Headers.Add(request.Headers);
        return answers[Math.Min(Requests.Count, answers.Length) - 1](Requests[^1]);
    }

    public static HttpResponseMessage Json(string json, int status = 200) => new((HttpStatusCode)status) { Content = new StringContent(json) };

    public static Func<JsonObject, HttpResponseMessage> Says(string text, string stop = "end_turn") => _ => Json($$"""{"content":[{"type":"text","text":"{{text}}"}],"stop_reason":"{{stop}}"}""");

    public static Func<JsonObject, HttpResponseMessage> Uses(string stop, params (string Tool, string Input)[] tools) =>
        _ => Json($$"""{"content":[{{string.Join(",", tools.Select((t, i) => $$"""{"type":"tool_use","id":"tool_{{i}}","name":"{{t.Tool}}","input":{{t.Input}}}"""))}}],"stop_reason":"{{stop}}"}""");
}

public class AssistantTests
{
    static async Task<(Editor Editor, FakeWeb Web, List<AssistantEvent> Events, Assistant Ai)> Ask(string request, AppSettings? settings, params Func<JsonObject, HttpResponseMessage>[] answers)
    {
        var web = new FakeWeb(answers);
        var http = new HttpClient(web);
        var ed = Support.NewPicture();
        var ai = new Assistant(ed, new ClaudeClient(http, () => "test-key") { RetryDelay = TimeSpan.Zero }, new LocalClient(http));
        var events = new List<AssistantEvent>();
        await ai.Ask(request, settings ?? new AppSettings(), events.Add);
        return (ed, web, events, ai);
    }

    [Fact]
    public async Task Claude_draws_on_its_own_layer_and_it_is_one_undo_step()
    {
        var (ed, web, events, ai) = await Ask("draw a red box", null,
            FakeWeb.Uses("tool_use", ("draw_rectangle", """{"x":10,"y":10,"width":20,"height":20,"fill":"red"}"""), ("draw_line", """{"points":[[0,0],[50,50]]}""")), FakeWeb.Says("Done!"));
        Assert.Equal(2, ed.Doc!.Layers.Count);
        Assert.Equal(0xFFFFFFFF, ed.Doc.Layers[0].Pixels.Row(15)[15]);
        Assert.Equal(["AI: draw a red box"], ed.History.Done);
        Assert.Equal([AssistantEventKind.Tool, AssistantEventKind.Tool, AssistantEventKind.Text], events.Select(e => e.Kind));
        var first = web.Requests[0];
        Assert.Equal("image", first["messages"]![0]!["content"]![0]!["type"]!.GetValue<string>());
        Assert.Equal("test-key", web.Headers[0].GetValues("x-api-key").Single());
        var results = web.Requests[1]["messages"]![2]!["content"]!.AsArray();
        Assert.Equal(["tool_0", "tool_1"], results.Select(r => r!["tool_use_id"]!.GetValue<string>()));
        ed.Undo();
        Assert.Single(ed.Doc.Layers);
        Assert.False(ai.Running);
    }

    [Fact]
    public async Task The_picture_is_only_sent_when_allowed()
    {
        var (_, web, _, _) = await Ask("hello", new AppSettings { SendCanvasImage = false }, FakeWeb.Says("Hi"));
        Assert.DoesNotContain("base64", web.Requests[0].ToJsonString());
    }

    [Fact]
    public async Task A_wrong_command_is_reported_back_and_the_AI_can_try_again()
    {
        var (ed, web, events, _) = await Ask("blur it", null, FakeWeb.Uses("tool_use", ("filter_gaussian_blur", """{"radius":-4}"""), ("no_such_tool", "{}")), FakeWeb.Says("Sorry"));
        var results = web.Requests[1]["messages"]![2]!["content"]!.AsArray();
        Assert.All(results, r => Assert.True(r!["is_error"]!.GetValue<bool>()));
        Assert.Equal(2, events.Count(e => e.Problem is not null));
        Assert.Empty(ed.History.Done);
    }

    [Theory]
    [InlineData(401, "rejected the API key")]
    [InlineData(403, "not allowed")]
    [InlineData(404, "not found")]
    [InlineData(413, "Start a new chat")]
    [InlineData(400, "too short")]
    public async Task Errors_from_Claude_are_explained(int status, string part)
    {
        var (ed, web, events, _) = await Ask("hi", null, _ => FakeWeb.Json("""{"error":{"message":"too short"}}""", status));
        Assert.Contains(part, events.Single().Text);
        Assert.Single(web.Requests);
        Assert.Empty(ed.History.Done);
    }

    [Theory]
    [InlineData(429, "rate limiting")]
    [InlineData(529, "very busy")]
    [InlineData(500, "error 500")]
    public async Task Busy_errors_are_tried_three_times(int status, string part)
    {
        var (_, web, events, _) = await Ask("hi", null, _ => FakeWeb.Json("{}", status));
        Assert.Equal(3, web.Requests.Count);
        Assert.Contains(part, events.Single().Text);
    }

    [Fact]
    public async Task No_internet_says_so()
    {
        var (_, _, events, _) = await Ask("hi", null, _ => throw new HttpRequestException("no route"));
        Assert.Contains("internet connection", events.Single().Text);
    }

    [Fact]
    public async Task A_reply_that_is_not_readable_says_so()
    {
        var (_, _, events, _) = await Ask("hi", null, _ => FakeWeb.Json("<html>"));
        Assert.Contains("couldn't read", events.Single().Text);
    }

    [Fact]
    public async Task A_declined_request_is_explained_and_forgotten()
    {
        var (_, web, events, ai) = await Ask("hi", null, FakeWeb.Says("", "refusal"), FakeWeb.Says("Hello"));
        Assert.Contains("declined", events.Single().Text);
        await ai.Ask("again", new AppSettings(), events.Add);
        Assert.Single(web.Requests[1]["messages"]!.AsArray());
    }

    [Fact]
    public async Task A_command_cut_off_in_the_middle_is_not_run()
    {
        var (ed, _, _, _) = await Ask("draw", null, FakeWeb.Uses("max_tokens", ("fill_layer", """{"color":"red"}""")), FakeWeb.Says("ok"));
        Assert.Empty(ed.History.Done);
    }

    [Fact]
    public async Task Stop_ends_the_work_and_what_was_drawn_can_be_undone()
    {
        Assistant? ai = null;
        var web = new FakeWeb(FakeWeb.Uses("tool_use", ("fill_layer", """{"color":"red"}""")), _ =>
        {
            ai!.Stop();
            throw new TaskCanceledException();
        });
        var http = new HttpClient(web);
        var ed = Support.NewPicture();
        ai = new Assistant(ed, new ClaudeClient(http, () => "k"), new LocalClient(http));
        var events = new List<AssistantEvent>();
        await ai.Ask("fill", new AppSettings(), events.Add);
        Assert.Equal("Stopped.", events[^1].Text);
        Assert.Single(ed.History.Done);
        ed.Undo();
        Assert.Single(ed.Doc!.Layers);
        // The next question is joined to the stopped one, because two messages in a row from the same side are not allowed.
        Assert.False(ai.Running);
    }

    [Fact]
    public async Task Without_a_key_it_says_where_to_add_one()
    {
        var ed = Support.NewPicture();
        var http = new HttpClient(new FakeWeb());
        var events = new List<AssistantEvent>();
        await new Assistant(ed, new ClaudeClient(http, () => null), new LocalClient(http)).Ask("hi", new AppSettings(), events.Add);
        Assert.Contains("AI Settings", events.Single().Text);
    }

    static readonly AppSettings localSettings = new() { AiProvider = "local", LocalModel = "test-model" };

    [Fact]
    public async Task A_local_model_can_draw()
    {
        var (ed, web, events, _) = await Ask("fill it", localSettings,
            _ => FakeWeb.Json("""{"choices":[{"message":{"content":"","tool_calls":[{"id":"1","function":{"name":"fill_layer","arguments":"{\"color\":\"#00ff00\"}"}},{"id":"2","function":{"name":"fill_layer","arguments":"{oops"}}]}}]}"""),
            _ => FakeWeb.Json("""{"choices":[{"message":{"content":"All green"}}]}"""));
        Assert.Equal(0xFF00FF00, ed.Doc!.ActiveLayer.Pixels.Row(5)[5]);
        Assert.Equal("All green", events[^1].Text);
        Assert.Contains("not valid JSON", web.Requests[1]["messages"]!.AsArray()[^1]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_local_server_that_is_off_says_so()
    {
        var (_, _, events, _) = await Ask("hi", localSettings, _ => throw new HttpRequestException("refused"));
        Assert.Contains("Is Ollama or LM Studio running?", events.Single().Text);
    }

    [Fact]
    public async Task Generated_pictures_become_a_layer()
    {
        string png = Convert.ToBase64String(ImageFiles.EncodePng(Support.NewPicture(64, 64, "black").Doc!.Composite()));
        var web = new FakeWeb(_ => FakeWeb.Json($$"""{"images":["{{png}}"]}"""), _ => FakeWeb.Json("""{"images":[]}"""), _ => throw new HttpRequestException("off"));
        var ed = Support.NewPicture(100, 80);
        ed.PictureMaker = new StableDiffusion(new HttpClient(web), () => "http://127.0.0.1:7860/");
        await ed.ExecuteAsync("generate_image", Support.J("""{"prompt":"night"}"""));
        Assert.Equal(2, ed.Doc!.Layers.Count);
        Assert.Contains("no picture", (await Assert.ThrowsAsync<AiException>(() => ed.ExecuteAsync("generate_image", Support.J("""{"prompt":"night"}""")))).Message);
        Assert.Contains("--api", (await Assert.ThrowsAsync<AiException>(() => ed.ExecuteAsync("generate_image", Support.J("""{"prompt":"night"}""")))).Message);
        Assert.Equal(2, ed.Doc.Layers.Count);
        Assert.False(ed.Busy);
    }
}

public sealed class SettingsTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-test-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    /// <summary>Makes a profile like version 1.x left behind, with a made-up key locked the same way.</summary>
    void WriteOldProfile(string key)
    {
        byte[] aesKey = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), plain = Encoding.UTF8.GetBytes(key), locked = new byte[plain.Length], tag = new byte[16];
        using (var aes = new AesGcm(aesKey, 16)) aes.Encrypt(nonce, plain, locked, tag);
        byte[] box = [.. "DPAPI"u8, .. ProtectedData.Protect(aesKey, null, DataProtectionScope.CurrentUser)];
        File.WriteAllText(Path.Combine(folder, "Local State"), new JsonObject { ["os_crypt"] = new JsonObject { ["encrypted_key"] = Convert.ToBase64String(box) } }.ToJsonString());
        string saved = Convert.ToBase64String([.. "v10"u8, .. nonce, .. locked, .. tag]);
        File.WriteAllText(Path.Combine(folder, "settings.json"),
            $$"""{"aiProvider":"local","claudeModel":"claude-opus-5-5","claudeEffort":"high","localBaseUrl":"http://localhost:1234/v1","localModel":"qwen","sendCanvasImage":false,"connectorEnabled":true,"imageGenUrl":"http://127.0.0.1:7861","undoSteps":250,"undoMemoryMB":2048,"autosaveMinutes":5,"recentFiles":["C:\\pictures\\a.png",7],"windowBounds":{"x":10,"y":20,"width":1500,"height":900,"maximized":true},"apiKeyEncrypted":"{{saved}}"}""");
    }

    [Fact]
    public void Everything_from_version_1_is_taken_over_including_the_key()
    {
        WriteOldProfile("made-up-key-123");
        string before = File.ReadAllText(Path.Combine(folder, "settings.json"));
        var store = new SettingsStore(folder);
        var s = store.Current;
        Assert.Equal(("local", "claude-opus-5-5", "high", "http://localhost:1234/v1", "qwen"), (s.AiProvider, s.ClaudeModel, s.ClaudeEffort, s.LocalBaseUrl, s.LocalModel));
        Assert.Equal((false, true, "http://127.0.0.1:7861", 250, 2048, 5), (s.SendCanvasImage, s.ConnectorEnabled, s.ImageGenUrl, s.UndoSteps, s.UndoMemoryMB, s.AutosaveMinutes));
        Assert.Equal(@"C:\pictures\a.png", s.RecentFiles.Single(f => f.Length > 0));
        Assert.Equal(new WindowPlace(10, 20, 1500, 900, true), s.WindowBounds);
        Assert.Equal("made-up-key-123", store.GetApiKey());
        store.Update(x => x with { UndoSteps = 60 });
        Assert.Equal(before, File.ReadAllText(Path.Combine(folder, "settings.json"))); // version 1.x can still be used
        Assert.DoesNotContain("made-up-key-123", File.ReadAllText(store.FilePath));
        var again = new SettingsStore(folder);
        Assert.Equal((60, "made-up-key-123"), (again.Current.UndoSteps, again.GetApiKey()));
    }

    [Fact]
    public void A_damaged_file_is_kept_aside_and_normal_settings_are_used()
    {
        File.WriteAllText(Path.Combine(folder, "settings-v2.json"), "{ broken");
        var store = new SettingsStore(folder);
        Assert.Equal(100, store.Current.UndoSteps);
        Assert.NotNull(store.Problem);
        Assert.True(File.Exists(store.FilePath + ".damaged"));
    }

    [Fact]
    public void Strange_values_are_brought_back_to_sensible_ones()
    {
        File.WriteAllText(Path.Combine(folder, "settings.json"), """{"undoSteps":-5,"undoMemoryMB":99999999,"autosaveMinutes":"often","aiProvider":"skynet","claudeModel":42}""");
        var s = new SettingsStore(folder).Current;
        Assert.InRange(s.UndoSteps, 10, 1000);
        Assert.InRange(s.UndoMemoryMB, 128, 8192);
        Assert.Equal([100, 100, 115, 130, 150, 150], new[] { int.MinValue, 100, 120, 130, 145, int.MaxValue }.Select(x => new AppSettings { Size = x }.Tidy().Size));
        Assert.Equal(("claude", new AppSettings().ClaudeModel), (s.AiProvider, s.ClaudeModel));
    }

    [Fact]
    public void The_key_can_be_saved_and_removed()
    {
        var store = new SettingsStore(folder);
        Assert.True(store.SetApiKey("  secret-made-up  "));
        Assert.Equal("secret-made-up", store.GetApiKey());
        store.SetApiKey("");
        Assert.False(store.HasApiKey);
    }

    [Fact]
    public void Work_kept_after_a_crash_is_never_overwritten_by_new_work()
    {
        byte[] first = ProjectFile.Write(Support.NewPicture().Doc!), second = ProjectFile.Write(Support.NewPicture(5, 5).Doc!);
        var r = new Recovery(folder);
        r.SetAside();
        Assert.Empty(r.Kept());
        r.Save(first, "Holiday"); // ... and then the power goes out
        r = new Recovery(folder);
        r.SetAside();
        r.Save(second, "New work"); // the person starts something new without answering
        Assert.Equal("Holiday", r.Kept().Single().Name);
        Assert.Equal(first, File.ReadAllBytes(r.Kept()[0].File));
        Assert.InRange((DateTimeOffset.Now - r.Kept()[0].Time).TotalSeconds, -2, 60);
        Thread.Sleep(5);
        r = new Recovery(folder); // another crash
        r.SetAside();
        Assert.Equal(["New work", "Holiday"], r.Kept().Select(k => k.Name));
        r.TakeBack(r.Kept()[1]);
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(folder, "recovery.mnem")));
        r.Clear();
        r.Remove(r.Kept()[0]);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void A_kept_copy_from_version_1_is_found_even_without_its_note()
    {
        File.WriteAllBytes(Path.Combine(folder, "recovery.mnem"), File.ReadAllBytes(Support.Fixture("legacy-1.1.0.mnem")));
        var r = new Recovery(folder);
        r.SetAside();
        Assert.Equal("Untitled", r.Kept().Single().Name);
        Assert.NotEmpty(ProjectFile.Read(File.ReadAllBytes(r.Kept()[0].File), "x").Layers);
    }

    [Fact]
    public void Adding_to_the_Claude_app_keeps_its_other_settings()
    {
        string file = Path.Combine(folder, "claude", "config.json");
        ClaudeApp.Add(file, @"C:\Apps\Mnemosyne.exe");
        File.WriteAllText(file, """{"theme":"dark","mcpServers":{"other":{"command":"x"}}}""");
        ClaudeApp.Add(file, @"C:\Apps\Mnemosyne.exe");
        var o = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("dark", o["theme"]!.GetValue<string>());
        Assert.Equal("x", o["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal(@"C:\Apps\Mnemosyne.exe", o["mcpServers"]!["mnemosyne"]!["command"]!.GetValue<string>());
        Assert.True(File.Exists(file + ".mnemosyne-backup"));
        File.WriteAllText(file, "{ not json");
        Assert.Throws<CommandException>(() => ClaudeApp.Add(file, "x"));
        Assert.Equal("{ not json", File.ReadAllText(file));
    }
}

public sealed class ConnectorTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mnemosyne-test-").FullName;
    readonly HttpClient http = new();
    readonly Editor editor = Support.NewPicture();
    readonly ConnectorServer server;

    public ConnectorTests()
    {
        var none = new HttpClient(new FakeWeb());
        var calls = new ConnectorCalls(editor, new Assistant(editor, new ClaudeClient(none, () => null), new LocalClient(none)));
        var one = new SemaphoreSlim(1);
        server = new ConnectorServer(folder, async (tool, args) =>
        {
            await one.WaitAsync();
            try
            {
                return await calls.Call(tool, args);
            }
            finally
            {
                one.Release();
            }
        });
        server.Start();
    }

    public void Dispose()
    {
        server.Dispose();
        Directory.Delete(folder, true);
    }

    async Task<List<JsonObject>> Talk(params string[] lines)
    {
        var output = new StringWriter { NewLine = "\n" };
        await new McpBridge(folder, new StringReader(string.Join("\n", lines)), output, null, http) { LaunchPause = TimeSpan.Zero }.Run();
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!.AsObject()).ToList();
    }

    static string Call(int id, string tool, string args = "{}") =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(args) } }.ToJsonString();

    [Fact]
    public async Task The_Claude_app_can_say_hello_and_list_the_tools()
    {
        var replies = await Talk("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""", """{"jsonrpc":"2.0","method":"notifications/initialized"}""", """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", """{"jsonrpc":"2.0","id":3,"method":"nonsense"}""", "garbage");
        Assert.Equal(4, replies.Count);
        JsonObject Reply(int id) => replies.Single(r => r["id"] is { } n && n.GetValue<int>() == id);
        Assert.Equal("2025-06-18", Reply(1)["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.True(Reply(2)["result"]!["tools"]!.AsArray().Count > 50);
        Assert.Equal(-32601, Reply(3)["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task The_Claude_app_can_draw_and_look()
    {
        var a = (await Talk(Call(1, "fill_layer", """{"color":"#ff0000"}"""))).Single()["result"]!;
        Assert.False(a["isError"]!.GetValue<bool>());
        Assert.Equal(2, editor.Doc!.Layers.Count);
        Assert.StartsWith("Claude app", editor.History.UndoLabel);
        var b = (await Talk(Call(2, "view_canvas"))).Single()["result"]!["content"]!;
        var px = ImageFiles.Decode(Convert.FromBase64String(b[0]!["data"]!.GetValue<string>()));
        Assert.Equal(0xFFFF0000, px.Row(5)[5]);
        var c = (await Talk(Call(3, "fill_layer", """{"color":"nope"}"""))).Single()["result"]!;
        Assert.True(c["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Strangers_are_turned_away()
    {
        int port = JsonNode.Parse(File.ReadAllText(server.InfoFile))!["port"]!.GetValue<int>();
        var body = new StringContent("""{"tool":"get_document_info","args":{}}""");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync($"http://127.0.0.1:{port}/call", body)).StatusCode);
        using var guess = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/call") { Headers = { Authorization = new("Bearer", "guess") }, Content = new StringContent("{}") };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(guess)).StatusCode);
    }

    [Fact]
    public async Task When_Mnemosyne_is_closed_the_answer_says_what_to_do()
    {
        server.Stop();
        Assert.False(File.Exists(server.InfoFile));
        var r = (await Talk(Call(1, "get_document_info"))).Single()["result"]!;
        Assert.True(r["isError"]!.GetValue<bool>());
        Assert.Contains("Open it", r["content"]![0]!["text"]!.GetValue<string>());
    }
}
