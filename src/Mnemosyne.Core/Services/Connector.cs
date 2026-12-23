using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core.Services;

/// <summary>
/// Lets the Claude desktop app use Mnemosyne. While it is on, Mnemosyne listens on a private address that only
/// this computer can reach (127.0.0.1, a random port and a secret code). The Claude app starts
/// "Mnemosyne.exe --mcp" (see <see cref="McpBridge"/>), which finds the address in connector.json.
/// </summary>
public sealed class ConnectorServer(string folder, Func<string, JsonObject, Task<JsonObject>> call) : IDisposable
{
    const int MaxBody = 50 * 1024 * 1024;

    TcpListener? listener;
    CancellationTokenSource? stopping;
    string token = "";

    public string InfoFile => Path.Combine(folder, "connector.json");
    public string ToolsFile => Path.Combine(folder, "connector-tools.json");
    public bool Running => listener is not null;

    public void Start()
    {
        if (Running) return;
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        listener = l;
        stopping = new CancellationTokenSource();
        token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        try
        {
            Directory.CreateDirectory(folder);
            var info = new JsonObject { ["port"] = ((IPEndPoint)l.LocalEndpoint).Port, ["token"] = token, ["pid"] = Environment.ProcessId };
            ImageFiles.WriteSafely(InfoFile, JsonSerializer.SerializeToUtf8Bytes(info));
            // The list the bridge answers with while Mnemosyne is closed.
            ImageFiles.WriteSafely(ToolsFile, JsonSerializer.SerializeToUtf8Bytes(AiTools.ForConnector()));
        }
        catch
        {
            Stop();
            throw;
        }
        _ = Accept(l, stopping.Token);
    }

    public void Stop()
    {
        if (listener is null) return;
        stopping?.Cancel();
        listener.Stop();
        listener = null;
        token = "";
        try
        {
            // Leave the file alone if another Mnemosyne has written its own since.
            if (JsonNode.Parse(File.ReadAllText(InfoFile))?["pid"]?.GetValue<int>() == Environment.ProcessId) File.Delete(InfoFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
    }

    public void Dispose() => Stop();

    async Task Accept(TcpListener l, CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                var client = await l.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
                _ = Task.Run(() => Serve(client, cancel), cancel);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                if (cancel.IsCancellationRequested || e is ObjectDisposedException) return;
            }
        }
    }

    async Task Serve(TcpClient client, CancellationToken cancel)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var (status, reply) = await Answer(stream, cancel);
                byte[] body = Encoding.UTF8.GetBytes(reply.ToJsonString());
                string head = $"HTTP/1.1 {status} {(HttpStatusCode)status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancel);
                await stream.WriteAsync(body, cancel);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
        }
    }

    static JsonObject Error(string text) => new() { ["error"] = text };

    async Task<(int, JsonObject)> Answer(NetworkStream stream, CancellationToken cancel)
    {
        using var slow = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        slow.CancelAfter(TimeSpan.FromSeconds(30)); // a caller that never finishes its request can't hold a connection forever
        var head = new List<byte>(1024);
        var one = new byte[1];
        var buffered = new BufferedStream(stream, 8192);
        while (true)
        {
            if (await buffered.ReadAsync(one, slow.Token) == 0) return (400, Error("bad request"));
            head.Add(one[0]);
            if (head.Count > 32 * 1024) return (400, Error("bad request"));
            if (head.Count >= 4 && head[^1] == '\n' && head[^2] == '\r' && head[^3] == '\n' && head[^4] == '\r') break;
        }
        var lines = Encoding.ASCII.GetString([.. head]).Split("\r\n");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
            if (line.IndexOf(':') is > 0 and var i) headers[line[..i].Trim()] = line[(i + 1)..].Trim();

        string given = headers.GetValueOrDefault("Authorization", "");
        if (!given.StartsWith("Bearer ", StringComparison.Ordinal) || token.Length == 0
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given[7..]), Encoding.UTF8.GetBytes(token))) return (401, Error("not allowed"));
        if (!lines[0].StartsWith("POST /call ", StringComparison.Ordinal)) return (404, Error("not found"));
        if (!int.TryParse(headers.GetValueOrDefault("Content-Length"), out int length) || length < 0) return (400, Error("bad request"));
        if (length > MaxBody) return (413, Error("too large"));
        var body = new byte[length];
        await buffered.ReadExactlyAsync(body, slow.Token);

        JsonObject? request;
        try
        {
            request = JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            return (400, Error("bad request"));
        }
        if (request?["tool"] is not JsonValue v || !v.TryGetValue(out string? tool)) return (400, Error("missing tool"));
        if (tool == "__list") return (200, new JsonObject { ["tools"] = AiTools.ForConnector() });
        try
        {
            return (200, await call(tool, request["args"]?.DeepClone() as JsonObject ?? []).WaitAsync(TimeSpan.FromMinutes(10), cancel));
        }
        catch (TimeoutException)
        {
            return (200, Error("Mnemosyne took too long to answer."));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return (200, Error(e.Message));
        }
    }
}

/// <summary>Runs the Claude app's tool calls on the open image. Call it on the window's thread.</summary>
public sealed class ConnectorCalls(Editor editor, Assistant assistant)
{
    AiTurn? turn;
    ImageDocument? doc;
    DateTime last;

    /// <summary>True while a dialog is open in the window.</summary>
    public Func<bool> DialogOpen { get; init; } = () => false;
    public Action<string> Status { get; init; } = _ => { };

    static JsonObject Error(string text) => new() { ["error"] = text };

    public async Task<JsonObject> Call(string tool, JsonObject args)
    {
        if (!Editor.Commands.TryGetValue(tool, out var cmd) || !cmd.Ai) return Error($"Mnemosyne has no tool called \"{tool}\".");
        if (assistant.Running) return Error("Mnemosyne's own AI Assistant is busy right now. Try again when it has finished.");
        if (DialogOpen()) return Error("A dialog is open in Mnemosyne. Ask the person to close it first.");
        if (cmd.NeedsDocument && editor.Doc is null) return Error("No image is open in Mnemosyne. Use new_document to start one, or ask the person to open an image.");
        for (int i = 0; editor.Busy && i < 600; i++) await Task.Delay(100);
        bool mine = editor.History.BeginGroup("Claude app: " + cmd.Label);
        try
        {
            if (cmd.NeedsDocument) Session().Before(cmd, args);
            var result = await editor.ExecuteAsync(tool, args, CommandSource.Ai);
            Status("Claude app: " + cmd.Label);
            if (tool == "view_canvas")
            {
                var shot = Snapshot.Take(editor.Doc!, jpeg: false);
                return new JsonObject { ["image"] = shot.Base64, ["text"] = "Here is the image as it looks now. " + shot.Note };
            }
            return new JsonObject { ["text"] = result.ToJsonString() };
        }
        catch (Exception e) when (e is CommandException or AiException)
        {
            return new JsonObject { ["text"] = "Error: " + e.Message, ["isError"] = true };
        }
        finally
        {
            if (mine) editor.History.EndGroup();
            editor.Flush();
        }
    }

    /// <summary>Drawing goes on its own layer. A new layer starts after three quiet minutes or with a new image.</summary>
    AiTurn Session()
    {
        if (turn is null || doc != editor.Doc || DateTime.UtcNow - last > TimeSpan.FromMinutes(3)) turn = new AiTurn(editor, "Claude app");
        (doc, last) = (editor.Doc, DateTime.UtcNow);
        return turn;
    }
}

/// <summary>Adds Mnemosyne to the Claude desktop app's settings file.</summary>
public static class ClaudeApp
{
    public static string ConfigFile =>
        Environment.GetEnvironmentVariable("MNEMOSYNE_CLAUDE_CONFIG") is { Length: > 0 } f ? f
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json");

    static JsonObject Entry(string program) => new() { ["command"] = program, ["args"] = new JsonArray("--mcp") };

    static readonly JsonSerializerOptions indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Snippet(string program) => new JsonObject { ["mcpServers"] = new JsonObject { ["mnemosyne"] = Entry(program) } }.ToJsonString(indented);

    /// <summary>Adds the entry, after saving a copy of the file next to it. Everything else in the file stays as it is.</summary>
    public static void Add(string file, string program)
    {
        var config = new JsonObject();
        if (File.Exists(file))
        {
            string text = File.ReadAllText(file);
            try
            {
                if (!string.IsNullOrWhiteSpace(text)) config = JsonNode.Parse(text) as JsonObject ?? throw new JsonException();
            }
            catch (JsonException)
            {
                throw new CommandException("The Claude app's settings file isn't valid JSON, so Mnemosyne left it alone. Use Copy setup instead.");
            }
            File.Copy(file, file + ".mnemosyne-backup", true);
        }
        if (config["mcpServers"] is not JsonObject servers) config["mcpServers"] = servers = [];
        servers["mnemosyne"] = Entry(program);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        ImageFiles.WriteSafely(file, Encoding.UTF8.GetBytes(config.ToJsonString(indented)));
    }
}
