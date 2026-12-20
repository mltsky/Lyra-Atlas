using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's Now Playing: the cover large at the left; at the right the song (title, artist, album · year), then
/// its synced lyrics or the artist's biography (two tabs). A click on the artist or the album opens them in the library.
/// Under the biography, the artist's pictures (a small gallery): a click shows one large (with ← → to the others), and
/// its menu (right click, or the buttons on the large one) makes it the artist's photo or background, or bans it.
/// </summary>
public sealed class NowPlayingView : Grid
{
    private readonly IDesktopHost host;
    private DesktopLook look;
    private ScreenTheme? lyricsTheme;

    private readonly Border cover = new() { CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock title = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock artist = new() { FontSize = 18, Cursor = Cursors.Hand, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock album = new() { FontSize = 14, Cursor = Cursors.Hand, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock lyricsTab = new() { FontSize = 14, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 20, 0) };
    private readonly TextBlock bioTab = new() { FontSize = 14, Cursor = Cursors.Hand };
    private readonly MiniLyricsView lyrics = new() { LineSize = 20, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Brush lyricsFade;

    // ---- the biography
    private readonly DeskScrollViewer bioScroll = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border bioPhoto = new() { Width = 96, Height = 96, CornerRadius = new CornerRadius(48), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock bioName = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock bioSource = new() { FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock bioText = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new Thickness(0, 14, 24, 24) };
    private string? bioArtist;
    private string bioAlbum = "";
    private int bioVersion;

    // ---- the artist's pictures, under the biography
    private readonly TextBlock galleryHead = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 8), Visibility = Visibility.Collapsed };
    private readonly WrapPanel gallery = new() { Margin = new Thickness(0, 0, 18, 28) };
    private List<ArtistService.PictureCandidate> pictures = new();
    private int firstBanned = -1;   // where the banned ones start in that list (-1: none shown)
    private readonly Grid viewer = new() { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xE0, 0, 0, 0)) };
    private readonly Border viewerPicture = new() { Margin = new Thickness(60, 40, 60, 90), CornerRadius = new CornerRadius(12) };
    private readonly StackPanel viewerButtons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 30) };
    private readonly TextBlock viewerLabel = new() { FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 74) };
    private int viewerIndex = -1;

    private ImageSource? shownCover;
    private TrackInfo? shownTrack;

    /// <summary>A click on the artist (its albums in the library) or the album (opened in the library).</summary>
    public event Action<string>? OpenArtist;
    public event Action<string>? OpenAlbumOf;

    public NowPlayingView(IDesktopHost host, DesktopLook look)
    {
        this.host = host;
        this.look = look;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        Margin = new Thickness(36, 24, 36, 24);

        // the left: the cover, the song below it
        StackPanel left = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        left.Children.Add(cover);
        StackPanel song = new() { Margin = new Thickness(0, 20, 0, 0) };
        songBlock = song;
        song.Children.Add(title);
        song.Children.Add(artist);
        song.Children.Add(album);
        left.Children.Add(song);
        Children.Add(left);

        Grid right = new() { Margin = new Thickness(40, 0, 0, 0) };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        SetColumn(right, 1);
        Children.Add(right);
        artist.MouseLeftButtonUp += (_, _) => { if (host.CurrentTrack is TrackInfo t && t.Artist.Length > 0) OpenArtist?.Invoke(t.Artist); };
        album.MouseLeftButtonUp += (_, _) => { if (host.CurrentTrack is TrackInfo t) OpenAlbumOf?.Invoke(t.Url); };

        StackPanel tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 4) };
        tabs.Children.Add(lyricsTab);
        tabs.Children.Add(bioTab);
        // the lyrics' options: sync them, edit or re-sync synced ones (as the TV mode's lyrics options)
        lyricsMore = new DeskButton("more", 15, look.SecondaryBrush, padding: 4, tooltip: host.Loc["lyrics_ed.options"]) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0) };
        lyricsMore.Click += () => ShowLyricsMenu(lyricsMore);
        tabs.Children.Add(lyricsMore);
        lyrics.MouseRightButtonUp += (_, e) => { ShowLyricsMenu(lyrics); e.Handled = true; };
        SetRow(tabs, 0);
        right.Children.Add(tabs);
        lyricsTab.MouseLeftButtonUp += (_, _) => SetTab("lyrics");
        bioTab.MouseLeftButtonUp += (_, _) => SetTab("bio");

        // the lyrics fade out at the top and the bottom
        LinearGradientBrush mask = new() { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.14));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 0.86));
        mask.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        mask.Freeze();
        lyricsFade = mask;
        lyrics.OpacityMask = mask;
        SetRow(lyrics, 2);
        right.Children.Add(lyrics);

        StackPanel bioHead = new() { Orientation = Orientation.Horizontal };
        StackPanel bioNames = new() { VerticalAlignment = VerticalAlignment.Center };
        bioNames.Children.Add(bioName);
        bioNames.Children.Add(bioSource);
        bioHead.Children.Add(bioPhoto);
        bioHead.Children.Add(bioNames);
        // a soundtrack: a second picture beside the photo, to switch between the artist and the game, film or show it's from
        titleSwitch = new Border
        {
            Width = 44, Height = 44, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
            CornerRadius = new CornerRadius(DesktopLook.R(8)), BorderThickness = new Thickness(1.5), Visibility = Visibility.Collapsed,
        };
        titleSwitch.MouseLeftButtonUp += (_, e) =>
        {
            // classical: the composer and who plays it; otherwise the artist and the title it's from
            if (ClassicalPair().Composer.Length > 0) host.Config.DesktopBioPerformer = !host.Config.DesktopBioPerformer;
            else host.Config.DesktopBioTitle = !host.Config.DesktopBioTitle;
            host.SaveConfig();
            string again = bioArtist ?? "";
            bioArtist = null;
            LoadBio(again);
            DeskAnim.SlideIn(bioScroll, 18);   // (the other page slides in)
            e.Handled = true;
        };
        bioHead.Children.Add(titleSwitch);
        StackPanel bioBody = new();
        bioBody.Children.Add(bioHead);
        bioBody.Children.Add(bioText);
        bioBody.Children.Add(galleryHead);
        bioBody.Children.Add(gallery);
        bioScroll.Content = bioBody;
        SetRow(bioScroll, 2);
        right.Children.Add(bioScroll);

        // a picture large, over the whole view (a click outside it, Esc or ✕ closes; ← → the others)
        viewerPicture.MouseLeftButtonUp += (_, e) => e.Handled = true;
        viewer.Children.Add(viewerPicture);
        viewer.Children.Add(viewerLabel);
        viewer.Children.Add(viewerButtons);
        viewer.MouseLeftButtonUp += (_, _) => CloseViewer();
        viewer.Focusable = true;
        viewer.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) CloseViewer();
            else if (e.Key == Key.Left) ShowPicture(viewerIndex - 1);
            else if (e.Key == Key.Right) ShowPicture(viewerIndex + 1);
            else return;
            e.Handled = true;
        };
        SetColumnSpan(viewer, 2);
        Children.Add(viewer);

        SizeChanged += (_, _) => SizeCover();
        Restyle(look);
    }

    private void SizeCover()
    {
        // (room left below it for the song's three lines) the picture's own shape: a square cover, a wide video poster or
        // frame, an upright film poster, all whole, inside the same room
        double room = Math.Max(120, Math.Min(ActualHeight - 140, ActualWidth * 0.42));
        double aspect = shownCover is ImageSource img && img.Height > 0 ? Math.Clamp(img.Width / img.Height, 0.5, 2.4) : 1;
        double maxW = Math.Max(120, ActualWidth * 0.46);
        double w = aspect >= 1 ? Math.Min(maxW, room * aspect) : room * aspect;
        double h = w / aspect;
        cover.Width = w;
        cover.Height = h;
        songBlock.Width = Math.Max(room, w);   // (the song's lines as wide as the picture above them)
    }

    private readonly StackPanel songBlock;

    private void PaintCover()
    {
        ImageSource? shown = shownCover;
        Brush next = shown != null ? new ImageBrush(shown) { Stretch = Stretch.UniformToFill } : look.HoverBrush;
        SizeCover();   // (its own shape)
        cover.Background = next;
        cover.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.4, 1, Motion.DeskMs(260)));
    }

    public void Restyle(DesktopLook newLook)
    {
        look = newLook;
        title.Foreground = look.TextBrush;
        title.FontFamily = look.TitleFont;
        artist.Foreground = look.SecondaryBrush;
        artist.FontFamily = look.Font;
        album.Foreground = look.DimBrush;
        album.FontFamily = look.Font;
        bioName.Foreground = look.TextBrush;
        bioName.FontFamily = look.TitleFont;
        bioSource.Foreground = look.DimBrush;
        bioSource.FontFamily = look.Font;
        bioText.Foreground = look.SecondaryBrush;
        bioText.FontFamily = look.Font;
        galleryHead.Foreground = look.DimBrush;
        galleryHead.FontFamily = look.Font;
        galleryHead.Text = look.Tab(host.Loc["desktop.artist_pictures"]);
        bioPhoto.Background ??= look.HoverBrush;
        if (cover.Background == null || shownCover == null) cover.Background = look.HoverBrush;
        cover.CornerRadius = new CornerRadius(DesktopLook.R(10));
        bioScroll.BarBrush = look.SecondaryBrush;
        title.Effect = null;
        cover.Effect = look.Light ? null : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.45, Color = Colors.Black };

        // the lyrics in the look's colors (the theme's fonts and shapes otherwise)
        ScreenTheme b = host.Style;
        lyricsTheme = new ScreenTheme(look.Text, look.Secondary, look.Dim, look.Accent, look.Font, b.ArtistShape, b.Def, b.Look, titleFont: look.TitleFont, ui: b.Ui);
        // the line sung: in the accent or white (Settings › Now playing), glowing when asked; the others fainter
        AppConfig c = host.Config;
        Color sung = c.DesktopLyricsWhite ? (look.Light ? look.Text : Colors.White) : look.Accent;
        lyrics.Highlight = c.DesktopLyricsWhite ? DesktopLook.Frozen(sung) : look.AccentBrush;
        lyrics.DimScale = 0.6;
        if (c.DesktopLyricsGlow)
        {
            System.Windows.Media.Effects.DropShadowEffect glow = new() { Color = sung, BlurRadius = 18, ShadowDepth = 0, Opacity = look.Light ? 0.5 : 0.9 };
            glow.Freeze();
            lyrics.HighlightEffect = glow;
        }
        else lyrics.HighlightEffect = null;
        lyrics.LineSize = Math.Clamp(host.Config.DesktopLyricsSize, 12, 40);
        lyrics.NoAutoScroll = host.Config.LyricsNoAutoScroll;   // lyrics with no times stay put (the wheel moves them)
        lyrics.Restyle(lyricsTheme);
        PaintTabs();
        shownTrack = null;
        bioArtist = null;
    }

    private void SetTab(string tab)
    {
        bool changed = host.Config.DesktopNowTab != tab;
        host.Config.DesktopNowTab = tab;
        host.SaveConfig();
        PaintTabs();
        Update();
        // (the tab's page slides in from its side: the biography from the right, the lyrics from the left)
        if (changed) DeskAnim.SlideIn(BioShown ? bioScroll : lyrics, BioShown ? 26 : -26);
    }

    /// <summary>The biography is shown: chosen, or a video playing (a video has no lyrics: its tab is hidden then).</summary>
    private bool BioShown => host.Config.DesktopNowTab == "bio" || shownVideo != null;

    private void PaintTabs()
    {
        bool bio = BioShown;
        lyricsTab.Visibility = shownVideo != null ? Visibility.Collapsed : Visibility.Visible;
        lyricsMore.Visibility = shownVideo != null || bio ? Visibility.Collapsed : Visibility.Visible;
        lyricsTab.Text = look.Tab(host.Loc["desktop.lyrics"]);
        bioTab.Text = look.Tab(host.Loc["desktop.biography"]);
        foreach ((TextBlock tab, bool on) in new[] { (lyricsTab, !bio), (bioTab, bio) })
        {
            tab.Foreground = on ? look.TextBrush : look.DimBrush;
            tab.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            tab.FontFamily = look.TitleFont;
            tab.TextDecorations = null;
            tab.Effect = on ? look.Glow : null;
        }
        lyrics.Visibility = bio ? Visibility.Collapsed : Visibility.Visible;
        bioScroll.Visibility = bio ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The song, the cover, the line sung (10 times a second while shown).</summary>
    private bool videoNeedsFrame;
    private readonly DeskButton lyricsMore;

    /// <summary>The lyrics editor asked for (the window opens it): sync, re-sync or edit the song playing's lyrics.</summary>
    public event Action<DesktopLyricsEditor.Mode>? EditLyrics;

    private void ShowLyricsMenu(UIElement anchor)
    {
        if (host.CurrentTrack is null || shownVideo != null) return;
        HtpcPlayer.Lyrics.LyricsDoc? doc = host.CurrentLyrics;
        List<DeskMenu.Item> items = new();
        // the words themselves can always be edited or pasted — with lyrics, without, timed or not
        items.Add(new(host.Loc[doc is { Lines.Count: > 0 } ? "sync.menu_edit" : "lyrics_ed.paste_menu"], () => EditLyrics?.Invoke(DesktopLyricsEditor.Mode.Edit)));
        if (doc is { IsSynced: true } && doc.Lines.Count > 0)
            items.Add(new(host.Loc["sync.menu_resync"], () => EditLyrics?.Invoke(DesktopLyricsEditor.Mode.Resync)));
        else if (doc is { Lines.Count: > 0 })
            items.Add(new(host.Loc["sync.menu_item"], () => EditLyrics?.Invoke(DesktopLyricsEditor.Mode.Sync)));
        // its lyrics shared on LRCLIB (asked first: it's public)
        if (doc is { Lines.Count: > 0 })
        {
            string shareUrl = host.CurrentTrack!.Url;
            items.Add(new(host.Loc["lyr.share"], () => host.ShareLyrics(shareUrl), "lyrics"));
        }
        if (host.CurrentTrack?.Url is { Length: > 0 } nowUrl)
            items.Add(new(host.Loc["lyr.none_mark"] + (NoLyricsMarks.Has(nowUrl) ? "\t✓" : ""),
                () => host.SetNoLyrics(nowUrl, !NoLyricsMarks.Has(nowUrl)), "ban"));
        // romanized lyrics: how they show (off → under each line → only them), and keeping them
        if (doc is { Lines.Count: > 0 } && doc.Lines.Any(l => Romanizer.NeedsRomanization(l.Text)))
        {
            AppConfig c = host.Config;
            string shown = host.Loc[!c.RomanizeLyrics ? "value.off" : c.RomanizeLyricsOnly ? "value.roman_only" : "value.roman_under"];
            items.Add(DeskMenu.Item.Line);
            items.Add(new(host.Loc["settings.romanize_lyrics"] + ":  " + shown, () =>
            {
                int now = !c.RomanizeLyrics ? 0 : c.RomanizeLyricsOnly ? 2 : 1;
                int to = (now + 1) % 3;
                c.RomanizeLyrics = to != 0;
                c.RomanizeLyricsOnly = to == 2;
                host.SaveConfig();
                host.ApplyLyricsRoman();
            }, "tools"));
            string url = host.CurrentTrack!.Url;
            HtpcPlayer.Lyrics.LyricsDoc lines = doc;
            items.Add(new(host.Loc["roman.lyrics_second"], () =>
            {
                string? failed = LyricsRoman.SaveSidecar(url, lines);
                host.ShowToast(failed == null ? host.Loc["roman.lyrics_saved"] : host.Loc.Format("sync.save_failed", failed));
                host.ApplyLyricsRoman();
            }, "book"));
            items.Add(new(host.Loc["roman.lyrics_replace"], () =>
            {
                string text = LyricsRoman.Romanized(lines, out int missing);
                if (missing > 0) host.ShowToast(host.Loc.Format("roman.lyrics_missing", missing));
                List<DeskMenu.Item> how = new[] { "lrc", "embed", "both" }
                    .Where(m => m == "lrc" || host.LyricsCanEmbed)
                    .Select(m => new DeskMenu.Item(host.Loc["lyr.save_" + m], () => host.SaveLyricsText(url, text, m, () => { }))).ToList();
                DeskMenu.Show(anchor, look, how);
            }, "repeat"));
        }
        DeskMenu.Show(anchor, look, items);
    }
    private HtpcVideo.VideoItem? shownVideo;   // a video playing: it is what's shown (its artist's biography too)
    private bool forceSong;

    /// <summary>A video playing: its title, its artist (or show), its poster; the biography is its artist's.</summary>
    private void UpdateVideo(HtpcVideo.VideoItem v)
    {
        if (!ReferenceEquals(v, shownVideo))
        {
            shownVideo = v;
            PaintTabs();   // (the lyrics tab steps aside)
            title.Text = host.VideoTitle(v);
            artist.Text = v.Artist ?? v.Show ?? "";
            List<string> parts = new() { "▶ " + host.Loc["desktop.video_playing"] };
            if (v.Show != null && v.Season is int season) parts.Add($"S{season:00}E{v.Episode ?? 0:00}");
            if (v.Year is int y) parts.Add(y.ToString());
            album.Text = string.Join("  ·  ", parts);
            shownCover = null;
            PaintCover();
            string? file = v.Poster ?? v.Fanart;
            videoNeedsFrame = string.IsNullOrEmpty(file) || !System.IO.File.Exists(file);
            if (!videoNeedsFrame)
                _ = Task.Run(() =>
                {
                    try
                    {
                        System.Windows.Media.Imaging.BitmapSource image = ImageTools.DecodeAny(System.IO.File.ReadAllBytes(file!), 900);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!ReferenceEquals(shownVideo, v)) return;
                            shownCover = image;
                            PaintCover();
                        }));
                    }
                    catch
                    {
                        // the poster can't be read: a frame of the video instead
                        Dispatcher.BeginInvoke(new Action(() => { if (ReferenceEquals(shownVideo, v)) videoNeedsFrame = true; }));
                    }
                });
        }
        // no poster (a DVD often has none): a frame of the video, once it has one
        if (videoNeedsFrame && host.VideoFrame() is System.Windows.Media.Imaging.BitmapSource frame)
        {
            videoNeedsFrame = false;
            shownCover = frame;
            PaintCover();
        }
        string name = BioNameNow(v.Artist ?? "");
        if (name != bioArtist || ((host.CurrentTrack?.Album ?? "") != bioAlbum && PlayingTitle() != null)) { bioAlbum = host.CurrentTrack?.Album ?? ""; LoadBio(name); }
    }

    public void Update()
    {
        if (host.PlayingVideo is HtpcVideo.VideoItem video)
        {
            UpdateVideo(video);
            return;
        }
        if (shownVideo != null)
        {
            // the video closed: the song again
            shownVideo = null;
            forceSong = true;
            shownCover = null;
            PaintTabs();
        }
        TrackInfo? t = host.CurrentTrack;
        if (!ReferenceEquals(t, shownTrack) || forceSong)
        {
            forceSong = false;
            shownTrack = t;
            title.Text = t == null ? host.Loc["np.nothing"] : (string.IsNullOrWhiteSpace(t.Title) ? System.IO.Path.GetFileNameWithoutExtension(t.Url) : t.Title);
            artist.Text = t?.Artist ?? "";
            List<string> parts = new();
            // classical: the work and its part first ("St Matthew Passion  ·  Part One"), then the album when it's another name
            string workLine = t == null ? "" : host.Library.WorkLineOf(t.Url);
            if (workLine.Length > 0) parts.Add(workLine);
            if (!string.IsNullOrWhiteSpace(t?.Album) && !workLine.StartsWith(t!.Album, StringComparison.OrdinalIgnoreCase)) parts.Add(t!.Album);
            // (only the year of a full date)
            if (!string.IsNullOrWhiteSpace(t?.Year)) parts.Add(t!.Year.Length >= 4 && t.Year[..4].All(char.IsDigit) ? t.Year[..4] : t.Year);
            album.Text = string.Join("  ·  ", parts);
        }
        ImageSource? art = host.CurrentCover;
        if (!ReferenceEquals(art, shownCover))
        {
            shownCover = art;
            PaintCover();
        }

        if (host.Config.DesktopNowTab == "bio")
        {
            string name = BioNameNow(t?.Artist ?? "");
            if (name != bioArtist || ((host.CurrentTrack?.Album ?? "") != bioAlbum && PlayingTitle() != null)) { bioAlbum = host.CurrentTrack?.Album ?? ""; LoadBio(name); }
            return;
        }
        if (lyricsTheme != null) lyrics.EnsureTheme(lyricsTheme);
        lyrics.Italic = host.Config.DesktopLyricsItalic;
        lyrics.ThreeLines = host.Config.DesktopLyricsThree;
        lyrics.OpacityMask = host.Config.DesktopLyricsThree ? null : lyricsFade;
        lyrics.Update(host.CurrentLyrics, host.PositionMs, host.DurationMs, host.Loc, true);
    }

    private Border titleSwitch = null!;

    /// <summary>The soundtrack playing: what it's from (its title's details, found online), or null.</summary>
    private SoundtrackTitle? PlayingTitle()
    {
        TrackInfo? t = host.CurrentTrack;
        if (t == null || t.Album.Length == 0) return null;   // (only soundtracks have a title's details)
        return host.Library.TitleInfoOf(t.Album);
    }

    /// <summary>
    /// Classical: the other side of the switch — who plays it (the orchestra, else the conductor, else the performer),
    /// when that is not the composer whose page is shown. Empty: nothing to switch to.
    /// </summary>
    private (string Composer, string Performer) ClassicalPair()
    {
        TrackInfo? t = host.CurrentTrack;
        if (t == null || host.Library.Find(t.Url) is not LibTrack song || song.Category != "classical") return ("", "");
        string composer = song.Composer.Trim().Length > 0 ? song.Composer.Trim() : t.Artist.Trim();
        string performer = new[] { song.Orchestra, song.Conductor, song.Artist }
            .Select(x => (x ?? "").Trim())
            .FirstOrDefault(x => x.Length > 0 && !string.Equals(x, composer, StringComparison.OrdinalIgnoreCase)) ?? "";
        return composer.Length > 0 && performer.Length > 0 ? (composer, performer) : ("", "");
    }

    /// <summary>Whose page the biography shows now: the artist, or — classical — the composer or who plays it.</summary>
    private string BioNameNow(string artist)
    {
        (string composer, string performer) = ClassicalPair();
        return composer.Length > 0
            ? ArtistService.BioName(host.Config.DesktopBioPerformer ? performer : composer)
            : ArtistService.BioName(artist);
    }

    private static ImageBrush? PictureOf(string? file, int size)
    {
        try
        {
            return string.IsNullOrEmpty(file) || !System.IO.File.Exists(file) ? null
                : new ImageBrush(ImageTools.DecodeAny(System.IO.File.ReadAllBytes(file), size)) { Stretch = Stretch.UniformToFill };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The artist's photo on the switch (while the title's page shows).</summary>
    private async System.Threading.Tasks.Task ArtistOnSwitchAsync(string name, bool forPair = false)
    {
        try
        {
            string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
            System.Windows.Media.Imaging.BitmapSource? photo = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
            if (photo != null && (forPair || (host.Config.DesktopBioTitle && bioArtist == name)))
                titleSwitch.Background = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception ex)
        {
            CrashLog.Mark("bio switch photo: " + ex.Message);
        }
    }

    private async void LoadBio(string name)
    {
        // classical: the switch between the composer and who plays it (the orchestra, the conductor), as soundtracks switch
        // between the artist and the game or film
        (string composer, string performer) = ClassicalPair();
        if (composer.Length > 0)
        {
            bool showPerformer = host.Config.DesktopBioPerformer;
            name = ArtistService.BioName(showPerformer ? performer : composer);
            titleSwitch.Visibility = Visibility.Visible;
            titleSwitch.BorderBrush = look.AccentBrush;
            titleSwitch.CornerRadius = new CornerRadius(22);
            titleSwitch.Background = look.HoverBrush;
            titleSwitch.ToolTip = showPerformer ? composer : performer;
            _ = ArtistOnSwitchAsync(ArtistService.BioName(showPerformer ? composer : performer), forPair: true);
        }
        // a soundtrack: the switch between the artist and the title it's from; showing the title: its name, year, kind, studio, story
        SoundtrackTitle? title = PlayingTitle();
        if (composer.Length == 0) titleSwitch.Visibility = title != null ? Visibility.Visible : Visibility.Collapsed;
        if (composer.Length > 0) title = null;
        if (title != null)
        {
            bool showTitle = host.Config.DesktopBioTitle;
            titleSwitch.BorderBrush = look.AccentBrush;
            titleSwitch.ToolTip = host.Loc[showTitle ? "desktop.bio_show_artist" : "desktop.bio_show_title"];
            // (showing the title: the switch is the artist — their photo, round as the artists' are; showing the artist: the title's art)
            titleSwitch.CornerRadius = new CornerRadius(showTitle ? 22 : DesktopLook.R(8));
            titleSwitch.Background = showTitle ? look.HoverBrush : PictureOf(title.Cover, 120) ?? look.HoverBrush;
            if (showTitle && name.Length > 0) _ = ArtistOnSwitchAsync(name);
            if (showTitle)
            {
                bioArtist = name;
                ++bioVersion;
                bioName.Text = title.Title;
                bioSource.Text = string.Join("  ·  ", new[] { title.Year, title.Kind, title.Studio }.Where(x => !string.IsNullOrWhiteSpace(x)));
                bioText.Text = string.IsNullOrWhiteSpace(title.Description) ? host.Loc["bio.none"] : title.Description;
                bioPhoto.Background = PictureOf(title.Cover, 240) ?? (host.CurrentCover is ImageSource cc ? new ImageBrush(cc) { Stretch = Stretch.UniformToFill } : look.HoverBrush);
                gallery.Children.Clear();
                galleryHead.Visibility = Visibility.Collapsed;
                pictures = new();
                bioScroll.ScrollToTop();
                return;
            }
        }

        bioArtist = name;
        int mine = ++bioVersion;
        bioName.Text = name.Length == 0 ? host.Loc["np.unknown_artist"] : name;
        bioSource.Text = "";
        bioText.Text = name.Length == 0 ? host.Loc["bio.none"] : host.Loc["bio.loading"];
        bioPhoto.Background = host.CurrentCover is ImageSource c ? new ImageBrush(c) { Stretch = Stretch.UniformToFill } : look.HoverBrush;
        bioScroll.ScrollToTop();
        gallery.Children.Clear();
        galleryHead.Visibility = Visibility.Collapsed;
        pictures = new();
        if (name.Length == 0) return;
        try
        {
            string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
            ArtistData? data = await host.Artists.GetAsync(name, language, host.Config.AudioDbKey);
            if (mine != bioVersion) return;
            bioText.Text = string.IsNullOrWhiteSpace(data?.Bio) ? host.Loc["bio.none"] : data!.Bio!;
            bioSource.Text = host.Config.ShowBioSource && !string.IsNullOrWhiteSpace(data?.BioSource) ? data!.BioSource : "";
            // the same photo as everywhere else (the artists' list, the TV mode): the chosen one first, then the site's
            System.Windows.Media.Imaging.BitmapSource? photo = await host.Artists.GetThumbAsync(name, language, host.Config.AudioDbKey);
            if (mine != bioVersion) return;
            photo ??= data?.Thumb;
            if (photo != null) bioPhoto.Background = new ImageBrush(photo) { Stretch = Stretch.UniformToFill };
            _ = LoadGalleryAsync(name, mine, language, false);
        }
        catch (Exception ex)
        {
            CrashLog.Write("desktop mode: biography", ex);
            if (mine == bioVersion) bioText.Text = host.Loc["bio.none"];
        }
    }

    // ================================================================ the artist's pictures

    private async Task LoadGalleryAsync(string name, int version, string language, bool refresh)
    {
        try
        {
            List<ArtistService.PictureCandidate> found = await host.Artists.GetGalleryAsync(name, language, host.Config.AudioDbKey, refresh: refresh);
            if (version != bioVersion) return;
            // the kept ones first, then the banned ones at the end (faded, with "Allow it again"), unless they are hidden
            List<ArtistService.PictureCandidate> keep = found.Where(p => !ArtistService.IsBanned(name, p.Label, p.Bytes)).ToList();
            List<ArtistService.PictureCandidate> banned = host.Config.ShowBannedPictures
                ? found.Where(p => ArtistService.IsBanned(name, p.Label, p.Bytes)).ToList()
                : new List<ArtistService.PictureCandidate>();
            firstBanned = banned.Count > 0 ? keep.Count : -1;
            pictures = keep.Concat(banned).ToList();
            FillGallery();
        }
        catch (Exception ex)
        {
            CrashLog.Write("desktop mode: artist pictures", ex);
        }
    }

    private void FillGallery()
    {
        gallery.Children.Clear();
        galleryHead.Visibility = pictures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < pictures.Count; i++)
        {
            int index = i;
            ArtistService.PictureCandidate pic = pictures[i];
            bool banned = firstBanned >= 0 && i >= firstBanned;
            Border tile = new()
            {
                Width = 78, Height = 78, CornerRadius = new CornerRadius(DesktopLook.R(10)), Margin = new Thickness(0, 0, 8, 8),
                Background = look.HoverBrush, Cursor = Cursors.Hand, ToolTip = host.Config.GallerySource ? pic.Label : null,
                BorderBrush = look.DividerBrush, BorderThickness = new Thickness(1),
            };
            _ = Task.Run(() =>
            {
                try
                {
                    System.Windows.Media.Imaging.BitmapSource image = ImageTools.Decode(pic.Bytes, 160);
                    Dispatcher.BeginInvoke(new Action(() => tile.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill }));
                }
                catch
                {
                    // (a picture that doesn't read: its frame stays empty)
                }
            });
            if (banned) tile.Opacity = 0.4;   // banned: still there, faded, until it is allowed again
            tile.MouseEnter += (_, _) => tile.BorderBrush = look.AccentBrush;
            tile.MouseLeave += (_, _) => tile.BorderBrush = look.DividerBrush;
            tile.MouseLeftButtonUp += (_, e) => { ShowPicture(index); e.Handled = true; };
            tile.MouseRightButtonUp += (_, e) => { DeskMenu.Show(tile, look, PictureMenu(index)); e.Handled = true; };
            gallery.Children.Add(tile);
        }
    }

    /// <summary>What can be done with a picture: the artist's photo, the artist's background, banned (or allowed again).</summary>
    private List<DeskMenu.Item> PictureMenu(int index) => new()
    {
        new(host.Loc["desktop.picture_as_photo"], () => UsePicture(index, background: false), "star"),
        new(host.Loc["desktop.picture_as_background"], () => UsePicture(index, background: true), "theme"),
        DeskMenu.Item.Line,
        firstBanned >= 0 && index >= firstBanned
            ? new(host.Loc["desktop.picture_unban"], () => BanPicture(index, false), "star")
            : new(host.Loc["desktop.picture_ban"], () => BanPicture(index, true), "clear"),
        new(host.Loc["desktop.gallery_refresh"], RefreshGallery, "repeat"),
        new(host.Loc[host.Config.GallerySource ? "desktop.gallery_hide_source" : "desktop.gallery_show_source"], () =>
        {
            host.Config.GallerySource = !host.Config.GallerySource;
            host.SaveConfig();
            FillGallery();
        }, "book"),
    };

    /// <summary>The pictures looked for again on the sites (the kept ones thrown away first).</summary>
    private void RefreshGallery()
    {
        if (bioArtist is not { Length: > 0 } name) return;
        string language = host.Config.Language == "auto" ? host.Loc.Language : host.Config.Language;
        host.ShowToast(host.Loc["picture.searching"]);
        _ = LoadGalleryAsync(name, bioVersion, language, true);
    }

    private void UsePicture(int index, bool background)
    {
        if (index < 0 || index >= pictures.Count || bioArtist is not { Length: > 0 } name) return;
        byte[] bytes = pictures[index].Bytes;
        bool ok = background ? host.Artists.SetCustomBackground(name, bytes) : host.Artists.SetCustomPicture(name, bytes);
        host.ShowToast(host.Loc[ok ? (background ? "desktop.picture_background_set" : "desktop.picture_photo_set") : "desktop.picture_failed"]);
        if (ok && !background) bioPhoto.Background = new ImageBrush(ImageTools.Decode(bytes, 200)) { Stretch = Stretch.UniformToFill };
    }

    /// <summary>A picture banned (never shown anywhere again) or allowed again. The ban is the same in every mode.</summary>
    private void BanPicture(int index, bool ban)
    {
        if (index < 0 || index >= pictures.Count || bioArtist is not { Length: > 0 } name) return;
        ArtistService.PictureCandidate pic = pictures[index];
        host.Artists.SetBanned(name, pic.Label, pic.Bytes, ban);
        if (ban && host.Config.ShowBannedPictures)
        {
            // it stays in the list, at the end, faded
            pictures.RemoveAt(index);
            pictures.Add(pic);
            if (firstBanned < 0) firstBanned = pictures.Count - 1;
            else if (index < firstBanned) firstBanned--;
        }
        else if (ban)
        {
            pictures.RemoveAt(index);
            if (firstBanned > index) firstBanned--;
        }
        else
        {
            // allowed again: back among the kept ones
            pictures.RemoveAt(index);
            int to = firstBanned < 0 ? pictures.Count : Math.Min(firstBanned, pictures.Count);
            pictures.Insert(to, pic);
            firstBanned = to + 1 <= pictures.Count - 1 ? to + 1 : -1;
        }
        FillGallery();
        host.ShowToast(host.Loc[ban ? "desktop.picture_banned" : "desktop.picture_unbanned"]);
        if (viewer.Visibility == Visibility.Visible)
        {
            if (pictures.Count == 0) CloseViewer();
            else ShowPicture(Math.Min(index, pictures.Count - 1));
        }
    }

    private void ShowPicture(int index)
    {
        if (pictures.Count == 0) return;
        viewerIndex = ((index % pictures.Count) + pictures.Count) % pictures.Count;
        ArtistService.PictureCandidate pic = pictures[viewerIndex];
        try
        {
            viewerPicture.Background = new ImageBrush(ImageTools.Decode(pic.Bytes, 1600)) { Stretch = Stretch.Uniform };
        }
        catch
        {
            viewerPicture.Background = null;
        }
        viewerLabel.Text = (host.Config.GallerySource ? pic.Label + "   ·   " : "") + (viewerIndex + 1) + " / " + pictures.Count;
        viewerButtons.Children.Clear();
        int i = viewerIndex;
        foreach ((string icon, string key, Action run) in new (string, string, Action)[]
                 {
                     ("back", "", () => ShowPicture(i - 1)),
                     ("star", "desktop.picture_as_photo", () => UsePicture(i, false)),
                     ("theme", "desktop.picture_as_background", () => UsePicture(i, true)),
                     firstBanned >= 0 && i >= firstBanned
                         ? ("star", "desktop.picture_unban", () => BanPicture(i, false))
                         : ("clear", "desktop.picture_ban", () => BanPicture(i, true)),
                     ("right", "", () => ShowPicture(i + 1)),
                 })
        {
            DeskButton b = new(icon, 17, Brushes.White, text: key.Length > 0 ? host.Loc[key] : null, padding: 9) { Margin = new Thickness(4, 0, 4, 0) };
            b.SetLook(Brushes.White, new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)));
            b.Click += run;
            b.MouseLeftButtonUp += (_, e) => e.Handled = true;
            viewerButtons.Children.Add(b);
        }
        if (viewer.Visibility != Visibility.Visible)
        {
            // over the whole window (darkening all of it), not only this view
            if (Window.GetWindow(this)?.Content is Grid whole && viewer.Parent != whole)
            {
                (viewer.Parent as Panel)?.Children.Remove(viewer);
                Grid.SetRow(viewer, 0);
                Grid.SetColumn(viewer, 0);
                Grid.SetRowSpan(viewer, Math.Max(1, whole.RowDefinitions.Count));
                Grid.SetColumnSpan(viewer, Math.Max(1, whole.ColumnDefinitions.Count));
                Panel.SetZIndex(viewer, 500);
                whole.Children.Add(viewer);
            }
            viewer.Visibility = Visibility.Visible;
            viewer.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, Motion.DeskMs(200)));
        }
        viewer.Focus();
        Keyboard.Focus(viewer);
    }

    private void CloseViewer()
    {
        viewer.Visibility = Visibility.Collapsed;
        viewerIndex = -1;
    }
}
