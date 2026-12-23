using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core.Services;

public enum AssistantEventKind { Text, Tool, Error }

/// <summary>Something for the chat panel to show. For a tool, Text is the step's name and Problem says what went wrong.</summary>
public sealed record AssistantEvent(AssistantEventKind Kind, string Text, string? Tool = null, string? Problem = null);

/// <summary>A picture of the open image, for an AI to look at.</summary>
public sealed record Snapshot(string Base64, string MediaType, string Note)
{
    const int MaxSide = 1568; // bigger pictures are shrunk before sending

    /// <summary>JPEG is about seven times smaller; see-through parts then show as a checkerboard. PNG keeps them see-through.</summary>
    public static Snapshot Take(ImageDocument doc, bool jpeg)
    {
        var px = doc.CompositeScaled(MaxSide, out double scale);
        byte[] file = jpeg ? ImageFiles.EncodeJpeg(px, 85, checker: true) : ImageFiles.EncodePng(px, 3);
        string note = scale >= 1
            ? $"This picture is the image at full size ({px.Width}x{px.Height})."
            : $"This picture is shrunk to {px.Width}x{px.Height} to save space. The real image is {doc.Width}x{doc.Height}; always use real image coordinates (divide picture coordinates by {scale.ToString("0.0000", CultureInfo.InvariantCulture)}).";
        return new Snapshot(Convert.ToBase64String(file), jpeg ? "image/jpeg" : "image/png", note);
    }
}

/// <summary>The commands an AI may use, in the forms the AI services expect.</summary>
public static class AiTools
{
    static IEnumerable<CommandInfo> All => Editor.Commands.Values.Where(c => c.Ai).OrderBy(c => c.Name, StringComparer.Ordinal); // a steady order helps caching

    static JsonNode? Without(JsonNode? node, params string[] keys)
    {
        switch (node)
        {
            case JsonObject o:
                var copy = new JsonObject();
                foreach (var (k, v) in o) if (!keys.Contains(k)) copy[k] = Without(v, keys);
                return copy;
            case JsonArray a:
                return new JsonArray([.. a.Select(v => Without(v, keys))]);
            default:
                return node?.DeepClone();
        }
    }

    public static JsonArray ForClaude() => [.. All.Select(c => new JsonObject { ["name"] = c.Name, ["description"] = c.Description, ["input_schema"] = Without(c.Params, "format") })];

    public static JsonArray ForLocal() =>
        [.. All.Select(c => new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["description"] = c.Description, ["parameters"] = Without(c.Params, "format") } })];

    public static JsonArray ForConnector() => [.. All.Select(c =>
    {
        var schema = (JsonObject)Without(c.Params, "format", "additionalProperties")!;
        schema["type"] = "object";
        schema["properties"] ??= new JsonObject();
        return new JsonObject { ["name"] = c.Name, ["title"] = c.Label, ["description"] = c.Description, ["inputSchema"] = schema };
    })];
}

/// <summary>Gives each AI request its own layer, so its drawing stays apart from the person's work.</summary>
public sealed class AiTurn(Editor editor, string label)
{
    bool choseLayer;
    string? autoLayer;

    public void Before(CommandInfo cmd, JsonObject args)
    {
        if (cmd.Name is "add_layer" or "select_layer") choseLayer = true;
        if (!cmd.Draws || args["layer_id"] is not null || choseLayer) return;
        autoLayer = editor.Execute("add_layer", new JsonObject { ["name"] = label })["layer_id"]!.GetValue<string>();
        choseLayer = true;
    }

    /// <summary>Removes the automatic layer again if nothing was drawn on it.</summary>
    public void CleanUp()
    {
        if (autoLayer is null || editor.Doc is not { } d || d.Layers.Count < 2) return;
        if (d.FindLayer(autoLayer) is { } layer && layer.Pixels.IsEmpty()) editor.Execute("delete_layer", new JsonObject { ["layer_id"] = layer.Id });
    }
}

/// <summary>
/// The AI Assistant. It sends the request (with a picture of the image) to Claude or a local model, runs the
/// commands the AI asks for, sends back the results, and repeats until the AI is done.
/// The whole request becomes one undo step.
/// </summary>
public sealed class Assistant(Editor editor, ClaudeClient claude, LocalClient local)
{
    const int MaxSteps = 40;
    static readonly string prompt = Resource("assistant.txt");
    static readonly string claudeExtra = "\n\n" + Resource("assistant-claude.txt");
    static readonly string localExtra = "\n\n" + Resource("assistant-local.txt");

    JsonArray claudeChat = [], localChat = [];
    CancellationTokenSource? running;

    public bool Running => running is not null;

    static string Resource(string name)
    {
        using var s = new StreamReader(typeof(Assistant).Assembly.GetManifestResourceStream(name)!);
        return s.ReadToEnd();
    }

    public void NewChat()
    {
        if (Running) return;
        claudeChat = [];
        localChat = [];
    }

    public void Stop() => running?.Cancel();

    public async Task Ask(string request, AppSettings settings, Action<AssistantEvent> tell)
    {
        if (Running) throw new CommandException("the AI is already working on something");
        if (editor.Doc is null) throw new CommandException("open or create an image first");
        running = new CancellationTokenSource();
        string label = "AI: " + (request.Length > 40 ? request[..40] + "..." : request);
        var turn = new AiTurn(editor, label);
        editor.History.BeginGroup(label);
        try
        {
            if (settings.AiProvider == "local") await RunLocal(request, settings, tell, turn, running.Token);
            else await RunClaude(request, settings, tell, turn, running.Token);
        }
        catch (OperationCanceledException)
        {
            tell(new(AssistantEventKind.Error, "Stopped."));
        }
        catch (Exception e)
        {
            tell(new(AssistantEventKind.Error, e is CommandException ? Sentence(e.Message) : e.Message));
        }
        finally
        {
            try
            {
                while (editor.Busy) await Task.Delay(20); // a big edit may still be finishing after Stop
                turn.CleanUp();
            }
            finally
            {
                editor.History.EndGroup();
                editor.Flush();
                running.Dispose();
                running = null;
            }
        }
    }

    static string Sentence(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..] + (s.EndsWith('.') ? "" : ".");

    sealed record ToolResult(string Text, bool Failed = false, Snapshot? Picture = null);

    async Task<ToolResult> RunTool(string name, JsonObject args, AiTurn turn, Action<AssistantEvent> tell, bool canSee, CancellationToken cancel)
    {
        Editor.Commands.TryGetValue(name, out var cmd);
        try
        {
            if (cmd is not { Ai: true }) throw new CommandException($"there is no tool called \"{name}\"");
            while (editor.Busy) await Task.Delay(20, cancel); // the person may have started something
            turn.Before(cmd, args);
            var result = await editor.ExecuteAsync(name, args, CommandSource.Ai, cancel);
            tell(new(AssistantEventKind.Tool, cmd.Label, name));
            if (name == "view_canvas" && canSee) return new("Here is the image as it looks now.", Picture: await Look());
            return new(result.ToJsonString());
        }
        catch (Exception e) when (e is CommandException or AiException)
        {
            tell(new(AssistantEventKind.Tool, cmd?.Label ?? name, name, e.Message));
            return new("Error: " + e.Message, Failed: true);
        }
    }

    Task<Snapshot> Look()
    {
        var doc = editor.Doc!;
        return (long)doc.Width * doc.Height > 2_000_000 ? editor.InBackground("looking at the image", () => Snapshot.Take(doc, jpeg: true)) : Task.FromResult(Snapshot.Take(doc, jpeg: true));
    }

    // ---------- Claude ----------

    static JsonObject TextBlock(string text) => new() { ["type"] = "text", ["text"] = text };

    static JsonObject ImageBlock(Snapshot s) => new()
    {
        ["type"] = "image",
        ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = s.MediaType, ["data"] = s.Base64 },
    };

    async Task RunClaude(string request, AppSettings settings, Action<AssistantEvent> tell, AiTurn turn, CancellationToken cancel)
    {
        var content = new JsonArray();
        if (settings.SendCanvasImage)
        {
            var shot = await Look();
            content.Add(ImageBlock(shot));
            content.Add(TextBlock("Current image. " + shot.Note));
        }
        content.Add(TextBlock("Document: " + editor.Doc!.Describe().ToJsonString()));
        content.Add(TextBlock(request));

        // Work on a copy, so a first request that fails leaves the chat as it was and can simply be tried again.
        var chat = (JsonArray)claudeChat.DeepClone();
        // Two messages in a row from the person are joined (this happens after a stopped request).
        if (chat.Count > 0 && chat[^1]!["role"]!.GetValue<string>() == "user")
            foreach (var block in content.ToArray())
            {
                content.Remove(block);
                chat[^1]!["content"]!.AsArray().Add(block);
            }
        else chat.Add(new JsonObject { ["role"] = "user", ["content"] = content });

        var tools = AiTools.ForClaude();
        for (int step = 0; step < MaxSteps; step++)
        {
            cancel.ThrowIfCancellationRequested();
            var reply = await claude.Send(settings.ClaudeModel, settings.ClaudeEffort, prompt + claudeExtra, tools, chat, cancel);
            claudeChat = chat;
            var blocks = reply["content"] as JsonArray ?? [];
            if (blocks.Count > 0) chat.Add(new JsonObject { ["role"] = "assistant", ["content"] = blocks.DeepClone() }); // kept exactly as it came
            foreach (var b in blocks)
                if (b?["type"]?.GetValue<string>() == "text" && b["text"]?.GetValue<string>() is { } t && !string.IsNullOrWhiteSpace(t)) tell(new(AssistantEventKind.Text, t.Trim()));

            string stop = reply["stop_reason"]?.GetValue<string>() ?? "";
            var uses = blocks.OfType<JsonObject>().Where(b => b["type"]?.GetValue<string>() == "tool_use").ToList();
            if (stop == "refusal")
            {
                claudeChat = []; // a declined message would be declined again if it stayed in the chat
                throw new AiException("Claude declined this request. Try asking in a different way.");
            }
            if (stop == "pause_turn") continue;
            if (stop == "max_tokens" && uses.Count == 0) throw new AiException("The reply got too long and was cut off. Try a smaller request.");
            if (uses.Count == 0) return;

            var results = new JsonArray();
            chat.Add(new JsonObject { ["role"] = "user", ["content"] = results });
            foreach (var use in uses)
            {
                ToolResult r;
                try
                {
                    // A reply that was cut off can end in the middle of a command, so its last command isn't safe to run.
                    if (stop == "max_tokens" && use == uses[^1]) r = new("Error: the reply was cut off before this command was complete. Send it again, with fewer points or steps.", Failed: true);
                    else r = cancel.IsCancellationRequested ? new("Cancelled by the user.", Failed: true) : await RunTool(use["name"]!.GetValue<string>(), use["input"] as JsonObject ?? [], turn, tell, canSee: true, cancel);
                }
                catch (OperationCanceledException)
                {
                    r = new("Cancelled by the user.", Failed: true);
                }
                var result = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = use["id"]!.GetValue<string>() };
                result["content"] = r.Picture is { } p ? new JsonArray(ImageBlock(p), TextBlock($"{r.Text} {p.Note}")) : JsonValue.Create(r.Text);
                if (r.Failed) result["is_error"] = true;
                results.Add(result);
            }
        }
        throw new AiException("The AI took too many steps and was stopped. Try breaking the request into smaller parts.");
    }

    // ---------- models on this computer ----------

    async Task RunLocal(string request, AppSettings settings, Action<AssistantEvent> tell, AiTurn turn, CancellationToken cancel)
    {
        if (settings.LocalModel.Length == 0) throw new AiException("Choose a local model in AI Settings first.");
        var chat = (JsonArray)localChat.DeepClone();
        chat.Add(new JsonObject { ["role"] = "user", ["content"] = $"Document: {editor.Doc!.Describe().ToJsonString()}\n\n{request}" });
        var tools = AiTools.ForLocal();
        for (int step = 0; step < MaxSteps; step++)
        {
            cancel.ThrowIfCancellationRequested();
            JsonArray all = [new JsonObject { ["role"] = "system", ["content"] = prompt + localExtra }, .. chat.Select(m => m!.DeepClone())];
            var reply = await local.Send(settings.LocalBaseUrl, settings.LocalModel, all, tools, cancel);
            localChat = chat;
            var msg = (reply["choices"] as JsonArray)?.FirstOrDefault()?["message"] as JsonObject ?? throw new AiException("The local model sent an empty reply.");
            string text = msg["content"] is JsonValue v && v.TryGetValue(out string? s) ? s : "";
            var calls = msg["tool_calls"] as JsonArray ?? [];
            var kept = new JsonObject { ["role"] = "assistant", ["content"] = text };
            if (calls.Count > 0) kept["tool_calls"] = calls.DeepClone();
            chat.Add(kept);
            if (!string.IsNullOrWhiteSpace(text)) tell(new(AssistantEventKind.Text, text.Trim()));
            if (calls.Count == 0) return;
            foreach (var call in calls)
            {
                string name = call?["function"]?["name"]?.GetValue<string>() ?? "";
                ToolResult r;
                if (cancel.IsCancellationRequested) r = new("Cancelled by the user.");
                else if (ReadArguments(call?["function"]?["arguments"]) is not { } args)
                {
                    r = new("Error: the tool settings were not valid JSON.");
                    tell(new(AssistantEventKind.Tool, name, name, "the AI sent settings that couldn't be read"));
                }
                else
                {
                    try
                    {
                        r = await RunTool(name, args, turn, tell, canSee: false, cancel);
                        if (name == "view_canvas" && !r.Failed) r = new("Seeing the image is not available with local models. Use get_document_info to check the layers.");
                    }
                    catch (OperationCanceledException)
                    {
                        r = new("Cancelled by the user.");
                    }
                }
                chat.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call?["id"]?.DeepClone(), ["name"] = name, ["content"] = r.Text });
            }
        }
        throw new AiException("The AI took too many steps and was stopped. Try breaking the request into smaller parts.");
    }

    static JsonObject? ReadArguments(JsonNode? raw)
    {
        if (raw is JsonObject o) return (JsonObject)o.DeepClone();
        if (raw is null) return [];
        try
        {
            string text = raw.GetValue<string>();
            return string.IsNullOrWhiteSpace(text) ? [] : JsonNode.Parse(text) as JsonObject;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
