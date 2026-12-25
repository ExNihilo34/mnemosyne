using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Mnemosyne.Core.Services;

public sealed record WindowPlace(double X, double Y, double Width, double Height, bool Maximized);

/// <summary>Everything Mnemosyne remembers between starts. The API key is stored apart, encrypted.</summary>
public sealed record AppSettings
{
    public string AiProvider { get; init; } = "claude"; // or "local"
    public string ClaudeModel { get; init; } = "claude-opus-5-6";
    public string ClaudeEffort { get; init; } = "medium";
    public string LocalBaseUrl { get; init; } = "http://localhost:11434/v1";
    public string LocalModel { get; init; } = "";
    public bool SendCanvasImage { get; init; } = true;
    public bool ConnectorEnabled { get; init; }
    public string ImageGenUrl { get; init; } = "http://127.0.0.1:7860";
    public int UndoSteps { get; init; } = 100;
    public int UndoMemoryMB { get; init; } = 1024;
    public int AutosaveMinutes { get; init; } = 1;
    public string[] RecentFiles { get; init; } = [];
    public WindowPlace? WindowBounds { get; init; }
    public double PanelWidth { get; init; } = 300;
    /// <summary>How much of the height below the colors the Layers panel gets; the AI Assistant gets the rest.</summary>
    public double LayersShare { get; init; } = 0.45;
    public string Look { get; init; } = "night"; // or "day", or "windows" to follow Windows
    /// <summary>How big text and buttons are, in percent.</summary>
    public int Size { get; init; } = 100;
    /// <summary>Whether a bar with the next steps comes up when something is selected.</summary>
    public bool SelectionBar { get; init; } = true;
    /// <summary>Whether there are rulers around the picture.</summary>
    public bool Rulers { get; init; }
    public string ExportKind { get; init; } = "jpeg"; // or "png" or "webp"
    public int ExportQuality { get; init; } = 85;
    public string? ApiKeyEncrypted { get; init; }

    public static readonly int[] Sizes = [100, 115, 130, 150];

    /// <summary>Puts numbers back in their allowed range and replaces anything missing.</summary>
    public AppSettings Tidy() => this with
    {
        AiProvider = AiProvider == "local" ? "local" : "claude",
        ClaudeModel = string.IsNullOrWhiteSpace(ClaudeModel) ? "claude-opus-5-6" : ClaudeModel,
        ClaudeEffort = ClaudeEffort is "low" or "high" ? ClaudeEffort : "medium",
        LocalBaseUrl = string.IsNullOrWhiteSpace(LocalBaseUrl) ? "http://localhost:11434/v1" : LocalBaseUrl,
        LocalModel = LocalModel ?? "",
        ImageGenUrl = string.IsNullOrWhiteSpace(ImageGenUrl) ? "http://127.0.0.1:7860" : ImageGenUrl,
        Look = Look is "day" or "windows" ? Look : "night",
        Size = Sizes.MinBy(s => Math.Abs((long)s - Size)),
        ExportKind = ExportKind is "png" or "webp" ? ExportKind : "jpeg",
        ExportQuality = Math.Clamp(ExportQuality, 1, 100),
        UndoSteps = Math.Clamp(UndoSteps, 10, 1000),
        UndoMemoryMB = Math.Clamp(UndoMemoryMB, 128, 8192),
        AutosaveMinutes = Math.Clamp(AutosaveMinutes, 0, 30),
        RecentFiles = RecentFiles?.Where(f => !string.IsNullOrWhiteSpace(f)).Take(10).ToArray() ?? [],
        PanelWidth = double.IsFinite(PanelWidth) ? Math.Clamp(PanelWidth, 260, 620) : 300,
        LayersShare = double.IsFinite(LayersShare) ? Math.Clamp(LayersShare, 0.15, 0.85) : 0.45,
    };
}

/// <summary>
/// Reads and writes the settings file. Version 2 has its own file, so version 1.1.0 keeps working with
/// the old one. On the first start the old settings (and the encrypted key) are carried over.
/// </summary>
public sealed class SettingsStore
{
    static readonly JsonSerializerOptions json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    readonly Lock gate = new();

    public string Folder { get; }
    public AppSettings Current { get; private set; }

    /// <summary>Something the person should know about the settings file, or null.</summary>
    public string? Problem { get; private set; }

    public string FilePath => Path.Combine(Folder, "settings-v2.json");
    public string OldFilePath => Path.Combine(Folder, "settings.json");

    /// <summary>Where Mnemosyne keeps its data. MNEMOSYNE_DATA points it elsewhere, for testing.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("MNEMOSYNE_DATA") is { Length: > 0 } f ? Path.GetFullPath(f) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mnemosyne");

    public SettingsStore(string folder)
    {
        Folder = folder;
        Current = Load();
    }

    AppSettings Load()
    {
        if (File.Exists(FilePath))
        {
            try
            {
                return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), json) ?? new()).Tidy();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                // Keep the unreadable file so nothing is lost, and start with normal settings.
                try
                {
                    File.Copy(FilePath, FilePath + ".damaged", true);
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                Problem = "The settings file was damaged, so Mnemosyne started with its normal settings. Check AI Settings if you use the AI.";
            }
        }
        return ImportOld() ?? new AppSettings();
    }

    /// <summary>Reads version 1.x settings, one value at a time so one bad value can't spoil the rest.</summary>
    AppSettings? ImportOld()
    {
        JsonObject? old;
        try
        {
            if (!File.Exists(OldFilePath)) return null;
            old = JsonNode.Parse(File.ReadAllText(OldFilePath)) as JsonObject;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (old is null) return null;
        var d = new AppSettings();
        string S(string key, string fallback) => old[key] is JsonValue v && v.TryGetValue(out string? s) ? s : fallback;
        bool B(string key, bool fallback) => old[key] is JsonValue v && v.TryGetValue(out bool b) ? b : fallback;
        double N(JsonNode? n, double fallback) => n is JsonValue v && v.TryGetValue(out double x) && double.IsFinite(x) ? x : fallback;
        WindowPlace? place = null;
        if (old["windowBounds"] is JsonObject w && N(w["width"], 0) >= 100 && N(w["height"], 0) >= 100)
            place = new WindowPlace(N(w["x"], 0), N(w["y"], 0), N(w["width"], 1400), N(w["height"], 900), w["maximized"] is JsonValue m && m.TryGetValue(out bool max) && max);
        string? key = OldKey.Read(Path.Combine(Folder, "Local State"), S("apiKeyEncrypted", ""));
        return new AppSettings
        {
            AiProvider = S("aiProvider", d.AiProvider),
            ClaudeModel = S("claudeModel", d.ClaudeModel),
            ClaudeEffort = S("claudeEffort", d.ClaudeEffort),
            LocalBaseUrl = S("localBaseUrl", d.LocalBaseUrl),
            LocalModel = S("localModel", d.LocalModel),
            SendCanvasImage = B("sendCanvasImage", d.SendCanvasImage),
            ConnectorEnabled = B("connectorEnabled", d.ConnectorEnabled),
            ImageGenUrl = S("imageGenUrl", d.ImageGenUrl),
            UndoSteps = (int)N(old["undoSteps"], d.UndoSteps),
            UndoMemoryMB = (int)N(old["undoMemoryMB"], d.UndoMemoryMB),
            AutosaveMinutes = (int)N(old["autosaveMinutes"], d.AutosaveMinutes),
            RecentFiles = old["recentFiles"] is JsonArray files ? [.. files.OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s : "")] : [],
            WindowBounds = place,
            ApiKeyEncrypted = key is null ? null : Protect(key),
        }.Tidy();
    }

    /// <summary>Changes settings and saves them. Returns false when the file could not be written.</summary>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        lock (gate)
        {
            Current = change(Current).Tidy();
            try
            {
                Directory.CreateDirectory(Folder);
                ImageFiles.WriteSafely(FilePath, JsonSerializer.SerializeToUtf8Bytes(Current, json));
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    // ---------- the Claude API key ----------

    static readonly byte[] purpose = Encoding.UTF8.GetBytes("Mnemosyne API key");

    static string? Protect(string key)
    {
        try
        {
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key), purpose, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public bool HasApiKey => GetApiKey() is not null;

    /// <summary>The key itself. Only the Claude connection may use it; never show or log it.</summary>
    public string? GetApiKey()
    {
        if (Current.ApiKeyEncrypted is not { Length: > 0 } saved) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved), purpose, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Saves a new key encrypted by Windows for this user, or removes it when empty.</summary>
    public bool SetApiKey(string? key)
    {
        key = key?.Trim();
        if (string.IsNullOrEmpty(key)) return Update(s => s with { ApiKeyEncrypted = null });
        return Protect(key) is { } safe && Update(s => s with { ApiKeyEncrypted = safe });
    }

    // ---------- recent files ----------

    public void Remember(string path) =>
        Update(s => s with { RecentFiles = [path, .. s.RecentFiles.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase))] });

    public IReadOnlyList<string> RecentFiles => Current.RecentFiles.Where(File.Exists).ToList();
}

/// <summary>Reads the API key saved by version 1.x, so it doesn't have to be typed again.</summary>
static class OldKey
{
    // Version 1.x stored "v10" + 12 bytes + encrypted key + 16 check bytes. The key to unlock it
    // sits in "Local State", itself locked by Windows for this user.
    public static string? Read(string localStateFile, string saved)
    {
        if (saved.Length == 0) return null;
        try
        {
            byte[] data = Convert.FromBase64String(saved);
            if (data.Length < 3 + 12 + 16 || !data.AsSpan(0, 3).SequenceEqual("v10"u8))
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
            var state = JsonNode.Parse(File.ReadAllText(localStateFile));
            byte[] locked = Convert.FromBase64String(state!["os_crypt"]!["encrypted_key"]!.GetValue<string>());
            byte[] key = ProtectedData.Unprotect(locked[5..], null, DataProtectionScope.CurrentUser);
            byte[] plain = new byte[data.Length - 31];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(data.AsSpan(3, 12), data.AsSpan(15, plain.Length), data.AsSpan(data.Length - 16), plain);
            string text = Encoding.UTF8.GetString(plain).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception e) when (e is FormatException or CryptographicException or IOException or JsonException or NullReferenceException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
