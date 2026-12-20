using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Suporte ao mouse: selecionar passando o mouse, botão direito (opções / valor anterior / voltar), botão "voltar" do mouse,
// botão de voltar/menu na tela, arrastar a barra de progresso e o volume, ponteiro que some quando parado.
public partial class MainWindow
{
    private const long NavIdleMs = 2500;
    private long lastMouseTick = long.MinValue / 2;
    private bool navShown;
    private bool draggingProgress, draggingVolume;
    private long lastDragSend;
    private DispatcherTimer? mouseTimer;

    private void InitMouse()
    {
        ApplyMouseOptions();

        PreviewMouseDown += OnMouseButtonDown;
        PreviewMouseRightButtonUp += OnRightClick;
        PreviewMouseMove += (_, e) =>
        {
            if (!MouseNav.Moved(e)) return;
            lastMouseTick = Environment.TickCount64;
            if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
            UpdateNavButton();
        };

        MouseNavButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Dispatch(InputAction.Back);
            UpdateNavButton();
        };

        // arrastar a barra de progresso e o volume (antes só o clique funcionava)
        ProgressHost.MouseLeftButtonDown += (_, _) => { draggingProgress = true; ProgressHost.CaptureMouse(); };
        ProgressHost.MouseMove += (_, e) =>
        {
            if (draggingProgress && e.LeftButton == MouseButtonState.Pressed && Environment.TickCount64 - lastDragSend > 90)
            {
                lastDragSend = Environment.TickCount64;
                OnProgressClick(ProgressHost, e);
            }
        };
        ProgressHost.MouseLeftButtonUp += (_, e) =>
        {
            if (!draggingProgress) return;
            draggingProgress = false;
            ProgressHost.ReleaseMouseCapture();
            OnProgressClick(ProgressHost, e);
        };
        VolumeTrackHost.MouseLeftButtonDown += (_, _) => { draggingVolume = true; VolumeTrackHost.CaptureMouse(); };
        VolumeTrackHost.MouseMove += (_, e) =>
        {
            if (draggingVolume && e.LeftButton == MouseButtonState.Pressed && Environment.TickCount64 - lastDragSend > 70)
            {
                lastDragSend = Environment.TickCount64;
                OnVolumeClick(VolumeTrackHost, e);
            }
        };
        VolumeTrackHost.MouseLeftButtonUp += (_, e) =>
        {
            if (!draggingVolume) return;
            draggingVolume = false;
            VolumeTrackHost.ReleaseMouseCapture();
            OnVolumeClick(VolumeTrackHost, e);
        };

        // clicar numa linha da letra com tempos pula para ela
        LyricsPanel.LineClicked += index =>
        {
            if (lyrics is { IsSynced: true } doc && index >= 0 && index < doc.Lines.Count)
                SeekTo(doc.Lines[index].TimeMs);
        };

        // imagem da galeria aberta: clicar fecha
        GalleryPreview.Cursor = Cursors.Hand;
        GalleryPreview.MouseLeftButtonUp += (_, _) => { if (galleryPreview) CloseGalleryPreview(); };

        mouseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        mouseTimer.Tick += (_, _) => MouseTick();
        mouseTimer.Start();
    }

    /// <summary>Aplica as opções do mouse (seleção ao passar, botão na tela, esconder o ponteiro).</summary>
    private void ApplyMouseOptions()
    {
        MouseNav.HoverSelect = config.MouseHoverSelect;
        if (!config.MouseHideIdle && Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;
        UpdateNavButton();
    }

    private void MouseTick()
    {
        bool idle = Environment.TickCount64 - lastMouseTick > NavIdleMs && !MouseNavButton.IsMouseOver;

        // (the pointer is hidden for the whole app: never while the desktop window is shown, it's used there)
        bool tvInFront = IsActive && IsVisible && !DesktopVisible;
        if (config.MouseHideIdle && idle && tvInFront && !MiniFocused && lastMouseTick > long.MinValue / 4)
        {
            if (Mouse.OverrideCursor == null) Mouse.OverrideCursor = Cursors.None;
        }
        else if (Mouse.OverrideCursor != null && (!tvInFront || !idle || !config.MouseHideIdle))
        {
            Mouse.OverrideCursor = null;
        }

        UpdateNavButton();
    }

    /// <summary>O que o botão da tela faz agora: "back" (voltar), "menu" (abre o menu, no Tocando agora) ou null (escondido).</summary>
    private string? NavButtonMode()
    {
        if (!config.MouseNavButton || splashActive || MiniFocused || VideoInFront) return null;
        bool nowPlayingRoot = page == ScreenId.NowPlaying && !queuePanelOpen && !bioOpen && !InfoOpen && !ratePopupOpen
            && !menuPopup.IsOpen && !textEntry.IsOpen && !imagePicker.IsOpen && !(returnToLibrary && config.BackToLibrary);
        return nowPlayingRoot ? "menu" : "back";
    }

    private void UpdateNavButton()
    {
        string? mode = NavButtonMode();
        bool recent = Environment.TickCount64 - lastMouseTick <= NavIdleMs || MouseNavButton.IsMouseOver;
        bool show = mode != null && recent && IsActive;

        if (mode != null)
        {
            MouseNavIcon.Text = mode == "menu" ? "☰" : "‹";
            MouseNavIcon.FontSize = mode == "menu" ? 18 : 24;
            MouseNavIcon.Margin = mode == "menu" ? new Thickness(0, 0, 8, 0) : new Thickness(0, -4, 8, 0);
            MouseNavText.Text = loc[mode == "menu" ? "mouse.menu" : "mouse.back"];
        }

        if (show == navShown) return;
        navShown = show;
        if (show)
        {
            MouseNavButton.Visibility = Visibility.Visible;
            MouseNavButton.IsHitTestVisible = true;
            MouseNavButton.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Motion.TvMs(160)));
        }
        else
        {
            MouseNavButton.IsHitTestVisible = false;
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(260));
            fade.Completed += (_, _) => { if (!navShown) MouseNavButton.Visibility = Visibility.Collapsed; };
            MouseNavButton.BeginAnimation(OpacityProperty, fade);
        }
    }

    /// <summary>Botão "voltar" do mouse (o lateral): volta, como o botão B / Esc.</summary>
    private void OnMouseButtonDown(object sender, MouseButtonEventArgs e)
    {
        lastMouseTick = Environment.TickCount64;
        if (Mouse.OverrideCursor != null) Mouse.OverrideCursor = null;

        if (splashActive)
        {
            HideSplash();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.XButton1 && capture == null)
        {
            Dispatch(InputAction.Back);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Botão direito: sobre um item de lista abre as opções dele; sobre uma opção das configurações volta ao valor anterior;
    /// nas galerias/filas laterais age no item; em qualquer outro lugar (ou com um menu aberto) volta.
    /// </summary>
    private void OnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (splashActive || capture != null || e.Handled) return;
        DependencyObject? src = e.OriginalSource as DependencyObject;
        e.Handled = true;
        lastMouseTick = Environment.TickCount64;

        if (VideoInFront)
        {
            Dispatch(InputAction.Back);
            return;
        }

        if (textEntry.IsOpen || ratePopupOpen || imagePicker.IsOpen || menuPopup.IsOpen)
        {
            Dispatch(InputAction.Back);
            return;
        }

        if (page == ScreenId.Settings)
        {
            if (categories.Count > 0)
            {
                SettingCategory category = subCategory ?? categories[categoryIndex];
                List<FrameworkElement> hosts = category.Rows.Select(r => (FrameworkElement)r.Host).ToList();
                int i = MouseNav.IndexOfHost(src, hosts);
                if (i >= 0 && !category.Rows[i].IsHeader && category.Rows[i].Change != null)
                {
                    category.Selected = i;
                    inOptions = true;
                    category.Rows[i].Change!(-1);
                    RefreshSettings();
                    return;
                }
            }
            Dispatch(InputAction.Back);
            return;
        }

        if (page == ScreenId.NowPlaying)
        {
            if (InfoOpen && infoMode == InfoMode.Gallery && !galleryPreview)
            {
                int i = MouseNav.IndexOfHost(src, galleryFrames);
                if (i >= 0)
                {
                    galleryCursor = i;
                    StyleGallery();
                    Dispatch(InputAction.TrackOptions);   // bane / libera a imagem
                    return;
                }
            }
            else if (queuePanelOpen && !sideGrabbing && !InfoOpen)
            {
                int i = MouseNav.IndexOfHost(src, sideRows);
                if (i >= 0)
                {
                    sideCursor = i;
                    RenderQueuePanel(reveal: false);
                    Dispatch(InputAction.TrackOptions);
                    return;
                }
            }
            // botão direito na capa ou no título: opções da faixa que está tocando
            if (!queuePanelOpen && !bioOpen && !InfoOpen && (MouseNav.IsWithin(src, CoverFrame) || MouseNav.IsWithin(src, TitleText)))
            {
                Dispatch(InputAction.Options);
                return;
            }
            Dispatch(InputAction.Back);
            return;
        }

        if (MouseNav.FindGridItem(src, out VirtualGrid? grid, out int index) && grid != null && grid.HoverEnabled)
        {
            if (grid.CursorIndex != index) grid.SetCursor(index, scroll: false);
            Dispatch(InputAction.TrackOptions);
            return;
        }
        // the video library: its own options, not a step back (a right click on a poster is the poster's own)
        if (page == ScreenId.Videos)
        {
            videosScreen.Library.ViewOptions();
            return;
        }
        Dispatch(InputAction.Back);
    }

    /// <summary>Mouse no mini player: botão lateral e botão direito (opções do item sob o ponteiro, ou voltar).</summary>
    private void HookMiniMouse(MiniWindow window)
    {
        window.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.XButton1) return;
            DispatchMini(InputAction.Back);
            e.Handled = true;
        };
        window.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            MiniPanel panel = window.Panel;
            if (!panel.Popup.IsOpen && !panel.Entry.IsOpen
                && MouseNav.FindGridItem(e.OriginalSource as DependencyObject, out VirtualGrid? grid, out int index) && grid != null && grid.HoverEnabled)
            {
                if (grid.CursorIndex != index) grid.SetCursor(index, scroll: false);
                DispatchMini(InputAction.TrackOptions);
                return;
            }
            DispatchMini(InputAction.Back);
        };
    }
}
