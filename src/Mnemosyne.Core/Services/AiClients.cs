using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core.Services;

/// <summary>A problem with an AI service, with a message that says what to do next.</summary>
public sealed class AiException(string message) : Exception(message);

/// <summary>A Claude model people can pick in AI Settings.</summary>
public sealed record ClaudeModel(string Id, string Label);

/// <summary>Talks to Claude. One request in, one reply out.</summary>
public sealed class ClaudeClient(HttpClient http, Func<string?> apiKey)
{
    public static readonly IReadOnlyList<ClaudeModel> Models =
    [
        new("claude-opus-5-6", "Claude Opus 5.6 (best results)"),
        new("claude-sonnet-5-6", "Claude Sonnet 5.6 (faster, cheaper)"),
        new("claude-haiku-5-5", "Claude Haiku 5.5 (fastest, cheapest)"),
        new("claude-fable-5-2", "Claude Fable 5.2 (most capable, costs more)"),
        new("claude-opus-5-5", "Claude Opus 5.5 (previous version)"),
    ];

    /// <summary>Waiting time before the first retry; tests make it short.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    static Uri Address => new((Environment.GetEnvironmentVariable("ANTHROPIC_BASE_URL") is { Length: > 0 } u ? u.TrimEnd('/') : "https://api.anthropic.com") + "/v1/messages?beta=true");

    public async Task<JsonObject> Send(string model, string effort, string system, JsonArray tools, JsonArray messages, CancellationToken cancel)
    {
        string key = apiKey() ?? throw new AiException("Add your Claude API key in AI Settings first.");
        var body = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = 16000,
            ["system"] = system,
            ["tools"] = tools.DeepClone(),
            ["messages"] = messages.DeepClone(),
            ["output_config"] = new JsonObject { ["effort"] = effort },
            // The chat is sent again with every request. Caching lets Claude reuse what it has already read (cheaper and faster).
            ["cache_control"] = new JsonObject { ["type"] = "ephemeral" },
        };
        // If a safety check declines the request, Claude may retry it on another suitable model. Haiku has no fallback.
        bool fallback = !model.StartsWith("claude-haiku", StringComparison.Ordinal);
        if (fallback) body["fallbacks"] = "default";
        byte[] bytes = Encoding.UTF8.GetBytes(body.ToJsonString());

        for (int attempt = 0; ; attempt++)
        {
            TimeSpan? wait = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Address) { Content = new ByteArrayContent(bytes) };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                request.Headers.TryAddWithoutValidation("x-api-key", key);
                request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                if (fallback) request.Headers.TryAddWithoutValidation("anthropic-beta", "server-side-fallback-2026-07-01");
                using var response = await http.SendAsync(request, cancel);
                string text = await response.Content.ReadAsStringAsync(cancel);
                if (response.IsSuccessStatusCode)
                    return Parse(text) ?? throw new AiException("Claude sent a reply Mnemosyne couldn't read. Try again.");
                int code = (int)response.StatusCode;
                if (attempt < 2 && (code is 408 or 409 or 429 || code >= 500)) wait = response.Headers.RetryAfter?.Delta;
                else throw new AiException(Explain(response.StatusCode, text));
                if (wait > TimeSpan.FromSeconds(60)) throw new AiException(Explain(response.StatusCode, text));
            }
            catch (HttpRequestException) when (attempt < 2) { }
            catch (HttpRequestException)
            {
                throw new AiException("Couldn't reach Claude. Check your internet connection.");
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new AiException("Claude took too long to answer. Try again, or ask for something smaller.");
            }
            await Task.Delay(wait ?? RetryDelay * (attempt + 1), cancel);
        }
    }

    static JsonObject? Parse(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static string Explain(HttpStatusCode status, string text)
    {
        string detail = "";
        try
        {
            detail = Parse(text)?["error"]?["message"]?.GetValue<string>() ?? "";
        }
        catch (InvalidOperationException) { }
        if (detail.Length > 300) detail = detail[..300] + "...";
        return (int)status switch
        {
            401 => "Claude rejected the API key. Check it in AI Settings.",
            403 => "This API key is not allowed to use that model.",
            404 => "That Claude model was not found. Pick another in AI Settings.",
            413 => "This chat has grown too big to send to Claude. Start a new chat (AI > New AI Chat, or the ↻ button in the AI Assistant panel) and ask again.",
            429 => "Claude is rate limiting this key. Wait a moment and try again.",
            400 => $"Claude couldn't read the request: {detail}",
            529 => "Claude is very busy right now. Wait a minute and try again.",
            _ => $"Claude error {(int)status}{(detail.Length > 0 ? ": " + detail : "")}. Try again in a moment.",
        };
    }
}

/// <summary>Talks to a model server on this computer (Ollama, LM Studio and others share one format).</summary>
public sealed class LocalClient(HttpClient http)
{
    static string Check(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var u)) throw new AiException("The local server address is not a valid web address.");
        if (u.Scheme is not ("http" or "https")) throw new AiException("The local server address must start with http:// or https://");
        return u.ToString().TrimEnd('/');
    }

    public async Task<JsonObject> Send(string address, string model, JsonArray messages, JsonArray tools, CancellationToken cancel)
    {
        string url = Check(address) + "/chat/completions";
        var body = new JsonObject { ["model"] = model, ["messages"] = messages.DeepClone(), ["tools"] = tools.DeepClone(), ["stream"] = false };
        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(url, content, cancel);
            string text = await response.Content.ReadAsStringAsync(cancel);
            if (!response.IsSuccessStatusCode) throw new AiException($"Local server error {(int)response.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
            return JsonNode.Parse(text) as JsonObject ?? throw new AiException("The local model sent an empty reply.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new AiException($"Couldn't reach the local AI server. Is Ollama or LM Studio running? ({e.Message})");
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new AiException("The local model took too long to answer. A smaller model may be quicker.");
        }
    }

    /// <summary>The models a local server has, for AI Settings.</summary>
    public async Task<List<string>> Models(string address)
    {
        string url = Check(address) + "/models";
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync(url, limit.Token);
            if (!response.IsSuccessStatusCode) throw new AiException($"The server answered with an error ({(int)response.StatusCode}). Check the address.");
            var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(limit.Token)) as JsonObject;
            return data?["data"] is JsonArray list ? list.Select(m => m?["id"]?.GetValue<string>()).OfType<string>().ToList() : [];
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            throw new AiException("Couldn't reach the local AI server. Start Ollama or LM Studio, then try again.");
        }
    }
}

/// <summary>
/// Makes pictures with Stable Diffusion on this computer, through the web address that Forge,
/// AUTOMATIC1111 and SD.Next offer when started with --api.
/// </summary>
public sealed class StableDiffusion(HttpClient http, Func<string> address) : IPictureMaker
{
    static string Base(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new AiException("The image generator address must start with http:// or https://");
        return u.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    static AiException NoAnswer(string at) =>
        new($"No image generator answered at {at}. Start Forge or AUTOMATIC1111 with the --api option, or fix the address in AI Settings.");

    public async Task<List<string>> Test(string at)
    {
        at = Base(at);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var response = await http.GetAsync(at + "/sdapi/v1/sd-models", limit.Token);
            if (!response.IsSuccessStatusCode) throw new AiException($"The server answered with an error ({(int)response.StatusCode}). Is the --api option on?");
            var models = JsonNode.Parse(await response.Content.ReadAsStringAsync(limit.Token)) as JsonArray ?? [];
            return models.Select(m => (m?["model_name"] ?? m?["title"])?.GetValue<string>()).OfType<string>().ToList();
        }
        catch (OperationCanceledException)
        {
            throw new AiException($"The image generator at {at} didn't answer in time. Check that it has finished starting and was started with the --api option.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException)
        {
            throw NoAnswer(at);
        }
    }

    public async Task<byte[]> Generate(PictureRequest p, CancellationToken cancel)
    {
        string at = Base(address());
        var body = new JsonObject
        {
            ["prompt"] = p.Prompt, ["negative_prompt"] = p.NegativePrompt ?? "", ["width"] = p.Width, ["height"] = p.Height,
            ["steps"] = p.Steps ?? 25, ["cfg_scale"] = 7, ["seed"] = p.Seed ?? -1, ["batch_size"] = 1, ["n_iter"] = 1,
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            using var response = await http.PostAsJsonAsync(at + "/sdapi/v1/txt2img", body, limit.Token);
            if (!response.IsSuccessStatusCode) throw new AiException($"The image generator answered with an error ({(int)response.StatusCode}).");
            var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            string? image = data?["images"] is JsonArray { Count: > 0 } list ? list[0]?.GetValue<string>() : null;
            if (string.IsNullOrEmpty(image)) throw new AiException("The image generator sent back no picture.");
            int comma = image.StartsWith("data:", StringComparison.Ordinal) ? image.IndexOf(',') + 1 : 0;
            return Convert.FromBase64String(image[comma..]);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new AiException("The image generator took too long (over 10 minutes).");
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            throw new AiException("The image generator sent back something Mnemosyne couldn't read.");
        }
        catch (HttpRequestException)
        {
            throw NoAnswer(at);
        }
    }
}
