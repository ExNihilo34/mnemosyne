using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core.Services;

/// <summary>
/// The go-between for the Claude desktop app. The Claude app starts "Mnemosyne.exe --mcp" and talks to it with the
/// Model Context Protocol: one JSON message per line. Each request is passed on to the open Mnemosyne window,
/// which is started first if needed.
/// </summary>
public sealed class McpBridge(string folder, TextReader input, TextWriter output, Action? launch, HttpClient http)
{
    static readonly string[] versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    static readonly JsonSerializerOptions compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    const string Instructions =
        "Mnemosyne is an image editor on this computer. These tools edit the image open in it, exactly like its own menus do: drawing, layers, selections, text, filters and adjustments. Coordinates are image pixels from the top-left. Call get_document_info first, use new_document if no image is open, and call view_canvas to check your work. Each tool call is one Undo step in Mnemosyne.";

    readonly SemaphoreSlim writing = new(1, 1);
    bool launched;

    public TimeSpan LaunchPause { get; init; } = TimeSpan.FromMilliseconds(500);

    string InfoFile => Path.Combine(folder, "connector.json");
    string ToolsFile => Path.Combine(folder, "connector-tools.json");

    /// <summary>Starts from the program's --mcp option.</summary>
    public static async Task Main(string folder, string program)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(11) };
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        await using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        await new McpBridge(folder, input, output, () => Process.Start(new ProcessStartInfo(program) { UseShellExecute = true })?.Dispose(), http).Run();
    }

    public async Task Run()
    {
        var working = new List<Task>();
        while (await input.ReadLineAsync() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonObject? msg = null;
            try
            {
                msg = JsonNode.Parse(line) as JsonObject;
            }
            catch (JsonException) { }
            if (msg is null) await Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = Problem(-32700, "Parse error") });
            else working.Add(Handle(msg));
            working.RemoveAll(t => t.IsCompleted);
        }
        await Task.WhenAll(working);
    }

    async Task Send(JsonObject message)
    {
        await writing.WaitAsync();
        try
        {
            await output.WriteLineAsync(message.ToJsonString(compact));
            await output.FlushAsync();
        }
        finally
        {
            writing.Release();
        }
    }

    static JsonObject Problem(int code, string message) => new() { ["code"] = code, ["message"] = message };

    static JsonObject ToolText(string text, bool failed) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }), ["isError"] = failed };

    async Task Handle(JsonObject msg)
    {
        var id = msg["id"]?.DeepClone();
        string method = (msg["method"] as JsonValue)?.TryGetValue(out string? m) == true ? m : "";
        bool isRequest = id is not null;
        var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id };
        try
        {
            var result = await Answer(method, msg["params"] as JsonObject);
            if (!isRequest) return; // notifications need no answer
            if (result is null) reply["error"] = Problem(-32601, $"Unknown method: {method}");
            else reply["result"] = result;
        }
        catch (Exception e)
        {
            if (!isRequest) return;
            if (method == "tools/call") reply["result"] = ToolText(e.Message, failed: true);
            else reply["error"] = Problem(-32603, e.Message);
        }
        await Send(reply);
    }

    async Task<JsonObject?> Answer(string method, JsonObject? args)
    {
        switch (method)
        {
            case "initialize":
                string wanted = args?["protocolVersion"]?.GetValue<string>() ?? "";
                return new JsonObject
                {
                    ["protocolVersion"] = versions.Contains(wanted) ? wanted : versions[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "mnemosyne", ["title"] = "Mnemosyne", ["version"] = typeof(McpBridge).Assembly.GetName().Version?.ToString(3) ?? "2" },
                    ["instructions"] = Instructions,
                };
            case "ping":
                return [];
            case "tools/list":
                // The tools are built into the program, so the Claude app gets its list without opening Mnemosyne.
                return new JsonObject { ["tools"] = AiTools.ForConnector() };
            case "tools/call":
                var res = await Call(args?["name"]?.GetValue<string>() ?? "", args?["arguments"]?.DeepClone() as JsonObject ?? []);
                if (res["error"]?.GetValue<string>() is { } error) return ToolText(error, failed: true);
                var content = new JsonArray();
                if (res["image"]?.GetValue<string>() is { } image) content.Add(new JsonObject { ["type"] = "image", ["data"] = image, ["mimeType"] = "image/png" });
                content.Add(new JsonObject { ["type"] = "text", ["text"] = res["text"]?.GetValue<string>() ?? "Done." });
                return new JsonObject { ["content"] = content, ["isError"] = res["isError"]?.GetValue<bool>() ?? false };
            default:
                return null;
        }
    }

    (int Port, string Token)? ReadInfo()
    {
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(InfoFile));
            return (o!["port"]!.GetValue<int>(), o["token"]!.GetValue<string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NullReferenceException or InvalidOperationException)
        {
            return null;
        }
    }

    async Task<JsonObject> Post((int Port, string Token) info, string tool, JsonObject args)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{info.Port}/call");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", info.Token);
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(new JsonObject { ["tool"] = tool, ["args"] = args.DeepClone() }.ToJsonString()));
        using var response = await http.SendAsync(request);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject ?? [];
    }

    /// <summary>Passes a call to the open Mnemosyne, starting it if needed (waits up to 30 seconds).</summary>
    async Task<JsonObject> Call(string tool, JsonObject args)
    {
        if (ReadInfo() is { } open)
        {
            try
            {
                return await Post(open, tool, args);
            }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError) { } // closed without tidying up
        }
        if (launch is null) throw new CommandException("Mnemosyne is not running. Open it, and turn on AI Settings > \"Let the Claude app use Mnemosyne\".");
        if (!launched)
        {
            launched = true;
            launch();
        }
        for (int i = 0; i < 60; i++)
        {
            await Task.Delay(LaunchPause);
            if (ReadInfo() is not { } info) continue;
            try
            {
                return await Post(info, tool, args);
            }
            catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConnectionError) { }
        }
        launched = false;
        throw new CommandException("Mnemosyne did not answer. Open it, and check that AI Settings > \"Let the Claude app use Mnemosyne\" is on.");
    }
}
