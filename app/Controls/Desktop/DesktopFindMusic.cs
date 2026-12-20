using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Find music (a music source plugin's window: Soulseek...). A search lists the albums people have, best first (a free
/// slot, a short queue, speed), with their quality; a click shows the files, Download takes the album (its songs, covers
/// and booklets), and finished albums go to the new-music folder's review. The Downloads tab follows them. The first time,
/// it asks whether the plugin may run its program, then for its settings (user name, password...).
/// </summary>
public sealed class DesktopFindMusic : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 920 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly Grid content = new() { Margin = new Thickness(26, 20, 24, 18) };
    private readonly StackPanel top = new();
    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly StackPanel list = new();
    private readonly StackPanel bottom = new() { Margin = new Thickness(0, 10, 0, 0) };

    private MusicSource? source;
    private string view = "results";            // results | downloads | uploads | settings | allow
    private bool losslessOnly, freeOnly;
    private int shown = 60;                     // results drawn (more on request)
    private readonly HashSet<string> opened = new();   // the folders whose files are shown
    private TextBox? searchBox;
    private readonly Dictionary<string, Func<string>> settingEdits = new(StringComparer.OrdinalIgnoreCase);

    public DesktopFindMusic(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;            // (Esc closes it, wherever the click was)
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Close();
        };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        scroll.Content = list;
        SetRow(scroll, 1);
        SetRow(bottom, 2);
        content.Children.Add(top);
        floating = DeskFloat.Make(this, card, host.Config, "find");
        floating.DragBy(top);
        content.Children.Add(scroll);
        content.Children.Add(bottom);
        cardBody.Children.Add(content);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => card.Height = Math.Max(420, ActualHeight * 0.88);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (view == "settings" && source != null && PluginSettings.Ready(source.Plugin)) { view = "results"; Build(); }
            else Close();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>It's open on this source (its program isn't stopped meanwhile).</summary>
    public bool Shows(MusicSource s) => IsOpen && ReferenceEquals(source, s);

    private string L(string key) => host.Loc[key];

    public void Open(MusicSource s, string query, DesktopLook current)
    {
        look = current;
        if (!ReferenceEquals(source, s))
        {
            if (source != null) source.Changed -= OnChanged;
            source = s;
            source.Changed += OnChanged;
            opened.Clear();
        }
        s.Touch();
        view = !host.SourceAllowed(s.Plugin) ? "allow" : !PluginSettings.Ready(s.Plugin) ? "settings" : view is "allow" or "settings" ? "results" : view;
        if (view is "results" or "downloads" or "uploads")
        {
            if (!s.Running) host.ConnectSource(s);
            if (query.Trim().Length > 0)
            {
                view = "results";
                shown = 60;
                opened.Clear();
                s.Search(query);
            }
        }
        Build();
        if (!IsOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 18);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        }
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (searchBox != null && view == "results") { searchBox.Focus(); searchBox.SelectAll(); }
            else Focus();
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    public void Close()
    {
        if (!IsOpen) return;
        source?.Touch();
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05) Visibility = Visibility.Collapsed;
        };
        card.BeginAnimation(OpacityProperty, away);
    }

    /// <summary>Drawn again (a download moved, ...).</summary>
    public void Refresh()
    {
        if (IsOpen) OnChanged();
    }

    private void OnChanged()
    {
        if (!IsOpen) return;
        // (only the list and the status move: the search box keeps what's being typed)
        double offset = scroll.VerticalOffset;
        PaintStatus();
        if (view is "results" or "downloads" or "uploads")
        {
            PaintTabs();
            PaintList();
            scroll.ScrollToVerticalOffset(offset);
        }
        PaintFoot();
    }

    // ================================================================ drawing

    private TextBlock? statusText;
    private Border? statusDot;
    private WrapPanel? tabs;

    private void Build()
    {
        if (source == null) return;
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);

        // ---- the heading: its name, how it is, its settings and close
        top.Children.Clear();
        DockPanel head = new();
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        if (view is not ("allow" or "settings"))
        {
            DeskButton gear = new("settings", 14, look.SecondaryBrush, tooltip: L("plugin.settings"));
            gear.Click += () => { view = "settings"; Build(); };
            DockPanel.SetDock(gear, Dock.Right);
            head.Children.Add(gear);
        }
        StackPanel title = new() { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = L("source.window_title"), FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center });
        title.Children.Add(new TextBlock { Text = "  ·  " + source.Plugin.Manifest.Name, FontSize = 19, FontFamily = look.TitleFont, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(title);
        top.Children.Add(head);
        StackPanel status = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 10) };
        statusDot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 1, 8, 0) };
        statusText = new TextBlock { FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        status.Children.Add(statusDot);
        status.Children.Add(statusText);
        top.Children.Add(status);
        PaintStatus();

        searchBox = null;
        tabs = null;
        list.Children.Clear();
        switch (view)
        {
            case "allow":
                BuildAllow();
                break;
            case "settings":
                BuildSettings();
                break;
            default:
                BuildSearch();
                PaintList();
                break;
        }
        PaintFoot();
    }

    private void PaintStatus()
    {
        if (source == null || statusText == null || statusDot == null) return;
        (string text, Color color) = source.State switch
        {
            "online" => (host.Loc.Format("source.state_online", source.UserName), Color.FromRgb(0x4C, 0xC2, 0x7A)),
            "connecting" or "starting" => (L("source.state_connecting"), Color.FromRgb(0xE3, 0xB3, 0x41)),
            "failed" => (L("source.state_failed") + (source.StatusMessage.Length > 0 ? ": " + source.StatusMessage : ""), Color.FromRgb(0xE0, 0x5A, 0x5A)),
            _ => (L("source.state_off"), Color.FromRgb(0x88, 0x88, 0x90)),
        };
        statusText.Text = text;
        statusDot.Background = new SolidColorBrush(color);
    }

    // ---- may it run?

    private void BuildAllow()
    {
        PluginInfo plugin = source!.Plugin;
        list.Children.Add(new TextBlock
        {
            Text = host.Loc.Format("source.allow_explain", plugin.Manifest.Name), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6),
        });
        if (plugin.Manifest.Description.Length > 0)
            list.Children.Add(new TextBlock { Text = plugin.Manifest.Description, FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        list.Children.Add(new TextBlock
        {
            Text = host.Loc.Format("source.allow_from", plugin.Manifest.Author.Length > 0 ? plugin.Manifest.Author : "?", plugin.Manifest.Version),
            FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 0, 0, 14),
        });
        WrapPanel buttons = new();
        buttons.Children.Add(Button(L("source.allow_button"), () =>
        {
            host.AllowSource(plugin);
            view = PluginSettings.Ready(plugin) ? "results" : "settings";
            if (view == "results") host.ConnectSource(source!);
            Build();
        }, main: true));
        buttons.Children.Add(Button(L("tags.cancel"), Close));
        list.Children.Add(buttons);
    }

    // ---- its settings (as its plugin.json lists them)

    private void BuildSettings()
    {
        PluginInfo plugin = source!.Plugin;
        settingEdits.Clear();
        list.Children.Add(Heading(host.Loc.Format("plugin.settings_of", plugin.Manifest.Name)));
        foreach (PluginSetting setting in plugin.Manifest.Settings)
        {
            DockPanel row = new() { Margin = new Thickness(0, 4, 0, 10) };
            StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            words.Children.Add(new TextBlock { Text = PluginService.Localized(setting.Title, host.Loc.Language, setting.Id), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush });
            string help = PluginService.Localized(setting.Help, host.Loc.Language, "");
            if (help.Length > 0)
                words.Children.Add(new TextBlock { Text = help, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            FrameworkElement edit;
            string id = setting.Id;
            switch (setting.Type)
            {
                case "toggle":
                {
                    bool on = PluginSettings.GetBool(plugin, id);
                    edit = Switch(() => on, v => on = v);
                    settingEdits[id] = () => on ? "true" : "false";
                    break;
                }
                case "password":
                {
                    PasswordBox box = new()
                    {
                        Width = 240, FontSize = 13.5, Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5), Password = PluginSettings.Get(plugin, id),
                    };
                    edit = new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, Background = look.HoverBrush, VerticalAlignment = VerticalAlignment.Center };
                    settingEdits[id] = () => box.Password;
                    break;
                }
                case "folder":
                {
                    // a folder: Windows' folder picker (or typed)
                    TextBox box = Box(PluginSettings.Get(plugin, id), 260);
                    Border browse = Button(L("source.browse"), () =>
                    {
                        Microsoft.Win32.OpenFolderDialog pick = new();
                        if (System.IO.Directory.Exists(box.Text.Trim())) pick.InitialDirectory = box.Text.Trim();
                        if (pick.ShowDialog(Window.GetWindow(this)) == true) box.Text = pick.FolderName;
                    });
                    browse.Margin = new Thickness(6, 0, 0, 0);
                    StackPanel both = new() { Orientation = Orientation.Horizontal };
                    both.Children.Add(Wrap(box));
                    both.Children.Add(browse);
                    edit = both;
                    settingEdits[id] = () => box.Text.Trim();
                    break;
                }
                default:
                {
                    TextBox box = Box(PluginSettings.Get(plugin, id), setting.Type == "number" ? 110 : 240);
                    edit = Wrap(box);
                    settingEdits[id] = () => box.Text.Trim();
                    break;
                }
            }
            edit.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(edit, Dock.Right);
            row.Children.Add(edit);
            row.Children.Add(words);
            list.Children.Add(row);
        }
        WrapPanel buttons = new() { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Button(L("source.save_connect"), () =>
        {
            foreach ((string id, Func<string> value) in settingEdits)
            {
                string now = value();
                if (now != PluginSettings.Get(plugin, id)) host.SetSourceSetting(plugin, id, now);
            }
            if (!PluginSettings.Ready(plugin))
            {
                host.ShowToast(L("source.fill_in"));
                return;
            }
            view = "results";
            if (!source!.Running) host.ConnectSource(source);
            Build();
        }, main: true));
        if (PluginSettings.Ready(plugin)) buttons.Children.Add(Button(L("tags.cancel"), () => { view = "results"; Build(); }));
        list.Children.Add(buttons);
        string? website = plugin.Manifest.Homepage.Length > 0 ? plugin.Manifest.Homepage : null;
        if (website != null)
        {
            TextBlock link = new() { Text = website, FontSize = 12, FontFamily = look.Font, Foreground = look.AccentBrush, Cursor = Cursors.Hand, Margin = new Thickness(0, 14, 0, 0) };
            link.MouseLeftButtonUp += (_, _) => { try { PluginService.OpenInBrowser(website); } catch { /* not a web address */ } };
            list.Children.Add(link);
        }
    }

    // ---- the search, its results and the downloads

    private void BuildSearch()
    {
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 8) };
        Border go = Button(L("source.search_button"), RunSearch, main: true);
        DockPanel.SetDock(go, Dock.Right);
        row.Children.Add(go);
        searchBox = Box(source!.Query, 300);
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            RunSearch();
        };
        Border wrapped = Wrap(searchBox);
        wrapped.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(wrapped);
        top.Children.Add(row);
        tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(tabs);
        PaintTabs();
    }

    private void RunSearch()
    {
        string query = searchBox?.Text.Trim() ?? "";
        if (query.Length == 0 || source == null) return;
        if (!source.Running) host.ConnectSource(source);
        view = "results";
        shown = 60;
        opened.Clear();
        source.Search(query);
        PaintTabs();
        PaintList();
        scroll.ScrollToTop();
    }

    private void PaintTabs()
    {
        if (tabs == null || source == null) return;
        tabs.Children.Clear();
        string results = source.Searching ? host.Loc.Format("source.tab_results_live", source.Results.Count) : host.Loc.Format("source.tab_results", source.Results.Count);
        tabs.Children.Add(Chip(results, view == "results", () => { view = "results"; PaintTabs(); PaintList(); scroll.ScrollToTop(); }));
        int active = source.Downloads.Count(d => d.Active);
        tabs.Children.Add(Chip(active > 0 ? host.Loc.Format("source.tab_downloads_active", active) : host.Loc.Format("source.tab_downloads", source.Downloads.Count),
            view == "downloads", () => { view = "downloads"; PaintTabs(); PaintList(); scroll.ScrollToTop(); }));
        if (source.Plugin.CanShare)
        {
            int sending = source.Uploads.Count(u => u.Active);
            tabs.Children.Add(Chip(sending > 0 ? host.Loc.Format("source.tab_uploads_active", sending) : host.Loc.Format("source.tab_uploads", source.Uploads.Count),
                view == "uploads", () => { view = "uploads"; PaintTabs(); PaintList(); scroll.ScrollToTop(); }));
        }
        if (view == "results")
        {
            tabs.Children.Add(new Border { Width = 14 });
            tabs.Children.Add(Chip(L("source.only_lossless"), losslessOnly, () => { losslessOnly = !losslessOnly; PaintTabs(); PaintList(); }));
            tabs.Children.Add(Chip(L("source.only_free"), freeOnly, () => { freeOnly = !freeOnly; PaintTabs(); PaintList(); }));
        }
    }

    private void PaintList()
    {
        if (source == null || view is "allow" or "settings") return;
        list.Children.Clear();
        if (view == "downloads")
        {
            if (source.Downloads.Count == 0) list.Children.Add(Dim(L("source.no_downloads")));
            foreach (SourceDownload d in source.Downloads) list.Children.Add(DownloadRow(d));
            return;
        }
        if (view == "uploads")
        {
            PaintUploads();
            return;
        }
        List<SourceFolder> all = source.Results
            .Where(f => (!losslessOnly || f.Lossless) && (!freeOnly || f.FreeSlot))
            .OrderByDescending(f => f.Rank).ThenBy(f => f.Order).ToList();
        if (all.Count == 0)
        {
            list.Children.Add(Dim(source.Searching ? host.Loc.Format("source.searching", source.Query)
                : source.Query.Length == 0 ? L("source.start_hint") : L("source.nothing")));
            return;
        }
        foreach (SourceFolder f in all.Take(shown)) list.Children.Add(ResultRow(f));
        if (all.Count > shown)
        {
            Border more = Button(host.Loc.Format("source.show_more", all.Count - shown), () =>
            {
                shown += 60;
                PaintList();
            });
            more.HorizontalAlignment = HorizontalAlignment.Left;
            list.Children.Add(more);
        }
    }

    private FrameworkElement ResultRow(SourceFolder f)
    {
        Border box = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 4),
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        box.MouseEnter += (_, _) => box.Background = look.HoverBrush;
        box.MouseLeave += (_, _) => box.Background = opened.Contains(f.Key) ? look.HoverBrush : Brushes.Transparent;
        if (opened.Contains(f.Key)) box.Background = look.HoverBrush;
        StackPanel all = new();
        DockPanel row = new();
        SourceDownload? taken = source!.Downloads.FirstOrDefault(d => d.Folder.Key == f.Key && d.State is not ("cancelled" or "failed"));
        FrameworkElement action = taken != null
            ? new TextBlock { Text = host.DownloadState(taken), FontSize = 12.5, FontFamily = look.Font, Foreground = look.AccentBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) }
            : Button(L("source.download"), () =>
            {
                // the songs unticked in the open folder are left out
                HashSet<string>? only = unticked.Count == 0 ? null
                    : f.Files.Where(x => x.Wanted && !unticked.Contains(x.Name)).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
                source.Download(f, only);
                host.ShowToast(host.Loc.Format("source.download_started", f.Name));
                PaintTabs();
                PaintList();
            }, main: true);
        action.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        StackPanel words = new();
        StackPanel line1 = new() { Orientation = Orientation.Horizontal };
        line1.Children.Add(new TextBlock { Text = f.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 470 });
        if (f.Parent.Length > 0)
            line1.Children.Add(new TextBlock { Text = "  " + f.Parent, FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 });
        words.Children.Add(line1);
        WrapPanel line2 = new() { Margin = new Thickness(0, 4, 0, 0) };
        if (f.Quality.Length > 0) line2.Children.Add(QualityTag(f.Quality, f.Lossless));
        string details = string.Join("  ·  ", new[]
        {
            host.Loc.Format("source.songs", f.AudioCount),
            MusicSource.FormatSize(f.Size),
            f.User,
            f.FreeSlot ? L("source.free_slot") : host.Loc.Format("source.queue_short", f.Queue),
            f.Speed > 0 ? MusicSource.FormatSize(f.Speed) + "/s" : "",
        }.Where(x => x.Length > 0));
        line2.Children.Add(new TextBlock { Text = details, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center });
        words.Children.Add(line2);
        row.Children.Add(words);
        all.Children.Add(row);
        if (opened.Contains(f.Key))
        {
            StackPanel files = new() { Margin = new Thickness(4, 8, 0, 2) };
            foreach (SourceFile file in f.Files.Where(x => x.Wanted).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                DockPanel fileRow = new() { Margin = new Thickness(0, 1, 0, 1) };
                string quality = file.IsAudio
                    ? string.Join(" · ", new[]
                    {
                        file.Seconds > 0 ? TimeSpan.FromSeconds(file.Seconds).ToString(file.Seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : "",
                        file.BitRate > 0 ? file.BitRate + " kbps" : "",
                        file.BitDepth > 0 && file.SampleRate > 0 ? $"{file.BitDepth}/{MusicSource.Khz(file.SampleRate)}" : "",
                        MusicSource.FormatSize(file.Size),
                    }.Where(x => x.Length > 0))
                    : MusicSource.FormatSize(file.Size);
                TextBlock right = new() { Text = quality, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(12, 0, 0, 0) };
                DockPanel.SetDock(right, Dock.Right);
                fileRow.Children.Add(right);
                // each file ticked: a click unticks it, and it isn't downloaded
                SourceFile which = file;
                bool on = !unticked.Contains(which.Name);
                TextBlock tick = new()
                {
                    Text = on ? "✓" : "○", FontSize = 12.5, FontFamily = look.Font, Width = 18,
                    Foreground = on ? look.AccentBrush : look.DimBrush, VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(tick, Dock.Left);
                fileRow.Children.Add(tick);
                fileRow.Background = Brushes.Transparent;
                fileRow.Cursor = Cursors.Hand;
                fileRow.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (!unticked.Remove(which.Name)) unticked.Add(which.Name);
                    double where = scroll.VerticalOffset;
                    PaintList();
                    scroll.ScrollToVerticalOffset(where);
                };
                fileRow.Children.Add(new TextBlock { Text = file.FileName, FontSize = 12.5, FontFamily = look.Font, Foreground = file.IsAudio ? look.SecondaryBrush : look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                files.Children.Add(fileRow);
            }
            all.Children.Add(files);
        }
        box.Child = all;
        box.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!opened.Remove(f.Key)) opened.Add(f.Key);
            double offset = scroll.VerticalOffset;
            PaintList();
            scroll.ScrollToVerticalOffset(offset);
        };
        return box;
    }

    /// <summary>The files unticked in the open folders (by their full name): left out of the download.</summary>
    private readonly HashSet<string> unticked = new(StringComparer.Ordinal);

    // ---- uploads: what is being sent to others, the history, and who may not download

    private void PaintUploads()
    {
        if (source == null) return;
        List<SourceUpload> going = source.Uploads.Where(u => u.Active).ToList(), past = source.Uploads.Where(u => !u.Active).ToList();
        if (going.Count == 0 && past.Count == 0 && source.Banned.Count == 0) list.Children.Add(Dim(L("source.no_uploads")));
        foreach (SourceUpload u in going) list.Children.Add(UploadRow(u));
        if (source.Banned.Count > 0)
        {
            list.Children.Add(Heading(L("source.banned_title")));
            WrapPanel people = new() { Margin = new Thickness(0, 2, 0, 10) };
            foreach (string name in source.Banned.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
                people.Children.Add(Chip(name + "  ✕", false, () => { source.Unban(name); host.ShowToast(host.Loc.Format("source.unbanned_toast", name)); PaintList(); }));
            list.Children.Add(people);
        }
        if (past.Count > 0)
        {
            DockPanel head = new() { Margin = new Thickness(0, 6, 0, 4) };
            Border clear = Button(L("source.clear_history"), () => { source.ClearUploadHistory(); PaintList(); });
            DockPanel.SetDock(clear, Dock.Right);
            head.Children.Add(clear);
            head.Children.Add(Heading(L("source.upload_history")));
            list.Children.Add(head);
            foreach (SourceUpload u in past) list.Children.Add(UploadRow(u));
        }
    }

    private string UploadState(SourceUpload u) => u.State switch
    {
        "queued" => L("source.upload_queued"),
        "sending" => host.Loc.Format("source.upload_sending", (int)(u.Fraction * 100)),
        "done" => L("source.upload_done"),
        "cancelled" => L("source.upload_cancelled"),
        _ => L("source.upload_failed"),
    };

    private FrameworkElement UploadRow(SourceUpload u)
    {
        Border box = new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 5), Background = look.HoverBrush };
        StackPanel all = new();
        DockPanel row = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (u.Active) buttons.Children.Add(Button(L("source.cancel"), () => source!.CancelUpload(u)));
        bool banned = source!.Banned.Contains(u.User);
        buttons.Children.Add(Button(banned ? L("source.unban") : L("source.ban"), () =>
        {
            if (banned) source.Unban(u.User);
            else { source.Ban(u.User); host.ShowToast(host.Loc.Format("source.banned_toast", u.User)); }
            PaintList();
        }));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        StackPanel words = new();
        words.Children.Add(new TextBlock { Text = MusicSource.LastPart(u.File), FontSize = 13.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", new[] { u.User, UploadState(u), u.Active && u.Speed > 0 ? (u.Speed / 1024).ToString("0") + " KB/s" : "", u.Active ? "" : u.When.ToString("g"), u.State == "failed" ? u.Message : "" }.Where(x => x.Length > 0)),
            FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        row.Children.Add(words);
        all.Children.Add(row);
        if (u.State == "sending")
        {
            Grid bar = new() { Height = 4, Margin = new Thickness(0, 7, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = look.DividerBrush });
            Grid fill = new();
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, u.Fraction), GridUnitType.Star) });
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - u.Fraction), GridUnitType.Star) });
            fill.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = look.AccentBrush });
            bar.Children.Add(fill);
            all.Children.Add(bar);
        }
        box.Child = all;
        return box;
    }

    private FrameworkElement DownloadRow(SourceDownload d)
    {
        Border box = new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 6), Background = look.HoverBrush };
        StackPanel all = new();
        DockPanel row = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (d.Active) buttons.Children.Add(Button(L("source.cancel"), () => source!.Cancel(d)));
        if (d.State is "failed" or "cancelled") buttons.Children.Add(Button(L("source.retry"), () => { source!.Retry(d); PaintList(); }, main: true));
        if (d.State == "moved" && Directory.Exists(d.MovedTo))
            buttons.Children.Add(Button(L("source.open_folder"), () =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + d.MovedTo + "\"") { UseShellExecute = true }); } catch { /* gone */ }
            }));
        if (!d.Active) buttons.Children.Add(Button(L("source.forget"), () => { source!.Forget(d); PaintList(); }));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        StackPanel words = new();
        words.Children.Add(new TextBlock { Text = d.Folder.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", new[] { d.Folder.User, d.Folder.Quality, host.DownloadState(d) }.Where(x => x.Length > 0)),
            FontSize = 12, FontFamily = look.Font, Foreground = d.State == "failed" ? new SolidColorBrush(Color.FromRgb(0xE0, 0x6A, 0x6A)) : look.DimBrush,
            Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        row.Children.Add(words);
        all.Children.Add(row);
        if (d.Active)
        {
            // the progress: a thin bar, the current file under it
            Grid bar = new() { Height = 4, Margin = new Thickness(0, 8, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = look.DividerBrush });
            Grid fill = new();
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, d.Fraction), GridUnitType.Star) });
            fill.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - d.Fraction), GridUnitType.Star) });
            fill.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = look.AccentBrush });
            bar.Children.Add(fill);
            all.Children.Add(bar);
            if (d.CurrentFile.Length > 0)
                all.Children.Add(new TextBlock { Text = MusicSource.LastPart(d.CurrentFile), FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        }
        box.Child = all;
        return box;
    }

    /// <summary>The foot: what's shared, and where finished albums go.</summary>
    private void PaintFoot()
    {
        bottom.Children.Clear();
        if (source == null || view is "allow" or "settings") return;
        List<string> parts = new();
        if (source.Plugin.CanShare)
        {
            parts.Add(!PluginSettings.GetBool(source.Plugin, "share") ? L("source.not_sharing")
                : source.Online ? host.Loc.Format("source.sharing_count", source.SharedFiles, source.SharedFolders) + (source.Uploading > 0 ? " · " + host.Loc.Format("source.uploading", source.Uploading) : "")
                : L("source.sharing_when_online"));
        }
        parts.Add(host.Config.InboxFolder.Length > 0 && host.Lyrics.Available ? L("source.goes_to_review") : host.Loc.Format("source.goes_to_music", source.Plugin.Manifest.Name));
        bottom.Children.Add(new TextBlock { Text = string.Join("   ·   ", parts), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap });
    }

    // ================================================================ parts

    private TextBlock Heading(string text) => new()
    {
        Text = look.Tab(text), FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 6, 0, 10),
    };

    private TextBlock Dim(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 0, 0),
    };

    private Border QualityTag(string text, bool strong) => new()
    {
        CornerRadius = new CornerRadius(DesktopLook.R(5)), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
        Background = strong ? look.AccentBrush : look.HoverBrush,
        Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = strong ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
    };

    private Border Chip(string text, bool on, Action pick)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(12)), Padding = new Thickness(11, 3, 11, 4), Margin = new Thickness(0, 2, 6, 2), Cursor = Cursors.Hand,
            Background = on ? look.AccentBrush : Brushes.Transparent, BorderBrush = on ? look.AccentBrush : look.DividerBrush, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font, Foreground = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; pick(); };
        return b;
    }

    private TextBox Box(string text, double width) => new()
    {
        Text = text, MinWidth = width, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush,
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5),
    };

    private Border Wrap(TextBox box) => new()
    {
        CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, ClipToBounds = true, Background = look.HoverBrush,
    };

    private Border Button(string text, Action? run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(6, 2, 0, 2), Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        if (run != null) b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    private FrameworkElement Switch(Func<bool> get, Action<bool> set)
    {
        Border track = new() { Width = 42, Height = 24, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        Border knob = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        track.Child = knob;
        void Paint()
        {
            bool on = get();
            track.Background = on ? look.AccentBrush : look.DividerBrush;
            knob.Background = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.SecondaryBrush;
            knob.Margin = new Thickness(on ? 21 : 3, 0, 0, 0);
        }
        track.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            set(!get());
            Paint();
        };
        Paint();
        return track;
    }
}
