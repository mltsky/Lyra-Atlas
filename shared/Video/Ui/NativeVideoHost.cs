using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace HtpcVideo.Ui;

/// <summary>
/// A child window inside the app's own window, for VLC to draw a disc's own menu into. Only there can VLC receive the mouse,
/// so the buttons of a DVD menu can be clicked like in Kodi or a DVD player. It is never a window of its own (no title bar,
/// nothing on the taskbar): it lives and moves with the player.
/// </summary>
public sealed class NativeVideoHost : HwndHost
{
    private const int SsBlackRect = 0x00000004, WsChild = 0x40000000, WsVisible = 0x10000000, WsClipChildren = 0x02000000, WsClipSiblings = 0x04000000;

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsChild(IntPtr parent, IntPtr child);

    public IntPtr Window { get; private set; }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        Window = CreateWindowEx(0, "static", "", SsBlackRect | WsChild | WsVisible | WsClipChildren | WsClipSiblings, 0, 0, 640, 360, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, Window);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
        Window = IntPtr.Zero;
    }

    /// <summary>
    /// A click on the disc menu gives the keyboard to VLC's window; the keys (and the app's shortcuts) must stay with the app.
    /// </summary>
    public void ReturnKeyboard(IntPtr appWindow)
    {
        if (Window == IntPtr.Zero || appWindow == IntPtr.Zero) return;
        IntPtr focus = GetFocus();
        if (focus == Window || (focus != IntPtr.Zero && IsChild(Window, focus))) SetFocus(appWindow);
    }
}
