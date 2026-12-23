using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mnemosyne.Core.Services;

/// <summary>Unsaved work from an earlier time that was never saved or thrown away.</summary>
public sealed record KeptWork(string Name, DateTimeOffset Time, string File);

/// <summary>
/// Copies of unsaved work, so a crash or power cut loses a minute at most.
/// The files have the same names and format as in version 1.x, so its last copy can still be restored.
/// </summary>
public sealed class Recovery(string folder)
{
    const int MostKept = 10;

    string Project => Path.Combine(folder, "recovery.mnem");

    static string InfoOf(string project) => Path.ChangeExtension(project, ".json");

    public void Save(byte[] project, string name)
    {
        Directory.CreateDirectory(folder);
        ImageFiles.WriteSafely(Project, project);
        var info = new JsonObject { ["name"] = name.Length > 200 ? name[..200] : name, ["time"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        ImageFiles.WriteSafely(InfoOf(Project), JsonSerializer.SerializeToUtf8Bytes(info));
    }

    /// <summary>
    /// Call this once at the start. A copy left by a crash gets a name of its own, so the
    /// copies of today's work can't overwrite it before you have decided about it.
    /// </summary>
    public void SetAside()
    {
        try
        {
            if (!File.Exists(Project)) return;
            string stamp = File.GetLastWriteTimeUtc(Project).ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
            Move(Project, Path.Combine(folder, $"recovery-kept-{stamp}.mnem"));
            foreach (var old in Kept().Skip(MostKept)) Remove(old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void Move(string from, string to)
    {
        if (File.Exists(InfoOf(from))) File.Move(InfoOf(from), InfoOf(to), true);
        File.Move(from, to, true);
    }

    /// <summary>Work that was kept and not dealt with yet, newest first.</summary>
    public IReadOnlyList<KeptWork> Kept()
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return Directory.GetFiles(folder, "recovery-kept-*.mnem").Select(Describe).OrderByDescending(k => k.Time).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    static KeptWork Describe(string file)
    {
        string name = "Untitled";
        var time = new DateTimeOffset(File.GetLastWriteTimeUtc(file));
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(InfoOf(file)));
            name = o?["name"]?.GetValue<string>() ?? name;
            if (o?["time"] is { } t) time = DateTimeOffset.FromUnixTimeMilliseconds((long)t.GetValue<double>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentOutOfRangeException) { }
        return new KeptWork(name, time, file);
    }

    /// <summary>The restored work is unsaved again, so its copy becomes the one that guards the current work.</summary>
    public void TakeBack(KeptWork k) => Move(k.File, Project);

    public void Remove(KeptWork k) => Delete(k.File);

    /// <summary>Removes the copy of the current work (it was saved or thrown away).</summary>
    public void Clear() => Delete(Project);

    static void Delete(string project)
    {
        foreach (var f in new[] { project, InfoOf(project) })
        {
            try
            {
                File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
