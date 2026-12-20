using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcVideo;
using HtpcVideo.Ui;

namespace HtpcPlayer;

// Vídeos (filmes, séries, DVDs e Blu-rays) tocados DENTRO do player, pelo VLC — sem o MusicBee.
// A biblioteca de vídeos, os sites de informações e o player ficam em shared/Video (os mesmos do Media Center);
// aqui só ligamos isso às telas, aos menus, ao teclado na tela e aos atalhos do player.
public partial class MainWindow : IMoviesHomeHost
{
    private VideoLibrary videoLibrary = null!;
    private SubtitleService videoSubtitles = null!;
    private VideoPlayerView moviePlayer = null!;
    private VideosScreen videosScreen = null!;
    private VideoHostAdapter videoHost = null!;
    private bool resumeMusicAfterMovie;

    private void InitMovies()
    {
        // Textos: "vid.*" nos arquivos de idioma; o que faltar fica em inglês
        VideoText.Lookup = key =>
        {
            string text = loc[key];
            return text == key ? null : text;
        };

        // Cada aplicativo tem a sua biblioteca: o Music Player (DVDs, clipes, shows ao vivo) e o Media Center (filmes, séries, animes)
        videoLibrary = new VideoLibrary(System.IO.Path.Combine(AppConfig.DataDir, "Videos"), AppMode.Movies ? LibraryMode.Movies : LibraryMode.Music);
        videoSubtitles = new SubtitleService(videoLibrary);
        videoLibrary.Metadata.SongCover = SongCoverFile;
        _ = videoLibrary.KeepPicturesAsync();   // pictures outside the library (next to the videos, in folders) get a copy of their own
        VideoEngine.Trace = CrashLog.Mark;
        MetadataService.Trace = CrashLog.Mark;
        CrashLog.Mark("vídeo: " + VideoEngine.Build);
        VideoEngine.Prewarm(videoLibrary.Settings);   // carrega o VLC em segundo plano: o primeiro vídeo abre mais rápido
        videoLibrary.ScanFinished += () =>
        {
            if (AppMode.Movies || !library.AllTracks.Any()) return;
            int linked = AutoLinkSongs(videoLibrary.Items.Where(i => i.IsMusic && i.Songs.Count == 0).ToList());
            if (linked > 0) ShowToast(VideoText.F("vid.auto_linked", "{0} videos linked to songs", linked));
        };
        videoHost = new VideoHostAdapter(this);

        videosScreen = new VideosScreen(this, videoHost);
        TranslateTransform shift = new();
        videosScreen.Visibility = Visibility.Collapsed;
        videosScreen.Opacity = 0;
        videosScreen.RenderTransform = shift;
        ScreenLayer.Children.Add(videosScreen);
        screenRoots[ScreenId.Videos] = videosScreen;
        screenShifts[ScreenId.Videos] = shift;

        // Media Center: its own home screen (a film's backdrop, destinations and shelves) instead of the music menu
        if (AppMode.Movies)
        {
            moviesHome = new MoviesHomeScreen(this, this);
            TranslateTransform homeShift = new();
            moviesHome.Visibility = Visibility.Collapsed;
            moviesHome.Opacity = 0;
            moviesHome.RenderTransform = homeShift;
            ScreenLayer.Children.Add(moviesHome);
            screenRoots[ScreenId.Menu] = moviesHome;
            screenShifts[ScreenId.Menu] = homeShift;
        }

        // O player de vídeo fica por cima de tudo (até das dicas de botões e dos menus)
        moviePlayer = new VideoPlayerView(videoLibrary, videoSubtitles);
        if (VideoLayer.Parent is Panel top) top.Children.Add(moviePlayer);
        moviePlayer.Closed += OnMovieClosed;
        moviePlayer.TextAsked += (title, initial, accept) =>
        {
            // (the video in the desktop mode's Videos tab: asked there)
            if (desktopHoldsVideo && DesktopVisible && desktopWindow != null)
            {
                desktopWindow.AskText(title, initial, accept);
                return;
            }
            // the video covers everything (even the keyboard): it steps back while the name is typed, and comes back after
            bool front = moviePlayer is { IsOpen: true, InBackground: false };
            movieTyping = front;
            if (front) moviePlayer.SendToBackground();
            ((IScreenHost)this).ShowTextEntry(title, initial, text =>
            {
                accept(text);
                movieTyping = false;
                if (front && moviePlayer.InBackground) moviePlayer.BringBack();
            }, null, () =>
            {
                movieTyping = false;
                if (front && moviePlayer.InBackground) moviePlayer.BringBack();
            });
        };
        moviePlayer.BackgroundChanged += OnMovieBackground;
        moviePlayer.PictureShapeChanged += () => { if (MiniVisible) ApplyMiniVideoShape(); };
        // the picture became another element (a disc's menu → its movie): lent again where it is shown
        moviePlayer.PictureChanged += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (desktopHoldsVideo) desktopWindow?.RefreshVideoPicture();
            else if (MiniVisible && VideoInBackground)
            {
                moviePlayer.ReturnPicture();
                PlaceVideoPicture();
            }
        }));
        moviePlayer.ButtonName = MovieButtonName;

        Closing += (_, _) =>
        {
            if (moviePlayer.IsOpen) moviePlayer.Close();   // guarda onde parou
        };
    }

    // ---- what Media Center' home screen asks for

    VideoLibrary IMoviesHomeHost.VideoLibrary => videoLibrary;

    void IMoviesHomeHost.OpenVideoTab(string tab)
    {
        if (tab == "search")
        {
            Navigate(ScreenId.Videos);
            videosScreen.Library.OpenSearch();
            return;
        }
        if (tab.Length > 0) videosScreen.Library.OpenTab(tab);
        Navigate(ScreenId.Videos);
    }

    void IMoviesHomeHost.PlayVideo(VideoItem item) => videosScreen.Library.PlayItem(item);

    bool IMoviesHomeHost.VideoPlaying => VideoInBackground;

    void IMoviesHomeHost.ShowVideo() => ShowVideoFull();

    IReadOnlyList<VideoItem> IScreenHost.MiniVideoSuggestions()
    {
        if (videoLibrary == null) return Array.Empty<VideoItem>();
        List<VideoItem> all = videoLibrary.Items.Where(i => !i.Missing && i.Extra == null).ToList();
        return all.Where(i => i.InProgress).OrderByDescending(i => i.LastPlayed ?? DateTime.MinValue)
            .Concat(all.Where(i => !i.Watched && !i.InProgress && i.EffectiveKind != VideoKind.Other).OrderByDescending(i => i.Added))
            .DistinctBy(i => i.IsSeries ? "show:" + i.Show : i.Id)
            .Take(8).ToList();
    }

    void IScreenHost.PlayVideoFromMini(VideoItem item)
    {
        HideMini(allowReturn: false);
        ShowMain();
        Navigate(ScreenId.Videos);
        videosScreen.Library.PlayItem(item);
    }

    HtpcVideo.VideoItem? IScreenHost.PlayingVideo => moviePlayer != null && moviePlayer.IsOpen ? moviePlayer.CurrentItem : null;   // (null early in the start)

    /// <summary>Media Center' mini mode: a film starts playing right in the mini mode (the floating video), not full screen.</summary>
    void IScreenHost.PlayVideoInMini(VideoItem item)
    {
        // (a disc starts at its main movie: its menu needs VLC's own window, and the mini player showed only black)
        bool disc = item.Parts.Count > 0 && item.Parts[0].IsDisc;
        if (item.InProgress) PlayMovie(item, item.ResumePart, item.ResumeTitle, true);
        else PlayMovie(item, 0, disc ? PlayerRequest.MainTitle : PlayerRequest.Default, false);
        moviePlayer.SendToBackground();
        if (miniWindow != null)
        {
            miniWindow.Panel.Navigate(MiniPageId.Video);
            PlaceVideoPicture();
        }
    }

    string IScreenHost.VideoTitle(VideoItem item)
    {
        if (videoLibrary == null) return item.Title;
        string mode = videoLibrary.Settings.Titles;
        if (!item.IsSeries) return item.TitleFor(mode);
        VideoShow? show = videoLibrary.ShowOf(item);
        return VideoSettings.Combine(!string.IsNullOrWhiteSpace(show?.DisplayName) ? show!.DisplayName! : item.Show ?? item.Title, show?.OriginalName, mode);
    }

    VideoLibrary? IScreenHost.MiniVideoLibrary => videoLibrary;

    string? IScreenHost.VideoBackdrop(VideoItem item)
    {
        VideoShow? show = item.IsSeries ? videoLibrary?.ShowOf(item) : null;
        return new[] { item.Fanart, show?.Fanart, show?.Poster, item.Poster }.FirstOrDefault(p => !string.IsNullOrEmpty(p));
    }

    void IMoviesHomeHost.VideoMenu(VideoItem item) => videosScreen.Library.ItemMenu(item);

    private VideoStyle MakeVideoStyle()
    {
        ScreenTheme st = screenTheme;
        return new VideoStyle
        {
            Text = st.TextBrush,
            Secondary = st.SecondaryBrush,
            Dim = st.DimBrush,
            Accent = st.Accent,
            Panel = st.PanelFill,
            Font = st.Font,
            TitleFont = st.TitleFont,
            TitleSize = st.Def.TitleSize,
            MarginX = st.Def.PageMarginX,
            PosterRadius = st.Look.CoverRadius,
            PanelStroke = st.PanelStroke,
            PanelRadius = st.Def.PanelRadius,
            RowRadius = st.Def.RowRadius,
            CardOpacity = Math.Clamp(config.MenuCardOpacity, 0.2, 1),
            HeaderUppercase = config.MenuHeaderUppercase,
            Mark = (row, on) => st.Mark.Apply(row, null, on, lead: 14, radius: st.Def.RowRadius),
            Icon = (kind, size) =>
            {
                UiIcon icon = new(kind, size) { Foreground = st.TextBrush };
                return icon.Content == null ? null : icon;
            },
            RoundBars = config.RoundBars ?? T.Layout.RoundBars,
            // artists' names with their romanization, like the music library's artist tab
            Romanize = name =>
            {
                try { return ((IScreenHost)this).RomanizationOn(RomanPlace.Artists) ? romanizer.TryGet(name) : null; }
                catch { return null; }
            },
            RomanParens = config.RomanizeStyle == "paren",
            // the button guide: the app's button pictures, where the app puts its own guide
            Glyph = MovieGlyph,
            HintAlign = (config.HintPosition ?? T.Ui.HintPosition).ToLowerInvariant(),
            ShowHints = config.ShowHints,
        };
    }

    // ================================================================ tocar

    private void PlayMovie(VideoItem item, int part, int title, bool resume)
    {
        if (menuPopup.IsOpen) menuPopup.Close();
        // the same video, playing in the background: back to full screen where it is
        if (moviePlayer.InBackground && moviePlayer.CurrentId == item.Id && title == PlayerRequest.Default && !resume)
        {
            moviePlayer.BringBack();
            RefreshHints();
            return;
        }
        if (videoOpen) CloseVideo();
        resumeMusicAfterMovie = false;
        StopMusicForVideo();   // the video replaces the music as what is playing
        moviePlayer.SetStyle(MakeVideoStyle());
        // (a disc's menu plays in VLC's own window wherever it is shown: the desktop's Videos tab borrows that window too)
        moviePlayer.AvoidNativeWindow = false;
        moviePlayer.Open(item, part, title, resume);
        ApplyVideoAccent(item);
        RefreshHints();
    }

    // ================================================================ one thing plays at a time

    private DateTime videoStartedAt = DateTime.MinValue;

    /// <summary>A video starts: the music pauses (where it was: play goes on from there; it doesn't resume by itself).</summary>
    private void StopMusicForVideo()
    {
        videoStartedAt = DateTime.UtcNow;
        if (AppMode.Movies || !connected) return;
        if (state.IsPlaying) client.Send(new { cmd = "pause" });
    }

    /// <summary>Music starts while a video is open (or playing in the background): the video closes.</summary>
    private void OnMusicStarted()
    {
        if (AppMode.Movies) return;
        bool videoThere = videoOpen || moviePlayer.IsOpen;
        if (!videoThere) return;
        if (DateTime.UtcNow - videoStartedAt < TimeSpan.FromSeconds(2))
        {
            // a late "playing" from before the video started: pause the music again instead
            client.Send(new { cmd = "pause" });
            return;
        }
        CrashLog.Mark("música começou: o vídeo fecha");
        if (moviePlayer.IsOpen) moviePlayer.Close();
        if (videoOpen) CloseVideo();
    }

    // ================================================================ the video in the background

    // Back leaves the video playing. Going to Now Playing then opens the video player again (the video's poster gives the
    // app its accent color while it plays); the mini player becomes a small floating video (its "Video" page), from which
    // B goes to the mini player's menu.
    private bool miniVideoAsked;
    private ImageStats? videoStats;

    public bool VideoInBackground => moviePlayer is { IsOpen: true, InBackground: true };
    // (for the mini player, a music video playing is its video too: its "now playing" is that video, not the song — else
    // it went straight back to the song and the music video never showed)
    bool IScreenHost.VideoInBackground => VideoInBackground || videoOpen && MiniVisible && !miniClosing;
    void IScreenHost.ShowVideoFull() => ShowVideoFull();
    void IScreenHost.VideoSeek(double ms) { if (moviePlayer.IsOpen) moviePlayer.SeekTo((long)ms); }
    void IScreenHost.VideoAction(InputAction action) { if (!VideoPlayerAction(action)) MusicVideoAction(action); }

    BackgroundVideoState? IScreenHost.BackgroundVideo
    {
        get
        {
            if (videoOpen && (moviePlayer == null || !moviePlayer.IsOpen))
                return videoResults.Count > 0 && videoIndex < videoResults.Count
                    ? new BackgroundVideoState(videoResults[videoIndex].Title, videoResults[videoIndex].Channel, 0, 0, true)
                    : new BackgroundVideoState(loc["video.searching"], "", 0, 0, true);
            if (moviePlayer == null || !moviePlayer.IsOpen || moviePlayer.CurrentItem is not VideoItem v) return null;
            string sub = string.Join("  ·  ", new[] { v.Artist, v.Year?.ToString() }.Where(x => !string.IsNullOrEmpty(x)));
            return new BackgroundVideoState(v.DisplayTitle, sub, moviePlayer.TimeMs, moviePlayer.LengthMs, moviePlayer.IsPlaying);
        }
    }

    // (Now Playing shows MusicBee's song as always; these stay for the screens that ask)
    private TrackInfo? NpTrack => state.Track;
    private double NpPosition => state.PositionMs;
    private double NpDuration => state.DurationMs;
    private bool NpPlaying => state.IsPlaying;

    /// <summary>The background video's buttons. False: not one of them.</summary>
    private bool VideoPlayerAction(InputAction action)
    {
        if (!moviePlayer.IsOpen) return false;
        switch (action)
        {
            case InputAction.PlayPause: moviePlayer.PlayPause(); return true;
            case InputAction.PrevTrack: moviePlayer.Handle(VCmd.Prev); return true;
            case InputAction.NextTrack: moviePlayer.Handle(VCmd.Next); return true;
            case InputAction.SeekBack: moviePlayer.SeekTo(moviePlayer.TimeMs - 10_000); return true;
            case InputAction.SeekForward: moviePlayer.SeekTo(moviePlayer.TimeMs + 10_000); return true;
            case InputAction.VolumeUp: moviePlayer.Handle(VCmd.VolumeUp); return true;
            case InputAction.VolumeDown: moviePlayer.Handle(VCmd.VolumeDown); return true;
            case InputAction.ToggleMute: moviePlayer.Handle(VCmd.Mute); return true;
            default: return false;
        }
    }

    private void ShowVideoFull()
    {
        if (!VideoInBackground && videoOpen && MiniVisible)
        {
            // a music video: back to the big window, where it goes on full size
            HideMini(allowReturn: false);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            ShowMain();
            Activate();
            return;
        }
        if (!VideoInBackground) return;
        if (MiniVisible) HideMini(allowReturn: false);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ShowMain();
        moviePlayer.BringBack();
        videoShownAt = Environment.TickCount64;   // the rest of the same press (Y is also "remove" = stop) must not reach the video
        Activate();
    }

    private long videoShownAt;

    /// <summary>Sent to the background (Back, or the mini player button) or brought back.</summary>
    private void OnMovieBackground()
    {
        if (moviePlayer.InBackground && movieBackToDesktop && !miniVideoAsked && !movieTyping && !DesktopVisible && !showingDesktopForVideo)
        {
            // an album's video opened from the desktop mode, left with Back (it keeps playing): back to the desktop mode
            movieBackToDesktop = false;
            ShowDesktop();
            PlaceVideoPicture();
            RefreshNowPlayingForVideo();
            return;
        }
        if (moviePlayer.InBackground)
        {
            Keyboard.Focus(this);
            if (miniVideoAsked && !MiniVisible) ShowMini();
            miniVideoAsked = false;
            // (not in the desktop mode: its Videos tab and Now Playing already show the video)
            if (!DesktopVisible && !desktopHoldsVideo)
                ShowToast(VideoText.F("vid.bg_toast", "▶ {0} keeps playing", moviePlayer.CurrentTitle)
                + " · " + VideoText.T("vid.bg_where2", "Now Playing opens it again"));
        }
        PlaceVideoPicture();
        RefreshNowPlayingForVideo();
        if (AppMode.Movies && moviesHome != null && page == ScreenId.Menu) moviesHome.DataChanged();   // the "Now watching" button
    }

    private void RefreshNowPlayingForVideo()
    {
        BuildControls();   // the video button on Now Playing (back to the video) comes and goes
        RefreshControls();
        RefreshHints();
    }

    /// <summary>The background video's picture in the mini player (its Video page) while the mini player is open.</summary>
    private void PlaceVideoPicture()
    {
        if (desktopHoldsVideo) return;   // (the desktop window's Videos tab shows it)
        if (MiniVisible && !miniClosing) miniWindow?.Panel.SyncNowPlaying();   // the mini player's "now playing" is the video while one plays
        if (PlaceYoutubeInMini() || videoOpen)
        {
            ApplyMiniVideoShape();   // (a music video: the browser showing it, in the mini player)
            return;
        }
        MiniVideoPage? page = miniWindow?.Panel.Page(MiniPageId.Video) as MiniVideoPage;
        bool want = VideoInBackground && moviePlayer.ShowsSmallPicture && page != null && MiniVisible && !miniClosing;
        FrameworkElement? picture = want ? moviePlayer.LendPicture() : null;
        if (picture == null)
        {
            page?.SetVideo(null);
            moviePlayer.ReturnPicture();
            ApplyMiniVideoShape();
            return;
        }
        page!.SetVideo(picture);
        ApplyMiniVideoShape();
    }

    /// <summary>
    /// The mini player's window while its Video page is up: the video's own shape, picture only (a small floating video).
    /// Its bottom-right corner stays where it was, so it grows and shrinks in place.
    /// </summary>
    private void ApplyMiniVideoShape()
    {
        if (miniWindow == null) return;
        bool youtube = YoutubeInMini && miniWindow.Panel.CurrentId == MiniPageId.Video;
        bool on = youtube || miniWindow.Panel.CurrentId == MiniPageId.Video && VideoInBackground && moviePlayer.ShowsSmallPicture;
        double? aspect = youtube ? 16 / 9.0 : on ? moviePlayer.VideoAspect : null;
        if (on == miniWindow.VideoMode && (!on || Math.Abs((aspect ?? 0) - lastMiniAspect) < 0.01)) return;
        // already a video, only its shape changing: only once the new shape has held for a moment (a chapter jump, a DVD's
        // menu or a stream starting shows other shapes for a few frames: the window jumped to them and back)
        if (on && miniWindow.VideoMode && !youtube && !shapeSettled)
        {
            shapeTimer ??= NewShapeTimer();
            shapeTimer.Stop();
            shapeTimer.Start();
            return;
        }
        shapeSettled = false;
        lastMiniAspect = aspect ?? 0;
        // the window takes the video's shape around the pivot (Settings › Mini player › Window: bottom right by default)
        if (MiniVisible)
            ResizeMiniKeepingPivot(() =>
            {
                miniWindow.SetVideoShape(aspect);
                miniWindow.SetScale(MiniEffectiveScale());
            });
        else
        {
            miniWindow.SetVideoShape(aspect);
            ApplyMiniScale();
        }
    }

    private double lastMiniAspect;
    private System.Windows.Threading.DispatcherTimer? shapeTimer;
    private bool shapeSettled;

    private System.Windows.Threading.DispatcherTimer NewShapeTimer()
    {
        System.Windows.Threading.DispatcherTimer t = new() { Interval = TimeSpan.FromMilliseconds(700) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            shapeSettled = true;   // (still another shape after the wait: it's the video's own now)
            ApplyMiniVideoShape();
            shapeSettled = false;
        };
        return t;
    }

    /// <summary>The mini player just opened with a video in the background: it shows the video.</summary>
    private void MiniShowsVideo()
    {
        if (videoOpen && miniWindow != null)
        {
            MiniTakesMusicVideo();   // a music video playing: it goes on in the mini player
            return;
        }
        if (!VideoInBackground || miniWindow == null) return;
        // Media Center opens on "Now watching" (its button shows the video), or on the video itself when the setting asks
        if (AppMode.Movies && !miniVideoAsked && !config.MiniStartsOnVideo) return;
        miniWindow.Panel.Navigate(MiniPageId.Video);
        PlaceVideoPicture();
    }

    // ---- a video's artist as the music library knows it: "パフューム (Perfume)" from a folder name is "Perfume" (or
    //      "パフューム") there, "ミドリ (Midori)" is "ミドリ". Tried in order: the name, the part in brackets, the part before
    //      them, the romanization; one the music library has wins.

    private IEnumerable<string> ArtistNameCandidates(string artist)
    {
        string name = artist.Trim();
        List<string> list = new() { name };
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)\s*[\(（\[［]([^\)）\]］]+)[\)）\]］]\s*$");
        if (m.Success)
        {
            list.Add(m.Groups[2].Value.Trim());
            list.Add(m.Groups[1].Value.Trim());
        }
        if (romanizer.TryGet(name) is string roman) list.Add(roman);
        return list.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The videos' artist names that are this music-library artist ("Perfume" → "パフューム (Perfume)"), most videos first.</summary>
    private List<(string Name, int Count)> VideoArtistsOf(string artist)
    {
        if (AppMode.Movies) return new();
        return videoLibrary.Items.Where(i => i.IsMusic && !string.IsNullOrWhiteSpace(i.Artist))
            .GroupBy(i => i.Artist!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Equals(artist, StringComparison.OrdinalIgnoreCase)
                || ArtistNameCandidates(g.Key).Contains(artist, StringComparer.OrdinalIgnoreCase)
                || string.Equals(MusicLibraryArtist(g.Key), artist, StringComparison.OrdinalIgnoreCase))
            .Select(g => (g.Key, g.Count()))
            .OrderByDescending(x => x.Item2)
            .ToList();
    }

    int IScreenHost.ArtistVideoCount(string artist) => VideoArtistsOf(artist).Sum(x => x.Count);

    void IScreenHost.OpenArtistVideos(string artist)
    {
        List<(string Name, int Count)> names = VideoArtistsOf(artist);
        if (names.Count == 0) return;
        ScreenId from = page;
        Navigate(ScreenId.Videos);
        // B on the artist's videos: back to the music library's artist page, as it was
        videosScreen.Library.OpenArtist(names[0].Name, () => Navigate(from));
    }

    /// <summary>The music library's own spelling of a video's artist (null: none of the names is in the music library).</summary>
    private string? MusicLibraryArtist(string artist)
    {
        if (AppMode.Movies || !library.AllTracks.Any()) return null;
        HashSet<string> known = new(library.AllTracks.SelectMany(t => new[] { t.Artist, t.AlbumArtist }).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()), StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in ArtistNameCandidates(artist))
            if (known.TryGetValue(candidate, out string? actual)) return actual;
        return null;
    }

    /// <summary>The artist's data (photos, background) under the first of its names that has what's wanted.</summary>
    private async Task<ArtistData?> FindArtistDataAsync(string artist, Func<ArtistData, bool> has)
    {
        string language = config.Language == "auto" ? loc.Language : config.Language;
        List<string> names = new();
        if (MusicLibraryArtist(artist) is string own) names.Add(own);
        names.AddRange(ArtistNameCandidates(artist));
        ArtistData? first = null;
        foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                ArtistData? data = await artists.GetAsync(name, language, config.AudioDbKey);
                first ??= data;
                if (data != null && has(data)) return data;
            }
            catch { /* the next name */ }
        }
        return first;
    }

    // ---- the video as the theme's source: while a video is open (full screen or in the background), the app's colors,
    //      blurred background, color gradient and artist photos come from the video, like they come from a song.

    private BlurSource? videoBlur;
    private ImageSource? videoCover;
    private string? videoArtist;

    /// <summary>The picture the theme follows (the video's cover while one is open, otherwise the song's).</summary>
    private ImageStats? ThemeStats => videoStats ?? stats;
    private BlurSource? ThemeBlur => videoBlur ?? blurSource;
    private string? ThemeArtist => videoTheme ? videoArtist : state.Track?.Artist;
    private bool videoTheme;

    ImageSource? IScreenHost.ThemeCover => videoTheme && videoCover != null ? videoCover : Cover.Source;
    string? IScreenHost.ThemeArtist => ThemeArtist;

    /// <summary>
    /// The video's poster (or DVD cover) becomes the theme's picture while the video is open: its colors (accent), its blur
    /// (blurred background) and its gradient (colors background); with the artist-photos background, the video's artist.
    /// </summary>
    private async void ApplyVideoAccent(VideoItem item)
    {
        videoTheme = true;
        // the artist as the music library knows it (its photos and the background chosen for it there)
        videoArtist = string.IsNullOrWhiteSpace(item.Artist) ? null : MusicLibraryArtist(item.Artist!) ?? item.Artist;
        string? picture = new[] { item.Poster, item.Fanart }.FirstOrDefault(p => !string.IsNullOrEmpty(p) && System.IO.File.Exists(p));
        if (picture == null)
        {
            videoStats = null;
            videoBlur = null;
            videoCover = null;
            RefreshTheme();
            return;
        }
        int radius = config.BlurRadius ?? T.Background.BlurRadius;
        try
        {
            var found = await Task.Run(() =>
            {
                byte[] bytes = System.IO.File.ReadAllBytes(picture);
                var small = ImageTools.Decode(bytes, 256);
                var full = ImageTools.Decode(bytes, 800);
                BlurSource source = ImageTools.ToBlurSource(small);
                return (ImageTools.Analyze(small), source, ImageTools.Blur(source, radius), full);
            });
            if (!moviePlayer.IsOpen || moviePlayer.CurrentId != item.Id) return;
            videoStats = found.Item1;
            videoBlur = found.source;
            videoCover = found.full;
            blurredVideo = found.Item3;
            RefreshTheme();
            moviePlayer.SetStyle(MakeVideoStyle());
        }
        catch { /* the theme's own colors stay */ }
    }

    private ImageSource? blurredVideo;

    /// <summary>The theme's picture changed (a video opened or closed): colors, background, the mini player's backdrop.</summary>
    private void RefreshTheme()
    {
        // the artist photos follow the video's artist (or the song's again)
        if (BackgroundMode() == "artist" && ThemeArtist != artistBackgroundName)
        {
            artistTimer.Stop();
            artistFrames.Clear();
            artistBackgroundName = null;
            artistWithoutPhotos = null;
        }
        if (videoTheme && blurredVideo != null)
        {
            blurBuiltRadius = config.BlurRadius ?? T.Background.BlurRadius;   // already blurred: RebuildBlur has nothing to do
            if (!ArtistFramesActive) BgImage.Source = blurredVideo;
        }
        else blurBuiltRadius = -1;   // RebuildBlur makes the song's (or the theme's) again
        UpdateAccent();
        ApplyBackground();
        miniWindow?.Panel.RefreshBackdrop();
        menuScreen?.PlayingChanged();
    }

    /// <summary>The video closed: the song is the theme's picture again.</summary>
    private void EndVideoTheme()
    {
        if (!videoTheme) return;
        videoTheme = false;
        videoStats = null;
        videoBlur = null;
        videoCover = null;
        blurredVideo = null;
        videoArtist = null;
        RefreshTheme();
    }

    private void OnMovieClosed()
    {
        PlaceVideoPicture();
        RefreshNowPlayingForVideo();
        EndVideoTheme();   // the song's colors and background again
        if (resumeMusicAfterMovie && !state.IsPlaying) TogglePlayPause();
        resumeMusicAfterMovie = false;
        Keyboard.Focus(this);
        Activate();
        if (page == ScreenId.Videos) videosScreen.Library.Refresh();
        RefreshHints();
        if (movieBackToDesktop)
        {
            // (opened from the desktop mode, full screen here: back to the desktop mode)
            movieBackToDesktop = false;
            if (!DesktopVisible) ShowDesktop();
        }
    }

    private bool movieTyping;   // the video stepped back while a name is typed (not "left")
    private bool movieBackToDesktop;   // the video was opened from the desktop mode (an album's video): it comes back after

    /// <summary>Com o vídeo aberto, todos os botões vão para ele.</summary>
    private void HandleMovieAction(InputAction action)
    {
        // the mini player button: the video goes on, small and floating
        if (action == InputAction.MiniPlayer)
        {
            miniVideoAsked = true;
            moviePlayer.SendToBackground();
            return;
        }
        // the same press that brought the video back (Y = Now Playing) carries other actions too: they stay out
        if (Environment.TickCount64 - videoShownAt < 350) return;
        // Y / triangle is also "remove" (= stop) in the lists: on the controller it never stops the video.
        // Only the keyboard's Delete key does (Stop is in the control bar and the menu).
        if (action == InputAction.RemoveItem && lastInputIsPad) return;
        // the favorite button: the playing video goes into (or out of) the favorites
        if (action == InputAction.ToggleFavorite && moviePlayer.CurrentItem is VideoItem playing)
        {
            playing.Favorite = !playing.Favorite;
            videoLibrary.Save();
            moviePlayer.Toast(playing.Favorite ? VideoText.T("vid.fav_added", "♥ Added to favorites") : VideoText.T("vid.fav_removed", "Removed from favorites"));
            return;
        }
        VCmd? cmd = action switch
        {
            InputAction.Up => VCmd.Up,
            InputAction.Down => VCmd.Down,
            InputAction.Left => VCmd.Left,
            InputAction.Right => VCmd.Right,
            InputAction.Accept => VCmd.Accept,
            InputAction.Back => VCmd.Back,
            InputAction.PlayPause => VCmd.PlayPause,
            InputAction.Options or InputAction.TrackOptions => VCmd.Options,
            InputAction.ToggleLyrics => VCmd.Info,
            InputAction.PrevTrack => VCmd.Prev,
            InputAction.NextTrack => VCmd.Next,
            InputAction.SeekBack => VCmd.SeekBack,
            InputAction.SeekForward => VCmd.SeekForward,
            InputAction.LyricsScrollUp => VCmd.PageUp,
            InputAction.LyricsScrollDown => VCmd.PageDown,
            InputAction.VolumeUp => VCmd.VolumeUp,
            InputAction.VolumeDown => VCmd.VolumeDown,
            InputAction.ToggleMute => VCmd.Mute,
            InputAction.RemoveItem => VCmd.Stop,
            _ => null,
        };
        if (cmd != null) moviePlayer.Handle(cmd.Value);
    }

    /// <summary>
    /// The picture of the button (controller, in its style, or keyboard key) for a player command, like the app's own guide.
    /// ◀ ▶ (seek / move) and the chapter buttons show both buttons of the pair.
    /// </summary>
    private FrameworkElement? MovieGlyph(VCmd cmd, double size)
    {
        size = GlyphSize(size);
        FrameworkElement? One(InputAction a)
        {
            string? binding = lastInputIsPad ? input.PrimaryPad(a) : input.PrimaryKey(a);
            if (binding == null) return null;
            return lastInputIsPad ? ButtonGlyph.ForPad(binding, config.ButtonStyle, size) : ButtonGlyph.ForKey(binding, size);
        }
        FrameworkElement? Pair(FrameworkElement? a, FrameworkElement? b)
        {
            if (a == null || b == null) return a ?? b;
            StackPanel two = new() { Orientation = Orientation.Horizontal };
            b.Margin = new Thickness(4, 0, 0, 0);
            two.Children.Add(a);
            two.Children.Add(b);
            return two;
        }
        return cmd switch
        {
            VCmd.Left => lastInputIsPad
                ? Pair(ButtonGlyph.ForPad("DPadLeft", config.ButtonStyle, size), ButtonGlyph.ForPad("DPadRight", config.ButtonStyle, size))
                : Pair(ButtonGlyph.ForKey("Left", size), ButtonGlyph.ForKey("Right", size)),
            VCmd.Up => lastInputIsPad
                ? Pair(ButtonGlyph.ForPad("DPadUp", config.ButtonStyle, size), ButtonGlyph.ForPad("DPadDown", config.ButtonStyle, size))
                : Pair(ButtonGlyph.ForKey("Up", size), ButtonGlyph.ForKey("Down", size)),
            VCmd.Prev => Pair(One(InputAction.PrevTrack), One(InputAction.NextTrack)),
            VCmd.Accept => One(InputAction.Accept),
            VCmd.Back => One(InputAction.Back),
            VCmd.Options => One(InputAction.TrackOptions),
            VCmd.Info => One(InputAction.ToggleLyrics),
            _ => null,
        };
    }

    /// <summary>Nome do botão (ou tecla) de cada comando, para a linha de dicas do player.</summary>
    private string? MovieButtonName(VCmd cmd)
    {
        if (cmd == VCmd.Left) return lastInputIsPad ? "◀ ▶" : "← →";
        if (cmd == VCmd.Prev)
        {
            string? a = Bound(InputAction.PrevTrack), b = Bound(InputAction.NextTrack);
            return a != null && b != null ? a + "/" + b : null;
        }
        InputAction action = cmd switch
        {
            VCmd.Accept => InputAction.Accept,
            VCmd.Back => InputAction.Back,
            VCmd.Options => InputAction.TrackOptions,
            VCmd.Info => InputAction.ToggleLyrics,
            _ => InputAction.Accept,
        };
        return Bound(action);

        string? Bound(InputAction a)
        {
            string? name = lastInputIsPad ? input.PrimaryPad(a) : input.PrimaryKey(a);
            if (name == null || !lastInputIsPad || !config.ButtonStyle.Equals("playstation", StringComparison.OrdinalIgnoreCase)) return name;
            return name switch
            {
                "A" => "✕", "B" => "○", "X" => "□", "Y" => "△", "LB" => "L1", "RB" => "R1", "LT" => "L2", "RT" => "R2",
                "Start" => "Options", "Back" => "Share", _ => name,
            };
        }
    }

    // ================================================================ clipes e shows ligados às músicas (Music Player)

    /// <summary>A capa (em disco) da primeira música ligada ao vídeo; se ainda não está no disco, pede ao MusicBee para a próxima vez.</summary>
    private string? SongCoverFile(VideoItem item)
    {
        foreach (SongLink link in item.Songs)
        {
            LibTrack? track = library.AllTracks.FirstOrDefault(t => t.Url.Equals(link.Url, StringComparison.OrdinalIgnoreCase));
            string key = track?.CoverUrl is { Length: > 0 } c ? c : link.Url;
            string file = CoverCache.PathFor(key);
            if (File.Exists(file)) return file;
            Dispatcher.BeginInvoke(new Action(() => covers.Request(key, _ => { })));
        }
        return null;
    }

    private static string SongKey(string? text)
    {
        // sem parênteses ("(Live at Wembley)", "(Remastered)"), sem acentos, só letras e números
        string t = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"[\(\[][^\)\]]*[\)\]]", " ");
        t = SearchText.Normalize(t);
        return new string(t.Where(char.IsLetterOrDigit).ToArray());
    }

    /// <summary>Liga cada vídeo à música de mesmo artista e título (pelos nomes dos arquivos). Devolve quantos foram ligados.</summary>
    private int AutoLinkSongs(IReadOnlyList<VideoItem> items)
    {
        if (!library.AllTracks.Any())
        {
            if (connected) library.EnsureLoaded(client);
            return 0;
        }
        ILookup<string, LibTrack> byTitle = library.AllTracks.ToLookup(t => SongKey(t.Title));
        int linked = 0;
        foreach (VideoItem item in items)
        {
            string artist = SongKey(item.Artist);
            if (artist.Length == 0) continue;
            LibTrack? match = byTitle[SongKey(item.Title)].FirstOrDefault(t => SongKey(t.Artist) == artist || SongKey(t.AlbumArtist) == artist
                || SongKey(t.Artist).Contains(artist) || (artist.Length > 3 && artist.Contains(SongKey(t.Artist)) && SongKey(t.Artist).Length > 3));
            if (match == null) continue;
            item.Songs.Add(new SongLink { Url = match.Url, Artist = match.Artist, Title = match.Title });
            linked++;
        }
        if (linked > 0)
        {
            videoLibrary.Save();
            _ = videoLibrary.Metadata.ScrapeMissingAsync();
            if (page == ScreenId.Videos) videosScreen.Library.Refresh();
        }
        return linked;
    }

    /// <summary>Procura músicas da biblioteca (pelo nome, artista, álbum...) e liga a escolhida ao vídeo.</summary>
    private void LinkSongs(VideoItem item)
    {
        if (!library.AllTracks.Any())
        {
            if (connected) library.EnsureLoaded(client);
            ShowToast(VideoText.T("vid.music_loading", "Your music library is still loading. Try again in a moment."));
            return;
        }
        string initial = string.Join(" ", new[] { item.Artist, item.Title }.Where(x => !string.IsNullOrWhiteSpace(x)));
        ((IScreenHost)this).ShowTextEntry(VideoText.T("vid.find_song", "Find the song"), initial, query =>
        {
            string[] tokens = SearchText.Tokens(System.Text.RegularExpressions.Regex.Replace(query, @"[\(\[][^\)\]]*[\)\]]", " "));
            List<LibTrack> found = library.AllTracks.Where(t => SearchText.Matches(t.SearchKey, tokens)).Take(60).ToList();
            if (found.Count == 0 && tokens.Length > 1)
                found = library.AllTracks.Where(t => tokens.Count(k => t.SearchKey.Contains(k, StringComparison.Ordinal)) >= Math.Max(1, tokens.Length - 1)).Take(60).ToList();
            if (found.Count == 0)
            {
                ShowToast(VideoText.T("vid.no_song_found", "No song found"));
                return;
            }
            List<PopupItem> rows = found.Select(t => new PopupItem
            {
                Label = t.DisplayTitle,
                Value = () => t.Artist + (string.IsNullOrWhiteSpace(t.Album) ? "" : " · " + t.Album),
                Activate = () =>
                {
                    videoLibrary.SetSongs(item, item.Songs.Append(new SongLink { Url = t.Url, Artist = t.Artist, Title = t.Title }));
                    if (item.Poster == null) _ = videoLibrary.Metadata.ScrapeAsync(item, force: false);
                    ShowToast(VideoText.F("vid.linked_to", "Linked to {0}", t.Artist + " – " + t.Title));
                },
            }).ToList();
            menuPopup.Show(VideoText.T("vid.which_song", "Which song?"), rows);
        }, null, null);
    }

    /// <summary>Opções da música tocando: os clipes, shows e DVDs ligados a ela.</summary>
    private IEnumerable<PopupItem> LinkedVideoItems(TrackInfo track) => LinkedVideoItems(track.Url);

    IEnumerable<PopupItem> IScreenHost.LinkedVideoItems(string trackUrl) => LinkedVideoItems(trackUrl).ToList();

    /// <summary>The videos linked to a song whose files are there (a missing drive, a moved file: left out).</summary>
    private IEnumerable<PopupItem> LinkedVideoItems(string trackUrl)
    {
        if (AppMode.Movies || videoLibrary == null) yield break;
        foreach (VideoItem video in videoLibrary.VideosForSong(trackUrl))
        {
            if (video.Missing || video.Parts.Count == 0 || !video.Parts.All(p => p.Source == SourceKind.Drive || p.Exists())) continue;
            VideoItem v = video;
            yield return new PopupItem
            {
                Label = "▶  " + VideoText.T("vid.watch_linked_mv", "Watch linked Music Video"),
                Value = () => v.Title,
                Activate = () => PlayMovie(v, 0, PlayerRequest.Default, false),
            };
        }
    }

    // ================================================================ o que as telas de vídeo pedem

    private sealed class VideoHostAdapter : IVideoUiHost
    {
        private readonly MainWindow w;

        public VideoHostAdapter(MainWindow window) => w = window;

        public VideoStyle Style => w.MakeVideoStyle();
        public VideoLibrary Library => w.videoLibrary;
        public bool PadActive => w.lastInputIsPad;

        public void ShowMenu(string title, IReadOnlyList<MenuEntry> items, int selected = 0)
        {
            List<PopupItem> rows = items.Where(e => !e.Hidden).Select(e => new PopupItem
            {
                Label = (e.Selected ? "✓  " : "") + e.Label,
                Value = e.Value ?? (e.Detail != null && e.Activate == null ? () => e.Detail ?? "" : null),
                Change = e.Change,
                Activate = e.Activate,
                KeepOpen = e.KeepOpen,
                IsBack = e.IsBack,
                IsGroup = e.Sub || (e.Activate != null && !e.IsBack && e.Label.EndsWith('…')),   // opens a sub-menu
            }).ToList();
            w.menuPopup.Show(title, rows, selected);
            w.RefreshHints();
        }

        public bool MenuHeaderKind => w.config.MenuHeader == "kind";
        public bool OptionsWord => w.config.MenuHeaderOptionsWord;

        public void ShowTextEntry(string title, string initial, Action<string> accept) =>
            ((IScreenHost)w).ShowTextEntry(title, initial, accept, null, null);

        public void Toast(string text) => w.ShowToast(text);

        public void Browse(string title, bool files, Action<string> chosen, string[]? extensions = null)
        {
            // the file browser lives on the Videos page: from another page (Settings), it comes back there afterwards
            if (w.page != ScreenId.Videos)
            {
                ScreenId from = w.page;
                w.Navigate(ScreenId.Videos);
                w.videosScreen.AfterBrowse = () => w.Navigate(from);
            }
            w.videosScreen.Browse(title, files, chosen, extensions);
        }

        public void ShowImageChoice(string title, IReadOnlyList<(string Label, System.Windows.Media.Imaging.BitmapSource Image)> items, Action<int> picked, bool wide) =>
            ((IScreenHost)w).ShowImagePicker(title, items.Select(i => new PickerItem(i.Label, i.Image)).ToList(), picked, wide);

        public void Play(VideoItem item, int part, int title, bool resume) => w.PlayMovie(item, part, title, resume);

        public void HintsChanged()
        {
            if (w.page == ScreenId.Videos) w.RefreshHints();
        }

        public bool CanLinkSongs => !AppMode.Movies;
        public void LinkSongs(VideoItem item) => w.LinkSongs(item);
        public int AutoLinkSongs(IReadOnlyList<VideoItem> items) => w.AutoLinkSongs(items);

        public IReadOnlyList<string> LibraryArtists()
        {
            if (AppMode.Movies) return Array.Empty<string>();
            if (!w.library.AllTracks.Any() && w.connected) w.library.EnsureLoaded(w.client);
            return w.library.AllTracks
                .Select(t => (string.IsNullOrWhiteSpace(t.AlbumArtist) ? t.Artist : t.AlbumArtist).Trim())
                .Where(a => a.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public async Task<string?> ArtistBackdropAsync(string artist)
        {
            ArtistData? data = await w.FindArtistDataAsync(artist, d => d.Background != null || d.Fanart.Count > 0);
            System.Windows.Media.Imaging.BitmapSource? photo = data?.Background ?? data?.Fanart.FirstOrDefault();
            if (photo == null) return null;
            string file = System.IO.Path.Combine(VideoLibrary.ArtDir, "artist-" + VideoLibrary.MakeId(artist) + "-" + DateTime.Now.Ticks + ".jpg");
            return FrameGrabber.Save(photo, file) ? file : null;
        }

        public bool IsMusicApp => !AppMode.Movies;

        public string? ArtistPictureFile(string artist, bool wide) => AppMode.Movies ? null : ArtistService.PictureFile(artist, wide);

        public async Task<string?> ArtistThumbAsync(string artist)
        {
            ArtistData? data = await w.FindArtistDataAsync(artist, d => d.Thumb != null);
            if (data?.Thumb is not System.Windows.Media.Imaging.BitmapSource photo) return null;
            string file = System.IO.Path.Combine(VideoLibrary.ArtDir, "artist-thumb-" + VideoLibrary.MakeId(artist) + "-" + DateTime.Now.Ticks + ".jpg");
            return FrameGrabber.Save(photo, file) ? file : null;
        }

        public void PlayToPickFrame(VideoItem item, bool wide)
        {
            if (w.moviePlayer.IsOpen && w.moviePlayer.CurrentId == item.Id)
            {
                w.PlayMovie(item, 0, -1, false);   // already open (in the background): it comes back
                w.moviePlayer.StartPickingFrame(wide);
                return;
            }
            w.moviePlayer.PickFrameOnStart(wide);
            w.PlayMovie(item, item.InProgress ? item.ResumePart : 0, -1, item.InProgress);
        }

        public void EditRomanization(string name) => ((IScreenHost)w).EditRomanization(new[] { name });
    }
}
