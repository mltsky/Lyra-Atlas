using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HtpcPlayer.Core;

/// <summary>
/// Lyra's add-on packages (.lyraplugin, .lyraaddon) open with this Lyra: the installer registers them, and the app does
/// it again for itself when it starts (a copy run without the installer, or moved to another folder), for this Windows
/// user only (no administrator needed). Nothing is written when it's already right.
/// </summary>
public static class FileAssociations
{
    private const string ProgId = "Lyra.Addon";

    public static void EnsureAddonPackages()
    {
        if (AppMode.Movies) return;
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
            string command = "\"" + exe + "\" \"%1\"";
            bool changed = false;
            using RegistryKey classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            changed |= SetDefault(classes, ".lyraplugin", ProgId);
            changed |= SetDefault(classes, ".lyraaddon", ProgId);
            changed |= SetDefault(classes, ProgId, "Lyra add-on");
            changed |= SetDefault(classes, ProgId + @"\DefaultIcon", "\"" + exe + "\",0");
            changed |= SetDefault(classes, ProgId + @"\shell\open\command", command);
            if (changed)
            {
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);   // SHCNE_ASSOCCHANGED: Explorer shows the new icon
                CrashLog.Mark("add-on packages (.lyraplugin) open with " + exe);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("file associations: " + ex.Message);
        }
    }

    private static bool SetDefault(RegistryKey root, string path, string value)
    {
        using RegistryKey key = root.CreateSubKey(path);
        if (string.Equals(key.GetValue("") as string, value, StringComparison.Ordinal)) return false;
        key.SetValue("", value);
        return true;
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
