using System.Text.Encodings.Web;
using System.Text.Json;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// A soundtrack's details kept in its album's folder, as files of their own (not in the songs' tags): soundtrack.json, and its
/// art beside it (soundtrack-cover.jpg, soundtrack-background.jpg, franchise-cover.jpg, franchise-background.jpg). The player
/// reads them back, and any other program can read or import them: the format is in docs/soundtrack-files.md.
/// </summary>
public static class SoundtrackFile
{
    public const string FileName = "soundtrack.json";
    public const string Format = "htpc-soundtrack/1";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static bool Exists(string folder) => folder.Length > 0 && File.Exists(Path.Combine(folder, FileName));

    /// <summary>What the folder's soundtrack.json says (null: no file, or one that can't be read).</summary>
    public static (SoundtrackInfoLookup.TitleInfo Title, SoundtrackInfoLookup.FranchiseInfo? Franchise)? Read(string folder)
    {
        if (string.IsNullOrEmpty(folder)) return null;
        try
        {
            string file = Path.Combine(folder, FileName);
            if (!File.Exists(file)) return null;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
            JsonElement root = doc.RootElement;
            string Art(JsonElement? e, string field) =>
                e?.Str(field) is { Length: > 0 } name && File.Exists(Path.Combine(folder, name)) ? Path.Combine(folder, name) : "";
            JsonElement? f = root.Obj("for");
            SoundtrackInfoLookup.TitleInfo title = new(f?.Str("title") ?? "", f?.Str("kind") ?? "", f?.Str("year") ?? "", root.Obj("franchise")?.Str("name") ?? "",
                f?.Str("description") ?? "", Art(f, "cover"), f?.Str("source") ?? "", f?.Str("studio") ?? "", Art(f, "background"), "", root.Bool("edited"), f?.Bool("standalone") ?? false);
            if (title.NoFranchise) title = title with { Franchise = "" };
            SoundtrackInfoLookup.FranchiseInfo? franchise = null;
            if (root.Obj("franchise") is JsonElement fr && (fr.Str("name") ?? "").Length > 0)
                franchise = new(fr.Str("name") ?? "", fr.Str("description") ?? "", fr.Str("since") ?? "", Art(fr, "cover"), fr.Str("source") ?? "", Art(fr, "background"));
            return (title, franchise);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("soundtrack.json (" + folder + "): " + ex.Message);
            return null;
        }
    }

    /// <summary>Writes the folder's soundtrack.json and copies the art beside it. False when the folder can't be written.</summary>
    public static bool Write(string folder, string album, SoundtrackInfoLookup.TitleInfo t, SoundtrackInfoLookup.FranchiseInfo? franchise)
    {
        if (folder.Length == 0 || !Directory.Exists(folder)) return false;
        try
        {
            Dictionary<string, object?> data = new()
            {
                ["format"] = Format,
                ["album"] = album,
                ["edited"] = t.Edited,
                ["for"] = new Dictionary<string, object?>
                {
                    ["title"] = t.Title, ["kind"] = t.Kind, ["year"] = t.Year, ["studio"] = t.Studio, ["description"] = t.Description,
                    ["cover"] = Copy(t.Cover, folder, "soundtrack-cover"), ["background"] = Copy(t.Background, folder, "soundtrack-background"), ["source"] = t.Source,
                    ["standalone"] = t.NoFranchise,
                },
            };
            string franchiseName = t.NoFranchise ? "" : franchise?.Name ?? t.Franchise;
            if (franchiseName.Length > 0)
                data["franchise"] = new Dictionary<string, object?>
                {
                    ["name"] = franchiseName,
                    ["since"] = franchise?.Year ?? "",
                    ["description"] = franchise?.Description ?? "",
                    ["cover"] = Copy(franchise?.Cover ?? "", folder, "franchise-cover"),
                    ["background"] = Copy(franchise?.Background ?? "", folder, "franchise-background"),
                    ["source"] = franchise?.Source ?? "",
                };
            File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(data, Pretty));
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("soundtrack.json (" + folder + "): " + ex.Message);
            return false;
        }
    }

    /// <summary>A picture copied into the folder under a fixed name (its file name there; "" when there is none).</summary>
    private static string Copy(string from, string folder, string name)
    {
        if (string.IsNullOrEmpty(from) || !File.Exists(from)) return "";
        string ext = Path.GetExtension(from).ToLowerInvariant() is { Length: > 0 } e ? e : ".jpg";
        string to = Path.Combine(folder, name + ext);
        // an older copy with another extension (soundtrack-cover.webp beside the new .jpg) goes
        foreach (string old in new[] { ".jpg", ".jpeg", ".png", ".webp" }.Where(e => e != ext).Select(e => Path.Combine(folder, name + e)))
            if (File.Exists(old)) { try { File.Delete(old); } catch { } }
        if (string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) return name + ext;
        if (!File.Exists(to) || new FileInfo(to).Length != new FileInfo(from).Length || File.GetLastWriteTimeUtc(from) > File.GetLastWriteTimeUtc(to)) File.Copy(from, to, overwrite: true);
        return name + ext;
    }
}
