using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Bandeja do sistema: "minimizar para a bandeja" e o programa continuando ativo quando o mini player é escondido.
public partial class MainWindow
{
    private TrayIcon? tray;

    private void EnsureTray()
    {
        if (appClosing) return;
        if (tray == null)
        {
            tray = new TrayIcon(AppMode.Movies ? AppMode.Name : loc["menu.title"]);
            // a click: the mode used last (the desktop window, or the TV window)
            tray.Clicked += () => Dispatcher.BeginInvoke(new Action(() => { if (preferDesktop) ShowDesktop(); else ShowMain(); }));
            tray.RightClicked += () => Dispatcher.BeginInvoke(new Action(ShowTrayMenu));
        }
        tray.Show();
    }

    /// <summary>Tira o ícone da bandeja quando não há mais necessidade dele (o player principal aparece e a opção está desligada).</summary>
    private void RemoveTrayIfUnneeded()
    {
        if (tray == null || config.MinimizeToTray) return;
        if (IsVisible && WindowState != WindowState.Minimized) tray.Hide();
    }

    private void InitTray()
    {
        StateChanged += (_, _) =>
        {
            if (config.MinimizeToTray && WindowState == WindowState.Minimized)
            {
                EnsureTray();
                Hide();
            }
        };
        IsVisibleChanged += (_, _) => RemoveTrayIfUnneeded();
        if (config.MinimizeToTray) EnsureTray();
    }

    private void ShowTrayMenu()
    {
        ContextMenu menu = new() { Placement = PlacementMode.MousePoint, StaysOpen = false };
        MenuItem Item(string text, Action run)
        {
            MenuItem item = new() { Header = text };
            item.Click += (_, _) => run();
            return item;
        }

        menu.Items.Add(Item(loc["tray.open_main"], ShowMain));
        menu.Items.Add(Item(loc["tray.open_mini"], () => ShowMini()));
        menu.Items.Add(Item(loc["tray.open_desktop"], ShowDesktop));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(loc["menu.exit"], () => ((IScreenHost)this).ExitApp()));

        if (tray != null && tray.Handle != IntPtr.Zero) TrayIcon.SetForegroundWindow(tray.Handle);   // para o menu fechar ao clicar fora
        menu.IsOpen = true;
    }

    void IScreenHost.HideMiniPlayer() => HideMini(allowReturn: false);
}
