using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's settings: a card of frosted glass over the window (only the card blurs and darkens what is behind
/// it), its tabs at the left, a tab's settings at the right. Each setting has its help below its name; a choice is a row
/// of round buttons, a switch is a round switch. A change applies at once. A click outside, Esc or the ✕ closes it.
/// </summary>
public sealed class DesktopSettings : Grid
{
    private readonly IDesktopHost host;
    private readonly Action changed;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly StackPanel tabs = new() { Margin = new Thickness(12, 0, 12, 16) };
    private readonly StackPanel rows = new() { Margin = new Thickness(28, 0, 30, 26) };
    private readonly DeskScrollViewer scroll = new();
    private readonly DeskScrollViewer navScroll = new();
    private readonly TextBlock heading = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(24, 22, 12, 16) };
    private readonly TextBlock tabTitle = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border divider = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 16) };
    private readonly DeskButton close;
    private string tab = "look";
    private readonly TextBox find = new() { BorderThickness = new Thickness(0), Padding = new Thickness(10, 6, 10, 6), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock findHint = new() { FontSize = 13, Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly System.Windows.Threading.DispatcherTimer findTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private string Query => find.Text.Trim();

    /// <summary>The search had words: they're cleared (true), so Esc empties it before it closes the settings.</summary>
    public bool ClearSearch()
    {
        if (find.Text.Length == 0) return false;
        find.Text = "";
        findTimer.Stop();
        BuildTab();
        return true;
    }

    /// <summary>
    /// Esc, a step at a time: a shortcut being chosen is dropped, then the search is cleared, then an open tab goes back
    /// to the list of tabs. False when there is nothing left to go back to — then the settings close.
    /// </summary>
    public bool GoBack()
    {
        if (capturing != null)
        {
            capturing = null;
            BuildTab();
            return true;
        }
        if (ClearSearch()) return true;
        return false;
    }

    // the tabs: their key and the icon beside their name
    private static readonly (string Tab, string Key, string Icon)[] Tabs =
    {
        ("look", "desktop.set_group_look", "theme"),
        ("library", "desktop.view_library", "sort"),
        ("album", "desktop.set_group_album", "play"),
        ("filter", "desktop.set_group_filter", "search"),
        ("now", "desktop.view_now", "volume"),
        ("sound", "sound.title", "eq"),
        ("visualizer", "desktop.set_group_visualizer", "more"),
        ("side", "desktop.set_group_side", "queue"),
        ("window", "desktop.set_group_window", "maximize"),
        ("listen", "desktop.set_group_listen", "heart"),
        ("keys", "desktop.set_group_keys", "settings"),
        ("more", "desktop.set_group_more", "group"),
    };

    public DesktopSettings(IDesktopHost host, DesktopLook look, Action changed, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.changed = changed;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        // (it floats: a click away no longer closes it, and the window behind it stays usable)

        close = new DeskButton("close", 15, look.SecondaryBrush, tooltip: host.Loc["desktop.close"]);
        close.Click += Hide;

        // left: the heading and the tabs; right: the tab's name (and ✕), its settings
        Grid layout = new();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        DockPanel nav = new();
        DockPanel.SetDock(heading, Dock.Top);
        nav.Children.Add(heading);
        // the search: every tab's settings whose name or help has the words typed
        Grid findBox = new() { Margin = new Thickness(18, 2, 14, 10) };
        findBox.Children.Add(findHint);
        findBox.Children.Add(find);
        DockPanel.SetDock(findBox, Dock.Top);
        nav.Children.Add(findBox);
        find.TextChanged += (_, _) =>
        {
            findHint.Visibility = find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            findTimer.Stop();
            findTimer.Start();
        };
        findTimer.Tick += (_, _) =>
        {
            findTimer.Stop();
            BuildTab();
            scroll.ScrollToTop();
        };
        navScroll.Content = tabs;
        nav.Children.Add(navScroll);
        layout.Children.Add(nav);
        layout.Children.Add(divider);

        DockPanel page = new();
        DockPanel head = new() { Margin = new Thickness(28, 20, 16, 10) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(tabTitle);
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        floating = DeskFloat.Make(this, card, host.Config, "settings");
        floating.DragBy(head);
        scroll.Content = rows;
        page.Children.Add(scroll);
        Grid.SetColumn(page, 1);
        layout.Children.Add(page);

        cardBody.Children.Add(layout);
        card.Child = cardBody;
        card.BorderThickness = new Thickness(1);
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => SizeCard();
    }

    private void SizeCard()
    {
        // the same size on every tab (it doesn't jump when another tab is chosen)
        card.Width = Math.Max(560, Math.Min(880, ActualWidth - 80));
        card.Height = Math.Max(340, Math.Min(660, ActualHeight - 70));
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    public void Show(DesktopLook current, string? onTab)
    {
        look = current;
        tab = onTab ?? host.Config.DesktopSettingsTab;
        if (!Tabs.Any(t => t.Tab == tab)) tab = "look";
        Build();
        Visibility = Visibility.Visible;
        SizeCard();
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        // (it rises in, fading: no zoom)
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
    }

    /// <summary>The look changed while open (a setting of the look itself): drawn again in it.</summary>
    public void Refresh(DesktopLook current)
    {
        look = current;
        // drawn again only when the look itself changed (a switch's knob keeps sliding otherwise)
        string signature = Signature(current);
        if (IsOpen && signature != shownSignature) Build();
    }

    private string shownSignature = "";

    /// <summary>A menu or a box opened from a row closed: the values shown again, the page where it was.</summary>
    public void RefreshValues()
    {
        if (!IsOpen || tab != "more") return;
        double offset = scroll.VerticalOffset;
        BuildTab();
        Dispatcher.BeginInvoke(new Action(() => scroll.ScrollToVerticalOffset(offset)), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static string Signature(DesktopLook l) => $"{l.Mode}|{l.Accent}|{l.Mixed}|{l.Glow != null}|{l.Caps}|{DesktopLook.Corners}";

    public void Hide()
    {
        if (!IsOpen) return;
        capturing = null;
        host.SaveConfig();
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05)
            {
                Visibility = Visibility.Collapsed;
                // (the search is let go with the settings: it opens empty, on its tab, next time)
                if (find.Text.Length > 0)
                {
                    find.Text = "";
                    findTimer.Stop();
                }
                rows.Children.Clear();
            }
        };
        card.BeginAnimation(OpacityProperty, away);
    }

    private AppConfig C => host.Config;
    private string L(string key) => host.Loc[key];

    private void Build()
    {
        shownSignature = Signature(look);
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);
        divider.Background = look.DividerBrush;
        heading.Text = L("desktop.settings");
        find.Background = look.HoverBrush;
        find.Foreground = look.TextBrush;
        find.CaretBrush = look.TextBrush;
        find.FontFamily = look.Font;
        find.Template = RoundBox();
        findHint.Text = "⌕  " + L("desktop.settings_find");
        findHint.Foreground = look.DimBrush;
        findHint.FontFamily = look.Font;
        heading.Foreground = look.TextBrush;
        heading.FontFamily = look.TitleFont;
        tabTitle.Foreground = look.TextBrush;
        tabTitle.FontFamily = look.TitleFont;
        close.SetLook(look.SecondaryBrush, look.HoverBrush);
        scroll.BarBrush = look.SecondaryBrush;
        navScroll.BarBrush = look.SecondaryBrush;
        PaintTabs();
        BuildTab();
    }

    private void PaintTabs()
    {
        tabs.Children.Clear();
        foreach ((string id, string key, string icon) in Tabs)
        {
            bool on = id == tab;
            StackPanel line = new() { Orientation = Orientation.Horizontal };
            FrameworkElement mark = DesktopIcons.Make(icon, 15, on ? look.AccentBrush : look.SecondaryBrush);
            mark.Margin = new Thickness(0, 0, 11, 0);
            line.Children.Add(mark);
            line.Children.Add(new TextBlock
            {
                Text = L(key), FontSize = 13.5, FontFamily = look.Font, VerticalAlignment = VerticalAlignment.Center,
                Foreground = on ? look.TextBrush : look.SecondaryBrush, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Effect = on ? look.Glow : null,
            });
            Border row = new()
            {
                Child = line,
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 2),
                CornerRadius = new CornerRadius(DesktopLook.R(8)),
                Background = on ? look.HoverBrush : Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            if (!on)
            {
                row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            }
            string chosen = id;
            row.MouseLeftButtonUp += (_, _) => SetTab(chosen);
            tabs.Children.Add(row);
        }
    }

    private void SetTab(string id)
    {
        if (find.Text.Length > 0)
        {
            // (a tab chosen while searching: the search goes, the tab shows)
            find.Text = "";
            findTimer.Stop();
            tab = "";
        }
        if (id == tab)
        {
            if (id == "more" && morePage != null) OpenMore(null, forward: false);   // (the tab again: back to its list)
            return;
        }
        tab = id;
        morePage = null;
        C.DesktopSettingsTab = id;
        PaintTabs();
        BuildTab();
        scroll.ScrollToTop();
        // the new tab's settings come in gently
        TranslateTransform move = new(0, 8);
        rows.RenderTransform = move;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        rows.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, Motion.DeskMs(220)) { EasingFunction = ease });
    }

    private void BuildTab()
    {
        if (Query.Length > 0 && !searching)
        {
            BuildSearch();
            return;
        }
        rows.Children.Clear();
        tabTitle.Text = L(Tabs.First(t => t.Tab == tab).Key);
        switch (tab)
        {
            case "look":
                Choice("desktop.look", "desktop.set_look_help", new[] { ("app", "desktop.look_app"), ("dark", "desktop.look_dark"), ("light", "desktop.look_light") },
                    () => C.DesktopTheme, v => C.DesktopTheme = v);
                Switch("desktop.set_cover_behind", "desktop.set_cover_behind_help", () => C.DesktopCoverBehind, v => C.DesktopCoverBehind = v);
                Choice("desktop.set_behind_source", "desktop.set_behind_source_help", new[] { ("cover", "desktop.behind_cover"), ("artist", "desktop.behind_artist") },
                    () => C.DesktopBackdropSource, v => C.DesktopBackdropSource = v);
                Slider("desktop.set_behind_blur", "desktop.set_behind_blur_help", 0, 100, 1, () => C.DesktopBlurAmount, v => C.DesktopBlurAmount = v,
                    v => $"{Math.Round(v)}%", () => changed());
                // the window's animations, and how many particles float in it
                Switch("settings.desktop_animations", "settings.desktop_animations.help", () => C.DesktopAnimations, v => { C.DesktopAnimations = v; Core.Motion.Desktop = v; });
                Slider("settings.sparkle_amount", "settings.sparkle_amount.help", 0.5, 4, 0.5, () => C.SparkleAmount, v => { C.SparkleAmount = v; Controls.SparkleView.Amount = v; },
                    v => $"×{v:0.#}", () => changed());
                Switch("desktop.set_tint", "desktop.set_tint_help", () => C.DesktopTint, v => C.DesktopTint = v);
                Switch("desktop.set_glass_blur", "desktop.set_glass_blur_help", () => C.DesktopGlassBlur, v =>
                {
                    C.DesktopGlassBlur = v;
                    DeskGlass.BlurOn = v;
                    glass?.Snapshot();
                });
                Choice("desktop.set_corners", "desktop.set_corners_help", new[] { ("square", "desktop.corners_square"), ("soft", "desktop.corners_soft"), ("round", "desktop.corners_round") },
                    () => C.DesktopCorners, v => C.DesktopCorners = v, rebuild: true);
                Group("desktop.set_group_details");
                Switch("desktop.set_particles", "desktop.set_particles_help", () => C.DesktopParticles, v => C.DesktopParticles = v);
                Choice("desktop.set_particle_style", "desktop.set_particle_style_help",
                    new[] { ("", "desktop.particles_theme"), ("sparkle", "value.sparkle_style_sparkle"), ("bokeh", "value.sparkle_style_bokeh"), ("hexagons", "value.sparkle_style_hexagons"), ("stars", "value.sparkle_style_stars"), ("dust", "value.sparkle_style_dust") },
                    () => C.SparkleStyle ?? "", v => C.SparkleStyle = v.Length == 0 ? null : v, wide: true);
                Switch("desktop.set_bar_colors", "desktop.set_bar_colors_help", () => C.DesktopBarColors, v => C.DesktopBarColors = v);
                Switch("desktop.set_bar_bright", "desktop.set_bar_bright_help", () => C.DesktopBarBright, v => C.DesktopBarBright = v);
                Switch("desktop.set_volume_shown", "desktop.set_volume_shown_help", () => C.DesktopVolumeShown, v => C.DesktopVolumeShown = v);
                Switch("desktop.set_chapter_name", "desktop.set_chapter_name_help", () => C.DesktopChapterName, v => C.DesktopChapterName = v);
                Switch("desktop.set_deep_colors", "desktop.set_deep_colors_help", () => C.DesktopDeepColors, v => C.DesktopDeepColors = v);
                Switch("desktop.set_lines", "desktop.set_lines_help", () => C.DesktopLines, v => C.DesktopLines = v);
                Switch("desktop.set_caps", "desktop.set_caps_help", () => C.DesktopCaps, v => C.DesktopCaps = v);
                Switch("desktop.set_tab_card", "desktop.set_tab_card_help", () => C.DesktopTabCard, v => C.DesktopTabCard = v);
                Switch("desktop.set_glow", "desktop.set_glow_help", () => C.DesktopGlow, v => C.DesktopGlow = v);
                break;

            case "library":
                Choice("desktop.set_cover_size", "desktop.set_cover_size_help", new[] { ("small", "desktop.size_small"), ("medium", "desktop.size_medium"), ("large", "desktop.size_large") },
                    () => C.DesktopCoverSize, v => C.DesktopCoverSize = v);
                Choice("desktop.set_gap", "desktop.set_gap_help", new[] { ("tight", "desktop.gap_tight"), ("normal", "desktop.gap_normal"), ("wide", "desktop.gap_wide") },
                    () => C.DesktopAlbumGap, v => C.DesktopAlbumGap = v);
                Switch("desktop.set_high_res", "desktop.set_high_res_help", () => C.DesktopHighRes, v => C.DesktopHighRes = v);
                Choice("settings.album_split", "settings.album_split.help",
                    new[] { ("none", "value.split_none"), ("media", "value.split_media"), ("release", "value.split_release"), ("edition", "value.split_edition"), ("folder", "value.split_folder") },
                    () => C.AlbumSplit, v => { C.AlbumSplit = v; host.Library.SetAlbumSplit(v); }, wide: true);
                Switch("settings.version_folders", "settings.version_folders.help", () => C.VersionFolders,
                    v => { C.VersionFolders = v; HtpcPlayer.Core.Local.TagTools.VersionFolders = v; });
                Switch("settings.bundle_version", "settings.bundle_version.help", () => C.BundleByVersion,
                    v => { C.BundleByVersion = v; host.Library.SetBundles(C.BundleByVersion, C.BundleByMedia, C.BundleByFormat); });
                Switch("settings.bundle_media", "settings.bundle_media.help", () => C.BundleByMedia,
                    v => { C.BundleByMedia = v; host.Library.SetBundles(C.BundleByVersion, C.BundleByMedia, C.BundleByFormat); });
                Switch("settings.version_edition_only", "settings.version_edition_only.help", () => C.VersionButtonsEditionOnly,
                    v => { C.VersionButtonsEditionOnly = v; host.Library.SetEditionOnly(v); });
                Switch("settings.song_version_badge", "settings.song_version_badge.help", () => C.SongVersionBadge, v => C.SongVersionBadge = v);
                Switch("settings.auto_editions", "settings.auto_editions.help", () => C.AutoEditions, v => { C.AutoEditions = v; HtpcPlayer.Core.LibraryService.AutoEditions = v; });
                Switch("settings.auto_sort_tags", "settings.auto_sort_tags.help", () => C.AutoSortTags, v => C.AutoSortTags = v);
                Switch("settings.bundle_format", "settings.bundle_format.help", () => C.BundleByFormat,
                    v => { C.BundleByFormat = v; host.Library.SetBundles(C.BundleByVersion, C.BundleByMedia, C.BundleByFormat); });
                Choice("desktop.set_type_jump", "desktop.set_type_jump_help", new[] { ("artist_album", "desktop.jump_artist_album"), ("artist", "desktop.jump_artist"), ("album", "desktop.jump_album") },
                    () => C.DesktopTypeJump, v => C.DesktopTypeJump = v);
                // the left panel's tabs, and the albums in groups by release type
                Switch("settings.tag_nothing", "settings.tag_nothing.help", () => C.DesktopTagNothing, v => C.DesktopTagNothing = v);
                Switch("settings.group_release_type", "settings.group_release_type.help", () => C.GroupByReleaseType, v => C.GroupByReleaseType = v);
                Switch("desktop.set_genre_tree", "desktop.set_genre_tree_help", () => C.DesktopGenreTree, v => C.DesktopGenreTree = v);
                Switch("desktop.set_genre_first", "desktop.set_genre_first_help", () => C.DesktopGenreFirstOnly, v => C.DesktopGenreFirstOnly = v);
                Switch("desktop.set_genre_info", "desktop.set_genre_info_help", () => C.DesktopGenreInfo, v => C.DesktopGenreInfo = v);
                Switch("desktop.set_artist_bio", "desktop.set_artist_bio_help", () => C.DesktopArtistBio, v => C.DesktopArtistBio = v);
                Switch("desktop.set_works_list", "desktop.set_works_list_help", () => C.DesktopWorksList, v => C.DesktopWorksList = v);
                Switch("desktop.set_left_panel", "desktop.set_left_panel_help", () => C.DesktopLeftPanel, v => C.DesktopLeftPanel = v);
                Switch("desktop.set_filter_search", "desktop.set_filter_search_help", () => C.DesktopFilterSearch, v => C.DesktopFilterSearch = v);
                Choice("desktop.set_letter_bar", "desktop.set_letter_bar_help", new[] { ("albums", "desktop.letters_albums"), ("artists", "desktop.letters_artists"), ("off", "desktop.letters_off") },
                    () => C.DesktopLetterBar, v => C.DesktopLetterBar = v);
                Choice("desktop.set_album_click", "desktop.set_album_click_help", new[] { ("open", "desktop.click_open"), ("play", "desktop.click_play") },
                    () => C.DesktopAlbumClick, v => C.DesktopAlbumClick = v);
                Group("desktop.set_group_captions");
                Switch("desktop.set_caption_year", "desktop.set_caption_year_help", () => C.DesktopCaptionYear, v => C.DesktopCaptionYear = v);
                Switch("desktop.set_caption_type", "desktop.set_caption_type_help", () => C.DesktopCaptionType, v => C.DesktopCaptionType = v);
                Switch("desktop.set_playing_mark", "desktop.set_playing_mark_help", () => C.DesktopPlayingMark, v => C.DesktopPlayingMark = v);
                Group("desktop.set_group_files");
                Choice("desktop.set_organize_move", "desktop.set_organize_move_help", new[] { ("move", "tools.move"), ("copy", "tools.copy") },
                    () => C.OrganizeMove ? "move" : "copy", v => C.OrganizeMove = v == "move");
                Choice("desktop.set_library_retag", "desktop.set_library_retag_help", new[] { ("picker", "desktop.retag_picker"), ("page", "desktop.retag_page") },
                    () => C.LibraryRetag, v => C.LibraryRetag = v);
                TextRow("remove.folder", "remove.folder_help", () => C.RemovedFolder, v => C.RemovedFolder = v.Trim());
                ActionRow("remove.list", "remove.list_help", "remove.list_button", host.RemovedListAsk);
                if (host.LyricsCanEmbed)
                {
                    Group("tags.custom_group");
                    TextRow("tags.custom", "tags.custom.help", () => string.Join(", ", C.CustomTags), text =>
                    {
                        C.CustomTags = text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(n => n.ToUpperInvariant()).Distinct().ToList();
                        host.SaveConfig();
                        host.Send(new { cmd = "custom_tags" });
                        host.ShowToast(host.Loc.Format("tags.custom_saved", C.CustomTags.Count));
                    });
                }
                break;

            case "album":
                Choice("desktop.set_detail_cover", "desktop.set_detail_cover_help", new[] { ("left", "desktop.side_left"), ("right", "desktop.side_right") },
                    () => C.DesktopDetailCover, v => C.DesktopDetailCover = v);
                Switch("desktop.set_media_type", "desktop.set_media_type_help", () => C.DesktopShowMediaType, v => C.DesktopShowMediaType = v);
                Switch("desktop.set_media", "desktop.set_media_help", () => C.DesktopShowMedia, v => C.DesktopShowMedia = v);
                Switch("desktop.set_media_right", "desktop.set_media_right_help", () => C.DesktopMediaRight, v => C.DesktopMediaRight = v);
                Switch("desktop.set_media_chip", "desktop.set_media_chip_help", () => C.DesktopMediaChip, v => C.DesktopMediaChip = v);
                Choice("desktop.set_format_badge", "desktop.set_format_badge_help", new[] { ("off", "value.off"), ("right", "desktop.badge_right"), ("cover", "desktop.badge_cover") },
                    () => C.DesktopFormatBadge, v => C.DesktopFormatBadge = v);
                Switch("desktop.set_classical_composer", "desktop.set_classical_composer_help", () => C.DesktopClassicalComposer, v => C.DesktopClassicalComposer = v);
                Switch("desktop.set_classical_hide_artist", "desktop.set_classical_hide_artist_help", () => C.DesktopClassicalHideArtist, v => C.DesktopClassicalHideArtist = v);
                Switch("settings.desktop_format_bitrate", "settings.desktop_format_bitrate.help", () => C.DesktopFormatBitrate, v => C.DesktopFormatBitrate = v);
                Switch("settings.desktop_score_kind", "settings.desktop_score_kind.help", () => C.DesktopScoreKind, v => C.DesktopScoreKind = v);
                Switch("desktop.set_album_cover", "desktop.set_album_cover_help", () => C.DesktopAlbumCover, v => C.DesktopAlbumCover = v);
                // the open album's cover: to the panel's edges, and the same cover blurred behind it
                Switch("settings.desktop_cover_edge", "settings.desktop_cover_edge.help", () => C.DesktopAlbumCoverEdge, v => C.DesktopAlbumCoverEdge = v);
                Switch("settings.desktop_cover_behind", "settings.desktop_cover_behind.help", () => C.DesktopAlbumCoverBehind, v => C.DesktopAlbumCoverBehind = v);
                Slider("settings.desktop_behind_blur", "settings.desktop_behind_blur.help", 6, 90, 2, () => C.DesktopAlbumBehindBlur, v => C.DesktopAlbumBehindBlur = v,
                    v => $"{Math.Round(v)}", () => changed());
                Slider("settings.desktop_behind_dim", "settings.desktop_behind_dim.help", 0, 0.9, 0.05, () => C.DesktopAlbumBehindDim, v => C.DesktopAlbumBehindDim = v,
                    v => $"{Math.Round(v * 100)}%", () => changed());
                Switch("desktop.set_album_language", "desktop.set_album_language_help", () => C.DesktopAlbumLanguage, v => C.DesktopAlbumLanguage = v);
                Switch("desktop.set_album_genre", "desktop.set_album_genre_help", () => C.DesktopAlbumGenre, v => C.DesktopAlbumGenre = v);
                Switch("desktop.set_secondary_genres", "desktop.set_secondary_genres_help", () => C.DesktopSecondaryGenres, v => C.DesktopSecondaryGenres = v);
                Switch("desktop.set_track_dot", "desktop.set_track_dot_help", () => C.DesktopTrackDot, v => C.DesktopTrackDot = v);
                Switch("desktop.set_show_loved", "desktop.set_show_loved_help", () => C.DesktopShowLoved, v => C.DesktopShowLoved = v);
                Switch("desktop.set_strong_numbers", "desktop.set_strong_numbers_help", () => C.DesktopStrongNumbers, v => C.DesktopStrongNumbers = v);
                Switch("desktop.set_disc_chips", "desktop.set_disc_chips_help", () => C.DesktopDiscChips, v => C.DesktopDiscChips = v);
                Switch("desktop.set_alt_covers", "desktop.set_alt_covers_help", () => C.DesktopAltCovers, v => C.DesktopAltCovers = v);
                Switch("desktop.set_highlight_complement", "desktop.set_highlight_complement_help", () => C.DesktopHighlightComplement, v => { C.DesktopHighlightComplement = v; host.RefreshAccent(); });
                Switch("desktop.set_disc_covers", "desktop.set_disc_covers_help", () => C.DesktopDiscCovers, v => C.DesktopDiscCovers = v);
                Switch("desktop.set_reflection", "desktop.set_reflection_help", () => C.DesktopReflection, v => C.DesktopReflection = v);
                Switch("desktop.set_album_lyrics", "desktop.set_album_lyrics_help", () => C.DesktopAlbumLyrics, v => C.DesktopAlbumLyrics = v);
                Choice("desktop.set_roman", "desktop.set_roman_help", new[] { ("below", "desktop.roman_below"), ("after", "desktop.roman_after"), ("off", "desktop.roman_off") },
                    () => C.DesktopRoman, v => C.DesktopRoman = v);
                break;

            case "filter":
                Switch("desktop.set_artist_pics", "desktop.set_artist_pics_help", () => C.DesktopArtistPics, v => C.DesktopArtistPics = v);
                Choice("desktop.set_artist_shape", "desktop.set_artist_shape_help", new[] { ("circle", "desktop.shape_circle"), ("squircle", "desktop.shape_squircle") },
                    () => C.DesktopArtistShape, v => C.DesktopArtistShape = v);
                Choice("desktop.set_artist_size", "desktop.set_artist_size_help", new[] { ("small", "desktop.size_small"), ("medium", "desktop.size_medium"), ("large", "desktop.size_large") },
                    () => C.DesktopArtistPicSize, v => C.DesktopArtistPicSize = v);
                Switch("desktop.set_filter_counts", "desktop.set_filter_counts_help", () => C.DesktopFilterCounts, v => C.DesktopFilterCounts = v);
                break;

            case "now":
                Choice("desktop.set_lyrics_size", "desktop.set_lyrics_size_help", new[] { ("16", "16"), ("18", "18"), ("20", "20"), ("24", "24"), ("28", "28") },
                    () => ((int)C.DesktopLyricsSize).ToString(), v => C.DesktopLyricsSize = double.Parse(v));
                Switch("settings.lyrics_no_autoscroll", "settings.lyrics_no_autoscroll.help", () => C.LyricsNoAutoScroll, v => C.LyricsNoAutoScroll = v);
                Switch("desktop.set_lyrics_three", "desktop.set_lyrics_three_help", () => C.DesktopLyricsThree, v => C.DesktopLyricsThree = v);
                Switch("desktop.set_lyrics_italic", "desktop.set_lyrics_italic_help", () => C.DesktopLyricsItalic, v => C.DesktopLyricsItalic = v);
                Switch("desktop.set_bar_lyrics", "desktop.set_bar_lyrics_help", () => C.DesktopBarLyrics, v => C.DesktopBarLyrics = v);
                Switch("desktop.set_lyrics_white", "desktop.set_lyrics_white_help", () => C.DesktopLyricsWhite, v => C.DesktopLyricsWhite = v);
                Switch("desktop.set_lyrics_glow", "desktop.set_lyrics_glow_help", () => C.DesktopLyricsGlow, v => C.DesktopLyricsGlow = v);
                // the floating lyrics: the line being sung on its own over every window
                ActionRow("settings.floating_lyrics", "settings.floating_lyrics.help", "", host.ToggleFloatingLyrics,
                    () => L("settings.floating_lyrics_show"));
                ActionRow("settings.floating_lyrics_hotkey", "settings.floating_lyrics_hotkey.help", "", () =>
                    ShortcutCapture.Ask(L("settings.floating_lyrics_hotkey"), C.FloatingLyricsHotkey, L("shortcut.press_hint"), keys =>
                    {
                        C.FloatingLyricsHotkey = keys;
                        host.ApplyFloatingLyrics();
                        host.SaveConfig();
                        BuildTab();
                    }), () => string.IsNullOrEmpty(C.FloatingLyricsHotkey) ? L("value.off") : C.FloatingLyricsHotkey);
                Switch("settings.floating_lyrics_ontop", "settings.floating_lyrics_ontop.help", () => C.FloatingLyricsOnTop,
                    v => { C.FloatingLyricsOnTop = v; host.ApplyFloatingLyrics(); });
                Switch("settings.floating_lyrics_shadow", "settings.floating_lyrics_shadow.help", () => C.FloatingLyricsShadow,
                    v => { C.FloatingLyricsShadow = v; host.ApplyFloatingLyrics(); });
                Switch("settings.floating_lyrics_italic", "settings.floating_lyrics_italic.help", () => C.FloatingLyricsItalic,
                    v => { C.FloatingLyricsItalic = v; host.ApplyFloatingLyrics(); });
                Switch("settings.floating_lyrics_roman", "settings.floating_lyrics_roman.help", () => C.FloatingLyricsRoman,
                    v => { C.FloatingLyricsRoman = v; host.ApplyFloatingLyrics(); });
                Slider("settings.floating_lyrics_size", "settings.floating_lyrics_size.help", 14, 96, 2,
                    () => C.FloatingLyricsSize, v => { C.FloatingLyricsSize = v; host.ApplyFloatingLyrics(); }, v => $"{(int)v} px");
                Slider("settings.floating_lyrics_width", "settings.floating_lyrics_width.help", 320, 2400, 20,
                    () => C.FloatingLyricsWidth, v => { C.FloatingLyricsWidth = v; host.ApplyFloatingLyrics(); }, v => $"{(int)v} px");
                Choice("settings.romanize_lyrics", "settings.romanize_lyrics.help", new[] { ("off", "value.off"), ("under", "value.roman_under"), ("only", "value.roman_only") },
                    () => !C.RomanizeLyrics ? "off" : C.RomanizeLyricsOnly ? "only" : "under",
                    v => { C.RomanizeLyrics = v != "off"; C.RomanizeLyricsOnly = v == "only"; host.ApplyLyricsRoman(); });
                Slider("settings.roman_lyrics_size", "settings.roman_lyrics_size.help", 0.4, 1, 0.05, () => C.RomanizeLyricsSize, v => C.RomanizeLyricsSize = v,
                    v => $"{Math.Round(v * 100)}%", () => host.ApplyLyricsRoman());
                Group("desktop.set_group_artist");
                Switch("settings.show_bio_source", "desktop.set_bio_source_help", () => C.ShowBioSource, v => C.ShowBioSource = v);
                Switch("settings.gallery_source", "settings.gallery_source.help", () => C.GallerySource, v => C.GallerySource = v);
                Switch("settings.show_banned_pictures", "settings.show_banned_pictures.help", () => C.ShowBannedPictures, v => C.ShowBannedPictures = v);
                break;

            case "visualizer":
                Choice("desktop.set_spectrum", "desktop.set_spectrum_help", new[] { ("off", "desktop.spectrum_off"), ("bottom", "desktop.spectrum_bottom"), ("controls", "desktop.spectrum_controls"), ("full", "desktop.spectrum_full") },
                    () => C.DesktopSpectrum, v => C.DesktopSpectrum = v, wide: true);
                Group("desktop.group_wave");
                Switch("desktop.set_wave", "desktop.set_wave_help", () => C.DesktopWaveBar, v => C.DesktopWaveBar = v);
                Choice("desktop.set_wave_style", "desktop.set_wave_style_help", new[] { ("wave", "desktop.wave_style_wave"), ("bars", "desktop.wave_style_bars"), ("line", "desktop.wave_style_line") },
                    () => C.DesktopWaveStyle, v => C.DesktopWaveStyle = v);
                Choice("desktop.set_wave_height", "desktop.set_wave_height_help", new[] { ("low", "desktop.wave_low"), ("medium", "desktop.wave_medium"), ("high", "desktop.wave_high") },
                    () => C.DesktopWaveHeight, v => C.DesktopWaveHeight = v);
                Switch("desktop.set_spectrum_mirrored", "desktop.set_spectrum_mirrored_help", () => C.SpectrumMirrored, v => C.SpectrumMirrored = v);
                Switch("desktop.set_spectrum_centred", "desktop.set_spectrum_centred_help", () => C.SpectrumCentred, v => C.SpectrumCentred = v);
                Choice("desktop.set_spectrum_style", "desktop.set_spectrum_style_help", new[] { ("bars", "desktop.spectrum_bars"), ("mirror", "desktop.spectrum_mirror"), ("line", "desktop.spectrum_line"), ("dots", "desktop.spectrum_dots"), ("blocks", "desktop.spectrum_blocks"), ("circle", "desktop.spectrum_circle") },
                    () => C.DesktopSpectrumStyle, v => C.DesktopSpectrumStyle = v, wide: true);
                Choice("desktop.set_spectrum_colors", "desktop.set_spectrum_colors_help", new[] { ("accent", "desktop.spectrum_accent"), ("gradient", "desktop.spectrum_gradient"), ("white", "desktop.spectrum_white"), ("rainbow", "desktop.spectrum_rainbow") },
                    () => C.DesktopSpectrumColors, v => C.DesktopSpectrumColors = v);
                Slider("desktop.set_spectrum_opacity", "desktop.set_spectrum_opacity_help", 0.05, 1, 0.01,
                    () => C.DesktopSpectrumOpacity, v => C.DesktopSpectrumOpacity = v, v => $"{Math.Round(v * 100)}%");
                Slider("desktop.set_spectrum_height", "desktop.set_spectrum_height_help", 40, 600, 10,
                    () => C.DesktopSpectrumHeight, v => C.DesktopSpectrumHeight = v, v => $"{Math.Round(v)} px");
                Slider("desktop.set_spectrum_bands", "desktop.set_spectrum_bands_help", 16, 160, 4,
                    () => C.SpectrumBands, v => C.SpectrumBands = (int)v, v => ((int)v).ToString());
                Slider("desktop.set_spectrum_gain", "desktop.set_spectrum_gain_help", 0.4, 2.5, 0.05,
                    () => C.SpectrumGain, v => C.SpectrumGain = v, v => $"{Math.Round(v * 100)}%");
                Slider("desktop.set_spectrum_fall", "desktop.set_spectrum_fall_help", 0.7, 0.97, 0.01,
                    () => C.SpectrumFall, v => C.SpectrumFall = v, v => $"{Math.Round((0.97 - v) / 0.27 * 100)}%");
                Switch("desktop.set_spectrum_peaks", "desktop.set_spectrum_peaks_help", () => C.SpectrumPeaks, v => C.SpectrumPeaks = v);
                break;

            case "listen":
                ListenRows();
                break;
            case "more":
                MoreRows();
                break;
            case "sound":
                SoundRows();
                break;

            case "side":
                Switch("desktop.set_side_library", "desktop.set_side_library_help", () => C.DesktopQueueLibrary, v => C.DesktopQueueLibrary = v);
                Switch("desktop.set_side_now", "desktop.set_side_now_help", () => C.DesktopQueueNow, v => C.DesktopQueueNow = v);
                Switch("desktop.set_panels_hover", "desktop.set_panels_hover_help", () => C.DesktopPanelsOnHover, v => C.DesktopPanelsOnHover = v);
                Slider("desktop.set_panels_delay", "desktop.set_panels_delay_help", 0.2, 6, 0.1, () => C.DesktopPanelsHideSeconds, v => C.DesktopPanelsHideSeconds = v,
                    v => v.ToString("0.0") + " s", () => changed());
                break;

            case "keys":
                KeyRow(InputAction.Search, "desktop.key_search_help");
                KeyRow(InputAction.SearchLyricsToggle, "desktop.key_lyrics_help");
                KeyRow(InputAction.DesktopMode, "desktop.key_desktop_help");
                KeyRow(InputAction.TvMode, "desktop.key_tv_help");
                KeyRow(InputAction.MiniPlayer, "desktop.key_mini_help");
                KeyRow(InputAction.ScanLibrary, "desktop.key_scan_help");
                // playing, and undoing a tag change (Ctrl+Z) or doing it again (Ctrl+Alt+Z)
                KeyRow(InputAction.DeskVolumeUp, "desktop.key_volume_up_help");
                KeyRow(InputAction.DeskVolumeDown, "desktop.key_volume_down_help");
                KeyRow(InputAction.DeskNext, "desktop.key_next_help");
                KeyRow(InputAction.DeskPrev, "desktop.key_prev_help");
                KeyRow(InputAction.DeskStop, "desktop.key_stop_help");
                KeyRow(InputAction.DeskShuffle, "desktop.key_shuffle_help");
                KeyRow(InputAction.DeskRepeat, "desktop.key_repeat_help");
                KeyRow(InputAction.DeskUndo, "desktop.key_undo_help");
                KeyRow(InputAction.DeskRedo, "desktop.key_redo_help");
                KeyRow(InputAction.DeskSettings, "desktop.key_settings_help");
                // the Tools menu's items (blank until you give one a shortcut)
                foreach (InputAction tool in new[] { InputAction.ToolMusicVideo, InputAction.ToolYoutube, InputAction.ToolEditPlaying, InputAction.ToolGenres, InputAction.ToolStats,
                    InputAction.ToolInbox, InputAction.ToolConvert, InputAction.ToolReviewPage, InputAction.ToolOrganize, InputAction.ToolMoveBack, InputAction.ToolRemovedList, InputAction.ToolChangelog })
                    KeyRow(tool, "desktop.key_tool_help");
                // the quick search's shortcut (anywhere in Windows): pressed, not typed
                ActionRow("settings.quick_hotkey", "settings.quick_hotkey.help", "", () =>
                    ShortcutCapture.Ask(L("settings.quick_hotkey"), C.QuickSearchHotkey, L("shortcut.press_hint"), keys =>
                    {
                        C.QuickSearchHotkey = keys;
                        host.ApplyQuickSearchHotkey();
                        host.SaveConfig();
                        BuildTab();
                    }), () => string.IsNullOrEmpty(C.QuickSearchHotkey) ? L("value.off") : C.QuickSearchHotkey);
                rows.Children.Add(new TextBlock { Text = L("desktop.keys_note"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 20, 0, 0) });
                break;

            case "window":
                Choice("desktop.set_start", "desktop.set_start_help", new[] { ("last", "desktop.start_last"), ("always", "desktop.start_always"), ("never", "desktop.start_never") },
                    () => C.DesktopStart, v => C.DesktopStart = v);
                Switch("desktop.set_toasts", "desktop.set_toasts_help", () => C.DesktopToasts, v => C.DesktopToasts = v);
                Switch("desktop.set_skip_splash", "desktop.set_skip_splash_help", () => C.DesktopSkipSplash, v => C.DesktopSkipSplash = v);
                Switch("desktop.set_small_splash", "desktop.set_small_splash_help", () => C.DesktopSmallSplash, v => C.DesktopSmallSplash = v);
                Switch("desktop.set_in_mini", "desktop.set_in_mini_help", () => C.MiniShowDesktop, v => C.MiniShowDesktop = v);
                Choice("desktop.set_close", "desktop.set_close_help", new[] { ("auto", "desktop.close_auto"), ("exit", "desktop.close_exit"), ("tray", "desktop.close_tray") },
                    () => C.DesktopClose, v => C.DesktopClose = v);
                Choice("settings.resume_song", "settings.resume_song.help", new[] { ("paused", "value.resume_paused"), ("play", "value.resume_play"), ("off", "value.resume_off") },
                    () => C.ResumeSong, v => C.ResumeSong = v);
                Group("desktop.set_group_videos");
                Switch("desktop.set_video_hide_bar", "desktop.set_video_hide_bar_help", () => C.DesktopVideoHideBar, v => C.DesktopVideoHideBar = v);
                Switch("desktop.set_theater", "desktop.set_theater_help", () => C.DesktopTheater, v => C.DesktopTheater = v);
                Choice("desktop.set_video_resume", "desktop.set_video_resume_help", new[] { ("ask", "desktop.video_resume_ask"), ("resume", "desktop.video_resume_resume"), ("start", "desktop.video_resume_start") },
                    () => C.VideoResumeAsk, v => C.VideoResumeAsk = v);
                Switch("desktop.set_videos_by_artist", "desktop.set_videos_by_artist_help", () => C.DesktopVideosByArtist, v => C.DesktopVideosByArtist = v);
                Group("desktop.set_group_updates");
                Switch("settings.whats_new_auto", "settings.whats_new_auto.help", () => C.ShowWhatsNew, v => C.ShowWhatsNew = v);
                ActionRow("settings.whats_new", "settings.whats_new.help", "desktop.whats_new_open", host.ShowWhatsNew);
                break;
        }
    }

    /// <summary>Listening: the stats, Last.fm, Discord and the artist panel's sections.</summary>
    private void ListenRows()
    {
        ActionRow("listen.stats", "listen.stats.help", "stats.open", host.ShowListeningStats);

        Group("listen.group_lastfm");
        Switch("listen.lastfm_scrobble", "listen.lastfm_scrobble.help", () => C.LastFmScrobble, v =>
        {
            C.LastFmScrobble = v;
            if (v && !host.LastFmClient.Connected) { C.LastFmScrobble = false; host.OpenLastFmLogin(); }   // (no login yet: a small card asks for it)
            else if (v) _ = host.LastFmClient.FlushAsync();
        });
        Choice("listen.lastfm_artist", "listen.lastfm_artist.help", new[] { ("track", "listen.lastfm_artist_track"), ("album", "listen.lastfm_artist_album"), ("both", "listen.lastfm_artist_both") },
            () => C.LastFmArtist, v => C.LastFmArtist = v);
        Switch("listen.lastfm_composer", "listen.lastfm_composer.help", () => C.LastFmComposerClassical, v => C.LastFmComposerClassical = v);
        Switch("listen.lastfm_love", "listen.lastfm_love.help", () => C.LastFmLove, v => C.LastFmLove = v);
        if (!Core.Listening.LastFmApp.Present)   // (with the app's own key, only the user name and password are asked)
        {
            TextRow("listen.lastfm_key", "listen.lastfm_key.help", () => C.LastFmKey, v => C.LastFmKey = v.Trim());
            TextRow("listen.lastfm_secret", "listen.lastfm_secret.help", () => C.LastFmSecret, v => C.LastFmSecret = v.Trim());
        }
        if (host.LastFmClient.Connected)
            ActionRow("listen.lastfm_account", "listen.lastfm_account.help", "listen.lastfm_signout", () =>
            {
                host.LastFmClient.SignOut();
                BuildTab();
            }, () => L("listen.lastfm_signout") + "  (" + C.LastFmUser + ")");
        else
        {
            TextRow("listen.lastfm_user", "listen.lastfm_user.help", () => C.LastFmUser, v => C.LastFmUser = v.Trim());
            PasswordRow("listen.lastfm_password", "listen.lastfm_password.help", "listen.lastfm_signin", async password =>
            {
                string problem = await host.LastFmClient.SignInAsync(C.LastFmUser, password);
                host.ShowToast(problem.Length == 0 ? host.Loc.Format("listen.lastfm_signed", C.LastFmUser) : host.Loc.Format("listen.lastfm_failed", problem));
                if (problem.Length == 0) BuildTab();
            });
        }

        Group("listen.group_listenbrainz");
        Switch("listenbrainz.scrobble", "listenbrainz.scrobble.help", () => C.ListenBrainzScrobble, v =>
        {
            C.ListenBrainzScrobble = v;
            if (v && !host.ListenBrainzClient.Connected) { C.ListenBrainzScrobble = false; host.OpenListenBrainzLogin(); }   // (no token yet: a small card asks for it)
            else if (v) _ = host.ListenBrainzClient.FlushAsync();
        });
        if (host.ListenBrainzClient.Connected)
            ActionRow("listenbrainz.account", "listenbrainz.account.help", "listenbrainz.signout", () =>
            {
                host.ListenBrainzClient.SignOut();
                BuildTab();
            }, () => L("listenbrainz.signout") + (C.ListenBrainzUser.Length > 0 ? "  (" + C.ListenBrainzUser + ")" : ""));
        else
            PasswordRow("listenbrainz.token", "listenbrainz.token.help", "listenbrainz.signin", async token =>
            {
                string problem = await host.ListenBrainzClient.SignInAsync(token);
                host.ShowToast(problem.Length == 0 ? host.Loc.Format("listenbrainz.signed", C.ListenBrainzUser) : host.Loc.Format("listenbrainz.failed", problem));
                if (problem.Length == 0) BuildTab();
            });

        Group("listen.group_discord");
        Switch("listen.discord", "listen.discord.help", () => C.DiscordPresence, v =>
        {
            C.DiscordPresence = v;
            if (!v) _ = host.DiscordClient.UpdateAsync("", "", "", false, 0);
        });
        TextRow("listen.discord_id", "listen.discord_id.help", () => C.DiscordAppId, v => C.DiscordAppId = v.Trim());
        TextRow("listen.discord_format", "listen.discord_format.help", () => C.DiscordFormat, v => C.DiscordFormat = v.Trim().Length > 0 ? v.Trim() : "{albumartist} - {title}");
        TextRow("listen.imgur_id", "listen.imgur_id.help", () => C.ImgurClientId, v => C.ImgurClientId = v.Trim());

        Group("listen.group_icons");
        Switch("listen.hide_discord", "listen.hide_discord.help", () => C.HideDiscordIcon, v => C.HideDiscordIcon = v);
        Switch("listen.hide_lastfm", "listen.hide_lastfm.help", () => C.HideLastFmIcon, v => C.HideLastFmIcon = v);
        Switch("listen.hide_listenbrainz", "listen.hide_listenbrainz.help", () => C.HideListenBrainzIcon, v => C.HideListenBrainzIcon = v);

        Group("listen.group_artist");
        Switch("listen.stats_artwork", "listen.stats_artwork.help", () => C.StatsArtwork, v => C.StatsArtwork = v);
        Switch("listen.artist_header", "listen.artist_header.help", () => C.DesktopArtistHeader, v => C.DesktopArtistHeader = v);
        Switch("listen.artist_heart", "listen.artist_heart.help", () => C.ArtistPanelHeart, v => C.ArtistPanelHeart = v);
        Switch("listen.artist_bio", "listen.artist_bio.help", () => C.ArtistPanelBio, v => C.ArtistPanelBio = v);
        Switch("listen.artist_facts", "listen.artist_facts.help", () => C.ArtistPanelFacts, v => C.ArtistPanelFacts = v);
        Switch("listen.artist_credits", "listen.artist_credits.help", () => C.ArtistPanelCredits, v => C.ArtistPanelCredits = v);
        Switch("listen.artist_top", "listen.artist_top.help", () => C.ArtistPanelTop, v => C.ArtistPanelTop = v);
        Switch("listen.artist_covers", "listen.artist_covers.help", () => C.ArtistPanelCovers, v => C.ArtistPanelCovers = v);
    }

    /// <summary>A hidden line (a password) and a button; what is typed is not kept anywhere.</summary>
    private void PasswordRow(string nameKey, string helpKey, string buttonKey, Func<string, Task> submit)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel edit = new() { Margin = new Thickness(0, 8, 0, 0) };
        PasswordBox box = new()
        {
            FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6),
        };
        Border go = new()
        {
            CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand,
            Background = look.AccentBrush, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = L(buttonKey), FontSize = 12.5, FontFamily = look.Font, Foreground = look.Light ? Brushes.White : look.BackgroundBrush },
        };
        async void Send()
        {
            string typed = box.Password;
            box.Clear();
            if (typed.Length > 0) await submit(typed);
        }
        go.MouseLeftButtonUp += (_, _) => Send();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Send(); e.Handled = true; } };
        DockPanel.SetDock(go, Dock.Right);
        edit.Children.Add(go);
        edit.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = look.HoverBrush, Child = box });
        DockPanel.SetDock(edit, Dock.Bottom);
        row.Children.Add(edit);
        row.Children.Add(Label(nameKey, helpKey));
        rows.Children.Add(row);
    }

    /// <summary>A line of text and a Save button.</summary>
    private void TextRow(string nameKey, string helpKey, Func<string> get, Action<string> save)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel edit = new() { Margin = new Thickness(0, 8, 0, 0) };
        TextBox box = new()
        {
            Text = get(), FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 6, 8, 6),
        };
        Border save1 = new()
        {
            CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand,
            Background = look.AccentBrush, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = L("eq.save"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.Light ? Brushes.White : look.BackgroundBrush },
        };
        save1.MouseLeftButtonUp += (_, _) => save(box.Text);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { save(box.Text); e.Handled = true; }
        };
        DockPanel.SetDock(save1, Dock.Right);
        edit.Children.Add(save1);
        edit.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = look.HoverBrush, Child = box });
        DockPanel.SetDock(edit, Dock.Bottom);
        row.Children.Add(edit);
        row.Children.Add(Label(nameKey, helpKey));
        rows.Children.Add(row);
    }

    /// <summary>A value along a line (drag or click; it applies as it moves).</summary>
    private void Slider(string nameKey, string helpKey, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> format, Action? done = null)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ThinSlider slider = new() { Width = 190, VerticalAlignment = VerticalAlignment.Center };
        slider.SetLook(look.DividerBrush, look.AccentBrush, look.AccentBrush);
        TextBlock value = new() { Width = 64, FontSize = 12.5, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        double Snap(double v) => Math.Clamp(Math.Round((min + v * (max - min)) / step) * step, min, max);
        slider.Value = (Math.Clamp(get(), min, max) - min) / (max - min);
        value.Text = format(get());
        slider.Changed += (share, final) =>
        {
            double v = Snap(share);
            set(v);
            value.Text = format(v);
            changed();
            if (final) done?.Invoke();
        };
        right.Children.Add(slider);
        right.Children.Add(value);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(Label(nameKey, helpKey));
        rows.Children.Add(row);
    }

    /// <summary>Settings › Sound (the app's own player).</summary>
    private void SoundRows()
    {
        if (!host.LyricsCanEmbed)
        {
            rows.Children.Add(new TextBlock { Text = L("sound.musicbee"), FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
            return;
        }
        bool own = !C.AudioDriver.StartsWith("vlc", StringComparison.Ordinal);
        Group("sound.group_output");
        Choice("sound.driver", "sound.driver.help", MainWindow.AudioDrivers.Select(d => (d, "sound.driver_" + d)).ToArray(),
            () => C.AudioDriver, v => { C.AudioDriver = v; C.AudioDevice = ""; host.AudioChanged(true); Dispatcher.BeginInvoke(new Action(Build)); }, wide: true);
        string listFor = own ? C.AudioDriver : "wasapi";
        (string, string)[] devices = new[] { ("", "sound.device_default") }
            .Concat(Core.Audio.AudioDevices.For(listFor).Select(d => (d.Id, d.Name.Replace('.', '\u2024')))).ToArray();
        Choice("sound.device", "sound.device.help", devices, () => C.AudioDevice ?? "", v => { C.AudioDevice = v; host.AudioChanged(true); }, wide: true);
        ActionRow("sound.panel", "sound.panel.help", "sound.panel_open", host.OpenAudioPanel);
        if (C.AudioDriver == "asio")
            ActionRow("sound.asio_auto", "sound.asio_auto.help", "sound.asio_auto_run", host.FindAsioSettings);
        if (own)
            Choice("sound.bits", "sound.bits.help", new[] { ("16", "16 bits"), ("24", "24 bits"), ("32", "sound.bits_32") },
                () => C.AudioBits.ToString(), v => { C.AudioBits = int.Parse(v); host.AudioChanged(true); });
        Choice("sound.rate", "sound.rate.help", MainWindow.AudioRates.Select(r => (r.ToString(), r == 0 ? "sound.rate_auto" : (r / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " kHz")).ToArray(),
            () => C.AudioSampleRate.ToString(), v => { C.AudioSampleRate = int.Parse(v); host.AudioChanged(true); }, wide: true);
        Choice("sound.resample", "sound.resample.help", Enumerable.Range(-1, 6).Select(q => (q.ToString(), "sound.resample_" + q)).ToArray(),
            () => C.AudioResampleQuality.ToString(), v => { C.AudioResampleQuality = int.Parse(v); host.AudioChanged(true); }, wide: true);
        Slider("sound.buffer", "sound.buffer.help", 50, 2000, 50, () => C.AudioBufferMs, v => C.AudioBufferMs = (int)v, v => $"{Math.Round(v)} ms", () => host.AudioChanged(true));
        Switch("sound.memory", "sound.memory.help", () => C.AudioLoadToMemory, v => { C.AudioLoadToMemory = v; host.AudioChanged(false); });

        Group("sound.group_channels");
        if (own)
        {
            Choice("sound.channels", "sound.channels.help", new[] { ("auto", "sound.channels_auto"), ("stereo", "sound.channels_stereo"), ("mono", "sound.channels_mono") },
                () => C.AudioChannels, v => { C.AudioChannels = v; host.AudioChanged(true); });
            Choice("sound.upmix", "sound.upmix.help", new[] { ("off", "sound.upmix_off"), ("quad", "sound.upmix_quad"), ("5.1", "sound.upmix_51"), ("7.1", "sound.upmix_71") },
                () => C.AudioUpmix, v => { C.AudioUpmix = v; host.AudioChanged(true); });
        }

        Group("sound.group_crossfade");
        if (own)
        {
            Slider("sound.crossfade", "sound.crossfade.help", 0, 15, 0.5, () => C.CrossfadeSec, v => C.CrossfadeSec = v,
                v => v <= 0 ? L("value.off") : v.ToString("0.#") + " s", () => host.AudioChanged(false));
            Switch("sound.crossfade_albums", "sound.crossfade_albums.help", () => C.CrossfadeKeepAlbums, v => { C.CrossfadeKeepAlbums = v; host.AudioChanged(false); });
            Switch("sound.crossfade_skip", "sound.crossfade_skip.help", () => C.CrossfadeOnSkip, v => { C.CrossfadeOnSkip = v; host.AudioChanged(false); });
        }
        else rows.Children.Add(new TextBlock { Text = L("sound.own_only.help"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });

        Group("sound.group_loudness");
        Choice("settings.replaygain", "sound.replaygain.help", new[] { ("none", "value.replaygain_none"), ("track", "value.replaygain_track"), ("album", "value.replaygain_album") },
            () => C.ReplayGain, v => { C.ReplayGain = v; host.AudioChanged(true); });
        Slider("sound.rg_preamp", "sound.rg_preamp.help", -15, 15, 0.5, () => C.ReplayGainPreamp, v => C.ReplayGainPreamp = v,
            v => (v >= 0 ? "+" : "") + v.ToString("0.#") + " dB", () => host.AudioChanged(true));
        Slider("sound.rg_default", "sound.rg_default.help", -20, 5, 0.5, () => C.ReplayGainDefault, v => C.ReplayGainDefault = v,
            v => v.ToString("0.#") + " dB", () => host.AudioChanged(true));
        Switch("sound.rg_peak", "sound.rg_peak.help", () => C.ReplayGainPeakProtect, v => { C.ReplayGainPeakProtect = v; host.AudioChanged(true); });
        Switch("sound.volume_log", "sound.volume_log.help", () => C.VolumeLog, v => { C.VolumeLog = v; host.AudioChanged(false); });
    }

    /// <summary>
    /// "More": the app's other settings (General, Library, Tags and files, MusicBee, Add-ons, Sharing, Player, Videos,
    /// Advanced), the same as the TV mode's — as submenus: the list of them first, a click opens one (and its own
    /// submenus inside), "‹" goes back. A value: a click moves it on (a right click, back). A tool or list: "Open" takes it
    /// to the TV mode's settings, on that row.
    /// </summary>
    private string? morePage;   // (the submenu open: its group's full title; null: the list)
    private const string MoreSeparator = "  ›  ";

    private void MoreRows()
    {
        List<DesktopSettingGroup> all = host.AllSettings().ToList();
        DesktopSettingGroup? page = morePage == null ? null : all.FirstOrDefault(g => g.Title == morePage);
        if (page == null) morePage = null;

        // the submenus under this page (or the top ones, on the list)
        string prefix = page == null ? "" : page.Title + MoreSeparator;
        List<DesktopSettingGroup> subs = all.Where(g => g.Title.StartsWith(prefix, StringComparison.Ordinal)
            && g.Title.Length > prefix.Length && !g.Title[prefix.Length..].Contains(MoreSeparator)).ToList();

        if (page == null)
            rows.Children.Add(new TextBlock { Text = L("desktop.more_intro"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });
        else
        {
            // ‹ back, and where we are
            string up = page.Title.Contains(MoreSeparator) ? page.Title[..page.Title.LastIndexOf(MoreSeparator, StringComparison.Ordinal)] : "";
            DockPanel back = new() { Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Tag = NotFound };
            back.Children.Add(new TextBlock { Text = "‹  " + (up.Length > 0 ? LastPart(up) : L("desktop.set_group_more")), FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush });
            back.MouseEnter += (_, _) => ((TextBlock)back.Children[0]).Foreground = look.TextBrush;
            back.MouseLeave += (_, _) => ((TextBlock)back.Children[0]).Foreground = look.SecondaryBrush;
            back.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenMore(up.Length > 0 ? up : null, forward: false); };
            rows.Children.Add(back);
            string name = LastPart(page.Title);
            rows.Children.Add(new TextBlock { Text = name, FontSize = 17, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, Margin = new Thickness(0, 2, 0, 2) });
        }

        foreach (DesktopSettingGroup g in subs)
        {
            if (g.Items.Count == 0 && !all.Any(x => x.Title.StartsWith(g.Title + MoreSeparator, StringComparison.Ordinal))) continue;
            string name = g.Title[prefix.Length..];
            DockPanel row = new() { Margin = new Thickness(0, 6, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = NotFound };
            Border box = new() { CornerRadius = new CornerRadius(DesktopLook.R(8)), Padding = new Thickness(12, 9, 10, 9), Background = Brushes.Transparent, Child = row };
            TextBlock arrow = new() { Text = "›", FontSize = 18, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, -2, 0, 0) };
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            row.Children.Add(new TextBlock { Text = name, FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            box.MouseEnter += (_, _) => box.Background = look.HoverBrush;
            box.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
            string title = g.Title;
            box.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenMore(title, forward: true); };
            rows.Children.Add(box);
        }
        if (page == null) return;

        foreach (DesktopSettingItem item in page.Items)
        {
            if (item.Header)
            {
                // (a section inside the page: as the other tabs' rows, not shouted)
                rows.Children.Add(new TextBlock { Text = item.Label, FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 22, 0, 0) });
                rows.Children.Add(new Border { Height = 1, Background = look.DividerBrush, Margin = new Thickness(0, 6, 0, 0) });
                continue;
            }
            DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
            TextBlock valueText = new() { FontSize = 12.5, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
            string Shown()
            {
                try { return item.Open != null ? L("desktop.more_open") : item.Value(); }
                catch { return "—"; }
            }
            valueText.Text = Shown();
            Border button = new()
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 6), Background = look.HoverBrush, Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center, Child = valueText,
                ToolTip = item.Change != null ? L("desktop.more_change_tip") : null,
            };
            button.MouseEnter += (_, _) => button.Background = look.DividerBrush;
            button.MouseLeave += (_, _) => button.Background = look.HoverBrush;
            button.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (item.Open != null) { item.Open(); return; }   // (its menus show over the settings, in this window)
                item.Change?.Invoke(1);
                valueText.Text = Shown();
                changed();
            };
            button.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (item.Change == null) return;
                item.Change(-1);
                valueText.Text = Shown();
                changed();
            };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            text.Children.Add(new TextBlock { Text = item.Label, FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush, TextWrapping = TextWrapping.Wrap });
            if (item.Help.Length > 0)
                text.Children.Add(new TextBlock { Text = item.Help, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(text);
            rows.Children.Add(row);
        }
    }

    // ---- the search: each tab made (and each of More's pages), its rows kept when their texts have every word typed

    private bool searching;

    private void BuildSearch()
    {
        string[] words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string keptTab = tab;
        string? keptMore = morePage;
        List<UIElement> found = new();
        searching = true;
        try
        {
            void Collect(string title)
            {
                List<UIElement> made = rows.Children.Cast<UIElement>().ToList();
                rows.Children.Clear();
                List<UIElement> hits = made.Where(e => e is Panel p && !Equals(p.Tag, NotFound)
                    && words.All(w => TextOf(p).Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
                if (hits.Count == 0) return;
                found.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, found.Count == 0 ? 4 : 22, 0, 0) });
                found.Add(new Border { Height = 1, Background = look.DividerBrush, Margin = new Thickness(0, 6, 0, 0) });
                found.AddRange(hits);
            }
            foreach ((string id, string key, _) in Tabs)
            {
                tab = id;
                if (id == "more")
                {
                    foreach (DesktopSettingGroup g in host.AllSettings())
                    {
                        morePage = g.Title;
                        BuildTab();
                        Collect(L(key) + MoreSeparator + g.Title);
                    }
                    continue;
                }
                BuildTab();
                Collect(L(key));
            }
        }
        finally
        {
            searching = false;
            tab = keptTab;
            morePage = keptMore;
        }
        rows.Children.Clear();
        tabTitle.Text = L("desktop.settings_found");
        if (found.Count == 0)
            rows.Children.Add(new TextBlock { Text = L("desktop.settings_none"), FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 8, 0, 0) });
        foreach (UIElement e in found) rows.Children.Add(e);
    }

    /// <summary>(a row that isn't a setting: More's back link, title, submenus — never a search result)</summary>
    private static readonly object NotFound = new();

    /// <summary>Every text in a row (its name, its help, its choices).</summary>
    private static string TextOf(DependencyObject root)
    {
        System.Text.StringBuilder all = new();
        void Walk(object node)
        {
            if (node is TextBlock t) all.Append(t.Text).Append(' ');
            if (node is DependencyObject d)
                foreach (object child in LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        Walk(root);
        return all.ToString();
    }

    /// <summary>A text box with round corners (the search).</summary>
    private static ControlTemplate RoundBox()
    {
        ControlTemplate t = new(typeof(TextBox));
        FrameworkElementFactory border = new(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        FrameworkElementFactory content = new(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
        content.SetBinding(MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        t.VisualTree = border;
        return t;
    }

    /// <summary>A submenu's own name (its full title's last part: "Library and search  ›  Tabs" → "Tabs").</summary>
    private static string LastPart(string title)
    {
        int at = title.LastIndexOf(MoreSeparator, StringComparison.Ordinal);
        return at < 0 ? title : title[(at + MoreSeparator.Length)..];
    }

    /// <summary>A submenu of "More" opened (null: back to the list), sliding in from the side it comes from.</summary>
    private void OpenMore(string? title, bool forward)
    {
        morePage = title;
        BuildTab();
        scroll.ScrollToTop();
        TranslateTransform move = new(forward ? 24 : -24, 0);
        rows.RenderTransform = move;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        rows.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 24 : -24, 0, Motion.DeskMs(230)) { EasingFunction = ease });
    }

    private void Group(string key)
    {
        rows.Children.Add(new TextBlock
        {
            Text = L(key).ToUpperInvariant(),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = look.Font,
            Foreground = look.AccentBrush,
            Margin = new Thickness(0, 24, 0, 2),
        });
    }

    private StackPanel Label(string nameKey, string helpKey)
    {
        StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        text.Children.Add(new TextBlock { Text = L(nameKey), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush });
        text.Children.Add(new TextBlock { Text = L(helpKey), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return text;
    }

    /// <summary>A choice: round buttons in a round frame (wide: the buttons under the name, for many of them).</summary>
    private void Choice(string nameKey, string helpKey, (string Value, string Key)[] options, Func<string> get, Action<string> set, bool rebuild = false, bool wide = false)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        WrapPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Border frame = new() { CornerRadius = new CornerRadius(16), Background = look.HoverBrush, Padding = new Thickness(3), Child = buttons, VerticalAlignment = VerticalAlignment.Center };
        if (wide)
        {
            DockPanel.SetDock(frame, Dock.Bottom);
            frame.HorizontalAlignment = HorizontalAlignment.Left;
            frame.Margin = new Thickness(0, 8, 0, 0);
        }
        else DockPanel.SetDock(frame, Dock.Right);
        row.Children.Add(frame);
        row.Children.Add(Label(nameKey, helpKey));
        void Paint()
        {
            buttons.Children.Clear();
            foreach ((string value, string key) in options)
            {
                bool on = get() == value;
                Border b = new()
                {
                    CornerRadius = new CornerRadius(13),
                    Padding = new Thickness(12, 5, 12, 5),
                    Background = on ? look.AccentBrush : Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = key.Contains('.') && !char.IsDigit(key[0]) ? L(key) : key,
                        FontSize = 12.5,
                        FontFamily = look.Font,
                        FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.SecondaryBrush,
                    },
                };
                if (!on)
                {
                    b.MouseEnter += (_, _) => b.Background = look.HoverBrush;
                    b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
                }
                string chosen = value;
                b.MouseLeftButtonUp += (_, _) =>
                {
                    if (get() == chosen) return;
                    set(chosen);
                    if (rebuild)
                    {
                        // (shapes everything in the window: the window is made again, the settings open here again)
                        host.SaveConfig();
                        host.RebuildDesktop(tab);
                        return;
                    }
                    Paint();
                    changed();
                };
                buttons.Children.Add(b);
            }
        }
        Paint();
        rows.Children.Add(row);
    }

    // ---- shortcuts: a click, then the key (Esc: never mind); a right click: back to the default
    private InputAction? capturing;

    /// <summary>A shortcut is being chosen: the next key is for it.</summary>
    public bool CapturingKey => capturing != null;

    public void CaptureKey(Key key, ModifierKeys mods)
    {
        if (capturing is not InputAction action) return;
        if (InputMap.IsModifierKey(key)) return;
        capturing = null;
        if (key != Key.Escape)
        {
            host.Input.SetBinding(action, pad: false, InputMap.KeyString(key, mods));
            host.Input.SaveTo(C);
            host.SaveConfig();
        }
        BuildTab();
    }

    private void KeyRow(InputAction action, string helpKey)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        bool waiting = capturing == action;
        IReadOnlyList<string> keys = host.Input.KeysOf(action);
        Border field = new()
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 5, 14, 5),
            MinWidth = 110,
            Background = waiting ? look.AccentBrush : look.HoverBrush,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L("desktop.key_hint"),
            Child = new TextBlock
            {
                Text = waiting ? L("desktop.key_press") : keys.Count > 0 ? string.Join("  /  ", keys) : "—",
                FontSize = 12.5, FontFamily = look.Font, TextAlignment = TextAlignment.Center,
                Foreground = waiting ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
                FontWeight = waiting ? FontWeights.SemiBold : FontWeights.Normal,
            },
        };
        field.MouseLeftButtonUp += (_, _) =>
        {
            capturing = capturing == action ? null : action;
            BuildTab();
        };
        field.MouseRightButtonUp += (_, e) =>
        {
            capturing = null;
            host.Input.ResetAction(action);
            host.Input.SaveTo(C);
            host.SaveConfig();
            BuildTab();
            e.Handled = true;
        };
        DockPanel.SetDock(field, Dock.Right);
        row.Children.Add(field);
        StackPanel text = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        text.Children.Add(new TextBlock { Text = L("action." + action), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush });
        text.Children.Add(new TextBlock { Text = L(helpKey), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(text);
        rows.Children.Add(row);
    }

    /// <summary>A row with a round button that does something (opens a card...).</summary>
    private void ActionRow(string nameKey, string helpKey, string buttonKey, Action act, Func<string>? buttonText = null)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        Border button = new()
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 5, 16, 6),
            Background = look.HoverBrush,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = buttonText?.Invoke() ?? L(buttonKey), FontSize = 12.5, FontFamily = look.Font, Foreground = look.TextBrush },
        };
        button.MouseEnter += (_, _) => button.Background = look.DividerBrush;
        button.MouseLeave += (_, _) => button.Background = look.HoverBrush;
        button.MouseLeftButtonUp += (_, _) => act();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(Label(nameKey, helpKey));
        rows.Children.Add(row);
    }

    /// <summary>A switch: a round track, its round knob sliding across.</summary>
    private void Switch(string nameKey, string helpKey, Func<bool> get, Action<bool> set)
    {
        DockPanel row = new() { Margin = new Thickness(0, 12, 0, 0) };
        Border track = new() { Width = 42, Height = 24, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
        TranslateTransform slide = new();
        Border knob = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0), RenderTransform = slide };
        track.Child = knob;
        void Paint(bool animate)
        {
            bool on = get();
            track.Background = on ? look.AccentBrush : look.DividerBrush;
            knob.Background = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.SecondaryBrush;
            double x = on ? 18 : 0;
            if (animate) slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, Motion.DeskMs(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else
            {
                slide.BeginAnimation(TranslateTransform.XProperty, null);
                slide.X = x;
            }
        }
        track.MouseLeftButtonUp += (_, _) =>
        {
            set(!get());
            Paint(true);
            changed();
        };
        Paint(false);
        DockPanel.SetDock(track, Dock.Right);
        row.Children.Add(track);
        row.Children.Add(Label(nameKey, helpKey));
        rows.Children.Add(row);
    }
}
