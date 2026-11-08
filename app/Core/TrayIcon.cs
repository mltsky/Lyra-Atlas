using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace HtpcPlayer.Core;

/// <summary>
/// Ícone na bandeja do sistema (área de notificação), feito direto com a API do Windows (sem Windows Forms).
/// O ícone é o do próprio executável. Clique esquerdo = <see cref="Clicked"/>; clique direito = <see cref="RightClicked"/>.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WmApp = 0x8000;
    private const int WmTray = WmApp + 1;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;
    private const uint NimAdd = 0, NimDelete = 2;
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4;
    private static readonly IntPtr HwndMessage = new(-3);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr ExtractIconW(IntPtr instance, string file, uint index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);

    private readonly string tip;
    private HwndSource? source;
    private IntPtr icon;
    private bool added;

    public event Action? Clicked;
    public event Action? RightClicked;

    public IntPtr Handle => source?.Handle ?? IntPtr.Zero;
    public bool IsShown => added;

    public TrayIcon(string tip)
    {
        this.tip = tip.Length > 120 ? tip[..120] : tip;
    }

    public void Show()
    {
        if (added) return;
        try
        {
            source ??= new HwndSource(new HwndSourceParameters("HtpcTray") { ParentWindow = HwndMessage, Width = 0, Height = 0, WindowStyle = 0 });
            source.AddHook(WndProc);

            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) icon = ExtractIconW(IntPtr.Zero, exe, 0);

            NotifyIconData data = Build();
            added = Shell_NotifyIconW(NimAdd, ref data);
        }
        catch (Exception ex)
        {
            CrashLog.Write("bandeja: ícone", ex);
        }
    }

    public void Hide()
    {
        if (!added) return;
        try
        {
            NotifyIconData data = Build();
            Shell_NotifyIconW(NimDelete, ref data);
        }
        catch { }
        added = false;
    }

    private NotifyIconData Build() => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = source?.Handle ?? IntPtr.Zero,
        uID = 1,
        uFlags = NifMessage | NifIcon | NifTip,
        uCallbackMessage = WmTray,
        hIcon = icon,
        szTip = tip,
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmTray)
        {
            int mouse = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouse == WmLButtonUp) Clicked?.Invoke();
            else if (mouse == WmRButtonUp) RightClicked?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Hide();
        if (icon != IntPtr.Zero)
        {
            DestroyIcon(icon);
            icon = IntPtr.Zero;
        }
        source?.Dispose();
        source = null;
    }
}
