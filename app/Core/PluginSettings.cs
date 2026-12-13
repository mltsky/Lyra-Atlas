using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HtpcPlayer.Core;

/// <summary>
/// A plugin's own settings (its plugin.json lists them), one file a plugin in %AppData%\HtpcPlayer\plugin-settings. A
/// password is kept encrypted for this Windows user (DPAPI): another user, or another computer, can't read it.
/// </summary>
public static class PluginSettings
{
    private const string Protected = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Lyra plugin settings");
    private static readonly Dictionary<string, Dictionary<string, string>> cache = new(StringComparer.OrdinalIgnoreCase);

    private static string FileOf(string pluginId)
    {
        string safe = string.Concat(pluginId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
        return Path.Combine(AppConfig.DataDir, "plugin-settings", safe + ".json");
    }

    private static Dictionary<string, string> Stored(string pluginId)
    {
        if (cache.TryGetValue(pluginId, out Dictionary<string, string>? had)) return had;
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            string file = FileOf(pluginId);
            if (File.Exists(file))
                values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) is { } read
                    ? new Dictionary<string, string>(read, StringComparer.OrdinalIgnoreCase) : values;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("plugin settings " + pluginId + ": " + ex.Message);
        }
        cache[pluginId] = values;
        return values;
    }

    /// <summary>A setting's value (its default when it was never set; a password decrypted).</summary>
    public static string Get(PluginInfo plugin, string id)
    {
        PluginSetting? setting = plugin.Manifest.Settings.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (!Stored(plugin.Manifest.Id).TryGetValue(id, out string? value)) return setting?.Default ?? "";
        if (!value.StartsWith(Protected, StringComparison.Ordinal)) return value;
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(value[Protected.Length..]), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return "";   // (made by another Windows user, or on another computer: typed again)
        }
    }

    public static bool GetBool(PluginInfo plugin, string id) => Get(plugin, id).Trim().ToLowerInvariant() is "true" or "1" or "yes" or "on";

    public static int GetInt(PluginInfo plugin, string id, int fallback) => int.TryParse(Get(plugin, id).Trim(), out int n) ? n : fallback;

    /// <summary>Keeps a value (a number kept inside its limits; a password encrypted).</summary>
    public static void Set(PluginInfo plugin, string id, string value)
    {
        PluginSetting? setting = plugin.Manifest.Settings.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (setting?.Type == "number" && double.TryParse(value.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n))
            value = Math.Clamp(n, setting.Min, setting.Max).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (setting?.Type == "password" && value.Length > 0)
            value = Protected + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
        Dictionary<string, string> values = Stored(plugin.Manifest.Id);
        values[id] = value;
        try
        {
            string file = FileOf(plugin.Manifest.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            CrashLog.Mark("plugin settings " + plugin.Manifest.Id + ": " + ex.Message);
        }
    }

    /// <summary>Every setting it needs is filled in (a user name and password, say).</summary>
    public static bool Ready(PluginInfo plugin) =>
        plugin.Manifest.Settings.Where(s => s.Required).All(s => Get(plugin, s.Id).Trim().Length > 0);

    /// <summary>What the setting shows in a menu: the value, a password as dots, a switch as On / Off.</summary>
    public static string Display(PluginInfo plugin, PluginSetting setting, Localizer loc)
    {
        string value = Get(plugin, setting.Id);
        return setting.Type switch
        {
            "password" => value.Length == 0 ? loc["plugin.not_set"] : "••••••",
            "toggle" => loc[GetBool(plugin, setting.Id) ? "value.on" : "value.off"],
            "choice" => setting.Options.FirstOrDefault(o => o.Value.Equals(value, StringComparison.OrdinalIgnoreCase)) is { } option
                ? PluginService.Localized(option.Title, loc.Language, option.Value) : value,
            _ => value.Length == 0 ? loc["plugin.not_set"] : value,
        };
    }

    /// <summary>All of them, as the plugin's program gets them when it starts.</summary>
    public static Dictionary<string, string> All(PluginInfo plugin) =>
        plugin.Manifest.Settings.ToDictionary(s => s.Id, s => Get(plugin, s.Id), StringComparer.OrdinalIgnoreCase);

    /// <summary>Forgets them (the plugin was removed).</summary>
    public static void Forget(string pluginId)
    {
        cache.Remove(pluginId);
        try { File.Delete(FileOf(pluginId)); } catch { /* not there */ }
    }
}
