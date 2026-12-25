using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Mnemosyne.UiTests;

/// <summary>The AI parts, with a stand-in for Claude on this computer. Nothing is sent to the real service.</summary>
public sealed class AiTests : IDisposable
{
    readonly HttpListener server = new();
    readonly string address;
    readonly List<JsonNode> requests = [];
    readonly Queue<(string Reply, int DelayMs)> replies = new();

    public AiTests()
    {
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            address = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}";
        }
        server.Prefixes.Add(address + "/");
        server.Start();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                try
                {
                    var c = await server.GetContextAsync();
                    string body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                    if (body.Length > 0) requests.Add(JsonNode.Parse(body)!);
                    var (reply, delay) = c.Request.Url!.AbsolutePath.EndsWith("/models") ? ("""{"data":[{"id":"tiny-model"}]}""", 0) : c.Request.Url.AbsolutePath.EndsWith("/sd-models") ? ("""[{"model_name":"dream"}]""", 0) : replies.Dequeue();
                    await Task.Delay(delay);
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(reply));
                    c.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { }
            }
        });
    }

    public void Dispose() => server.Close();

    static string Says(string text) => $$"""{"content":[{"type":"text","text":"{{text}}"}],"stop_reason":"end_turn"}""";

    static void AddKey(Driver app)
    {
        app.Press("Ctrl+K");
        app.Click("set-key");
        app.Type("made-up-key-for-tests");
        app.Click("dialog-save");
    }

    static bool Chat(Driver app, string part) => app.Find("ai-log").FindAll(System.Windows.Automation.TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Cast<System.Windows.Automation.AutomationElement>()
        .Any(e => e.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out var v) && ((System.Windows.Automation.ValuePattern)v).Current.Value.Contains(part));

    [UiFact]
    public void Ask_Claude_to_draw_and_stop_it()
    {
        using var app = new Driver(size: (1366, 768), env: new() { ["ANTHROPIC_BASE_URL"] = address });
        if (app.Has("tab-ai")) // in a very wide window both panels are always there
        {
            Assert.False(app.Has("ai-input"), "without an AI the adjustments come first");
            app.Click("tab-ai");
        }
        app.Shot("ai-no-key");
        AddKey(app);
        Assert.DoesNotContain("made-up", File.ReadAllText(Path.Combine(app.Folder, "settings-v2.json")));
        app.NewImage(400, 300);
        // The ideas only fill in the box; nothing is sent until the person says so.
        app.Shot("ai-ideas");
        app.Click("idea-1");
        Driver.Wait(() => app.Text("ai-input") == "Make it warmer", "the idea in the box");
        app.Press("Ctrl+A");
        app.Press("Delete");
        replies.Enqueue(("""{"content":[{"type":"text","text":"I'll paint a sun."},{"type":"tool_use","id":"a","name":"draw_ellipse","input":{"center_x":200,"center_y":150,"radius_x":80,"radius_y":80,"fill":"#ffcc00"}},{"type":"tool_use","id":"b","name":"draw_ellipse","input":{"center_x":"far"}}],"stop_reason":"tool_use"}""", 0));
        replies.Enqueue((Says("There is your sun. One more idea: add some clouds."), 0));
        app.Press("Ctrl+/");
        app.Type("draw a sun\n");
        Driver.Wait(() => Chat(app, "There is your sun"), "the answer");
        app.Shot("ai-chat");
        Assert.Equal("#ffcc00", app.Export().At(200, 150));
        app.Press("Ctrl+Z");
        app.WaitStatus("Undid: AI: draw a sun");
        // Stop in the middle.
        replies.Enqueue((Says("too late"), 6000));
        app.Press("Ctrl+/");
        app.Type("draw more\n");
        app.Find("ai-stop");
        app.Shot("ai-working");
        app.Press("Ctrl+Z");
        app.WaitStatus("Wait for the AI to finish");
        app.Click("ai-stop");
        Driver.Wait(() => Chat(app, "Stopped."), "it to stop", 3);
        app.Click("ai-new-chat");
        Assert.False(Chat(app, "There is your sun"));
    }

    [UiFact]
    public void Without_internet_it_says_what_to_check()
    {
        using var app = new Driver(size: (1366, 768), env: new() { ["ANTHROPIC_BASE_URL"] = "http://127.0.0.1:9" });
        AddKey(app);
        app.NewImage(200, 200);
        app.Press("Ctrl+/");
        app.Type("hello\n");
        Thread.Sleep(9000); // it tries three times
        app.Shot("ai-offline");
        Driver.Wait(() => Chat(app, "Check your internet connection"), "the message", 20);
        app.Menu("ai", "ai.generate");
        app.Type("a lighthouse");
        app.Shot("dialog-generate");
        app.Click("dialog-generate");
        app.WaitStatus("No image generator answered", 15);
        Assert.DoesNotContain("went wrong", app.Status);
        Assert.Contains("AI Settings", app.Status);
        app.Shot("generate-offline");
    }

    [UiFact]
    public void Ai_settings_and_the_Claude_app()
    {
        using var app = new Driver(size: (1366, 768));
        app.Press("Ctrl+K");
        app.Shot("ai-settings");
        app.Set("set-local-url", address + "/v1");
        app.Click("set-find-models");
        Driver.Wait(() => app.Find("set-local-model").Current.Name.Length > 0 && !app.Find("set-find-models").Current.IsOffscreen, "models");
        app.Set("set-imagegen-url", address);
        app.Click("set-imagegen-test");
        Thread.Sleep(500);
        app.Shot("ai-settings-bottom");
        app.Click("set-connector-add");
        app.Click("dialog-add");
        Driver.Wait(() => File.Exists(Path.Combine(app.Folder, "claude", "config.json")), "the Claude app's settings");
        app.Click("dialog-save");
        // Now be the Claude app: start the program it was told to start, and talk to it.
        var entry = JsonNode.Parse(File.ReadAllText(Path.Combine(app.Folder, "claude", "config.json")))!["mcpServers"]!["mnemosyne"]!;
        Assert.Equal(Driver.Exe, entry["command"]!.GetValue<string>(), ignoreCase: true);
        var start = new ProcessStartInfo(entry["command"]!.GetValue<string>(), entry["args"]!.AsArray().Select(a => a!.GetValue<string>())) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        start.Environment["MNEMOSYNE_DATA"] = app.Folder;
        using var bridge = Process.Start(start)!;
        JsonNode Ask(string method, string args)
        {
            bridge.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\",\"params\":" + args + "}");
            return JsonNode.Parse(bridge.StandardOutput.ReadLine()!)!["result"]!;
        }
        Assert.Equal("mnemosyne", Ask("initialize", """{"protocolVersion":"2025-06-18"}""")["serverInfo"]!["name"]!.GetValue<string>());
        Ask("tools/call", """{"name":"new_document","arguments":{"width":320,"height":240}}""");
        var done = Ask("tools/call", """{"name":"fill_layer","arguments":{"color":"#00ff00"}}""");
        Assert.False(done["isError"]!.GetValue<bool>(), done.ToJsonString());
        app.WaitStatus("Claude app: ");
        app.Shot("claude-app");
        Assert.Equal("image", Ask("tools/call", """{"name":"view_canvas","arguments":{}}""")["content"]![0]!["type"]!.GetValue<string>());
        bridge.StandardInput.Close();
        Assert.True(bridge.WaitForExit(5000));
        Assert.Equal("#00ff00", app.Export().At(10, 10));
        app.Close("only-the-picture"); // the Claude app drew on a layer of its own
        Assert.False(File.Exists(Path.Combine(app.Folder, "connector.json")));
    }
}
