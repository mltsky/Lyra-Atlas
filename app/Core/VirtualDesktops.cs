using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace HtpcPlayer.Core;

/// <summary>
/// Windows' virtual desktops (Win+Tab), through the documented IVirtualDesktopManager: is a window on the desktop being
/// shown, and moving one of this app's windows to it. Used to keep the mini player on every desktop and for the
/// "bring it here" commands. Anything that fails (an older Windows, the shell restarting) answers "yes, it is here".
/// </summary>
public static class VirtualDesktops
{
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);
        [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
        [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManagerClass { }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private static IVirtualDesktopManager? manager;
    private static bool failed;

    private static IVirtualDesktopManager? Manager
    {
        get
        {
            if (manager != null || failed) return manager;
            try { manager = (IVirtualDesktopManager)new VirtualDesktopManagerClass(); }
            catch { failed = true; }
            return manager;
        }
    }

    /// <summary>False only when Windows says the window is on another desktop.</summary>
    public static bool IsOnCurrentDesktop(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || Manager is not { } m) return true;
        try { return m.IsWindowOnCurrentVirtualDesktop(hwnd, out bool on) != 0 || on; }
        catch { return true; }
    }

    /// <summary>The desktop being shown: the one of the window in front, or the one a new (invisible) window lands on.</summary>
    private static Guid? CurrentDesktop()
    {
        if (Manager is not { } m) return null;
        try
        {
            IntPtr front = GetForegroundWindow();
            if (front != IntPtr.Zero && m.GetWindowDesktopId(front, out Guid id) == 0 && id != Guid.Empty) return id;
        }
        catch { /* try the other way */ }
        Window probe = new()
        {
            Width = 1, Height = 1, Left = -32000, Top = -32000, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            ShowActivated = false, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, Opacity = 0,
        };
        try
        {
            probe.Show();
            IntPtr hwnd = new WindowInteropHelper(probe).Handle;
            return m.GetWindowDesktopId(hwnd, out Guid id) == 0 && id != Guid.Empty ? id : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            probe.Close();
        }
    }

    /// <summary>
    /// Moves one of this app's windows to the desktop being shown. When Windows cannot (or the window is hidden), hiding
    /// and showing it again does the same: a window that appears goes to the desktop in front.
    /// </summary>
    public static void BringHere(Window window, bool activate)
    {
        if (!window.IsVisible)
        {
            window.Show();
            return;
        }
        if (IsOnCurrentDesktop(window)) return;
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        bool moved = false;
        if (Manager is { } m && CurrentDesktop() is Guid here)
        {
            try { moved = m.MoveWindowToDesktop(hwnd, ref here) == 0; }
            catch { moved = false; }
        }
        if (!moved)
        {
            bool was = window.ShowActivated;
            window.ShowActivated = activate;
            window.Hide();
            window.Show();
            window.ShowActivated = was;
        }
    }
}
