using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace HtpcPlayer.Core;

/// <summary>Atalho GLOBAL (vale mesmo com o player em segundo plano, por cima de um jogo): ex. "Ctrl+Alt+M".</summary>
public sealed class GlobalHotkey : IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int WmHotkey = 0x0312;
    private readonly int HotkeyId;

    /// <summary>(each shortcut its own id: two on the same window would take each other's place)</summary>
    public GlobalHotkey(int id = 0x4D49) => HotkeyId = id;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    private HwndSource? source;
    private IntPtr handle;

    public event Action? Pressed;

    /// <summary>"Ctrl+Alt+M", "Win+Shift+F9"... Precisa de pelo menos uma tecla (e, de preferência, um modificador).</summary>
    public static bool TryParse(string? combo, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(combo)) return false;

        string[] parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers |= ModControl; break;
                case "alt": modifiers |= ModAlt; break;
                case "shift": modifiers |= ModShift; break;
                case "win": case "windows": modifiers |= ModWin; break;
                default: return false;
            }
        }

        if (!Enum.TryParse(parts[^1], ignoreCase: true, out Key key) || key == Key.None) return false;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return false;
        virtualKey = (uint)vk;
        return true;
    }

    /// <summary>Registra (ou troca) o atalho. false se o texto é inválido ou outro programa já usa essa combinação.</summary>
    public bool Register(Window window, string combo)
    {
        Unregister();
        if (!TryParse(combo, out uint modifiers, out uint vk)) return false;

        handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;

        source = HwndSource.FromHwnd(handle);
        source?.AddHook(Hook);
        if (RegisterHotKey(handle, HotkeyId, modifiers | ModNoRepeat, vk)) return true;

        source?.RemoveHook(Hook);
        source = null;
        return false;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Unregister()
    {
        if (handle != IntPtr.Zero) UnregisterHotKey(handle, HotkeyId);
        source?.RemoveHook(Hook);
        source = null;
    }

    public void Dispose() => Unregister();
}
