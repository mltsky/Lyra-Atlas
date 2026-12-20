using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// Edição de tags: uma faixa (todos os campos) ou um álbum inteiro (os campos que valem para o álbum todo).
/// As tags são lidas e gravadas pelo MusicBee através do plugin (com backup automático e desfazer); também procura capas na internet.
/// </summary>
public sealed class TagEditorScreen : ScreenPage
{
    private sealed class Row
    {
        public string? Key;                  // campo do MusicBee; null = linha de ação
        public string Label = "";
        public bool Numeric;
        public bool Mixed;                   // álbum: as faixas têm valores diferentes
        public string Original = "";
        public string Value = "";
        public Action? Run;
        public Border Host = new();
        public TextBlock LabelText = new();
        public TextBlock ValueText = new();

        public bool IsField => Key != null;
        public bool Dirty => IsField && Value != Original;
    }

    internal static readonly (string Key, string Label, bool Numeric)[] TrackFields =
    {
        ("title", "tags.title", false), ("artist", "tags.artist", false), ("album", "tags.album", false),
        ("album_artist", "tags.album_artist", false), ("year", "tags.year", true), ("track_no", "tags.track_no", true),
        ("track_count", "tags.track_count", true), ("disc_no", "tags.disc_no", true), ("disc_count", "tags.disc_count", true),
        ("genre", "tags.genre", false), ("composer", "tags.composer", false), ("conductor", "tags.conductor", false),
        ("grouping", "tags.grouping", false), ("publisher", "tags.publisher", false), ("mood", "tags.mood", false),
        ("bpm", "tags.bpm", true), ("comment", "tags.comment", false),
    };

    // Campos personalizados do MusicBee: só aparecem se estiverem mapeados (o plugin os devolve)
    /// <summary>The fields beyond the main ones, the custom tags last (their label: their own name).</summary>
    internal static (string Key, string Label, bool Numeric)[] ExtraFields =>
        BaseExtraFields.Concat(Core.Local.TagIO.CustomKeys.Select(k => (k, Core.Local.TagIO.CustomNames.GetValueOrDefault(k, k), false))).ToArray();

    private static readonly (string Key, string Label, bool Numeric)[] BaseExtraFields =
    {
        ("release_type", "tags.release_type", false), ("media_type", "tags.media_type", false),
        ("disc_name", "tags.disc_name", false), ("label", "tags.label", false),
        ("artist_sort", "tags.artist_sort", false), ("album_artist_sort", "tags.album_artist_sort", false),
        ("title_sort", "tags.title_sort", false), ("album_sort", "tags.album_sort", false),
        ("romanized", "tags.romanized", false), ("translated", "tags.translated", false),
        ("category", "tags.category", false),
        // classical: the work, its details, the movement, who plays it
        ("work", "tags.work", false), ("opus", "tags.opus", false), ("work_key", "tags.work_key", false), ("composed", "tags.composed", false),
        ("section", "tags.section", false), ("movement_name", "tags.movement_name", false), ("movement", "tags.movement", true), ("movement_total", "tags.movement_total", true),
        ("orchestra", "tags.orchestra", false), ("soloists", "tags.soloists", false), ("choir", "tags.choir", false),
        ("arranger", "tags.arranger", false), ("lyricist", "tags.lyricist", false), ("subtitle", "tags.subtitle", false), ("composer_sort", "tags.composer_sort", false),
        // soundtracks
        ("franchise", "tags.franchise", false), ("st_type", "tags.st_type", false), ("st_title", "tags.st_title", false),
        ("score_kind", "tags.score_kind", false),
        // which release of the album it is (bundles the versions of an album)
        ("release_version", "tags.release_version", false),
        // a remix, instrumental, live take or cover of another song
        ("version_of", "tags.version_of", false), ("version_kind", "tags.version_kind", false),
    };

    private static readonly string[] AlbumKeys = { "album", "album_artist", "year", "genre", "release_type", "media_type", "release_version" };

    // editing many songs at once (an album, a composer, a work): the fields their category uses too
    private static readonly string[] ClassicalKeys = { "composer", "work", "section", "opus", "work_key", "composed", "conductor", "orchestra", "soloists", "choir", "category" };

    /// <summary>The fields shown even when the file doesn't have them yet: a classical song's work, part (act) and
    /// movement; a soundtrack's franchise and kind.</summary>
    internal static string[] AlwaysFor(IReadOnlyList<LibTrack> tracks) =>
        tracks.Any(t => t.Category == "classical") ? new[] { "composer", "work", "section", "movement_name", "movement", "conductor", "release_version", "version_of", "version_kind" }
        : tracks.Any(t => t.Category == "soundtracks") ? new[] { "franchise", "st_type", "st_title", "score_kind", "release_version", "version_of", "version_kind" }
        : new[] { "release_version", "version_of", "version_kind" };
    private static readonly string[] SoundtrackKeys = { "franchise", "st_type", "st_title", "score_kind", "composer", "category" };

    private string[] ManyKeys() => ManyKeysFor(tracks);

    internal static string[] ManyKeysFor(IReadOnlyList<LibTrack> tracks) =>
        tracks.Any(t => t.Category == "classical") ? ClassicalKeys.Concat(AlbumKeys).ToArray()
        : tracks.Any(t => t.Category == "soundtracks") ? SoundtrackKeys.Concat(AlbumKeys).ToArray()
        : AlbumKeys;

    private readonly Grid root = new();

    /// <summary>The album's cover, or the artist's picture when their songs are edited together.</summary>
    private readonly Border picture = new()
    {
        Width = 132, Height = 132, Margin = new Thickness(18, 0, 0, 10), VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
    };
    private readonly TextBlock title = new() { FontSize = 30 };
    private readonly TextBlock info = new() { FontSize = 15, Margin = new Thickness(0, 2, 0, 10) };
    private readonly TextBlock status = new() { FontSize = 18, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly StackPanel list = new();
    private readonly List<Row> rows = new();

    private List<LibTrack> tracks = new();
    private bool wholeAlbum;
    private bool allTags;   // an album: every tag there is, not only the album's usual fields
    private string heading = "";
    private int selected;
    private bool busy;
    private bool loadedTags;
    private Dictionary<string, string>? pendingChanges;
    private List<string> pendingUrls = new();

    private readonly List<(string Id, string Label, BitmapSource Image)> coverCandidates = new();

    public TagEditorScreen(IScreenHost host) : base(host)
    {
        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(info, 1);
        scroll.Content = list;
        Grid.SetRow(scroll, 2);
        Grid.SetRow(status, 3);
        // the album's cover (an artist's songs: their picture), at the top right while the tags are edited
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRowSpan(picture, 2);
        Grid.SetColumn(picture, 1);
        Grid.SetColumnSpan(scroll, 2);
        Grid.SetColumnSpan(status, 2);
        root.Children.Add(title);
        root.Children.Add(info);
        root.Children.Add(picture);
        root.Children.Add(scroll);
        root.Children.Add(status);
        Children.Add(root);
        EdgeFade.Attach(scroll);
    }

    // ================================================================ abrir

    /// <summary>Começa a editar. Uma faixa: lê todas as tags no MusicBee. Um álbum: usa o que a biblioteca já sabe das faixas.</summary>
    public void Begin(IReadOnlyList<LibTrack> items, bool album, string headingText)
    {
        tracks = items.ToList();
        wholeAlbum = album;
        heading = headingText;
        ShowPicture();
        selected = 0;
        busy = false;
        loadedTags = false;
        pendingChanges = null;
        rows.Clear();
        coverCandidates.Clear();

        if (wholeAlbum)
        {
            // every field, not only the album's usual ones, when "All tags" is on (A on the last row turns it on)
            foreach (string key in allTags ? TrackFields.Select(f => f.Key).Concat(ExtraFields.Select(f => f.Key)).Distinct() : ManyKeys())
            {
                (string Key, string Label, bool Numeric) def = Array.Find(TrackFields, f => f.Key == key);
                if (def.Key == null) def = Array.Find(ExtraFields, f => f.Key == key);
                if (def.Key == null) continue;

                List<string> values = tracks.Select(t => ValueOf(t, key)).Distinct().ToList();
                Row row = NewField(def.Key, def.Label, def.Numeric, values.Count == 1 ? values[0] : "");
                row.Mixed = values.Count > 1;
                rows.Add(row);
            }
            // the switch itself: the album's usual fields, or every tag there is
            rows.Add(new Row
            {
                Label = L(allTags ? "tags.fewer_fields" : "tags.all_fields"),
                Run = () =>
                {
                    allTags = !allTags;
                    Begin(tracks, album: true, heading);
                },
            });
            AddActionRows();
            loadedTags = true;
            status.Text = "";
        }
        else
        {
            AddActionRows();
            status.Text = L("tags.loading");
            Host.Send(new { cmd = "get_tags", url = tracks[0].Url });
        }
        Render();
    }

    internal static string ValueOf(LibTrack t, string key) => key switch
    {
        "album" => t.Album,
        "album_artist" => t.AlbumArtist,
        "year" => t.Year,
        "genre" => t.Genre,
        "release_type" => t.ReleaseType,
        "media_type" => t.MediaType,
        "composer" => t.Composer,
        "conductor" => t.Conductor,
        "work" => t.WorkGuessed ? "" : t.Work,
        "section" => t.SectionGuessed ? "" : t.Section,
        "opus" => t.Opus,
        "work_key" => t.WorkKey,
        "composed" => t.Composed,
        "orchestra" => t.Orchestra,
        "soloists" => t.Soloists,
        "choir" => t.Choir,
        "franchise" => t.Franchise,
        "st_type" => t.SoundtrackType,
        "st_title" => t.SoundtrackFor,
        "category" => t.Category == "modern" ? "" : t.Category,
        _ => "",
    };

    private Row NewField(string key, string labelKey, bool numeric, string value) =>
        new() { Key = key, Label = L(labelKey), Numeric = numeric, Original = value, Value = value };

    private void AddActionRows()
    {
        rows.Add(new Row { Label = L("tags.save"), Run = RequestSave });
        rows.Add(new Row { Label = L("tags.find_cover"), Run = FindCover });
        rows.Add(new Row { Label = L("tags.cover_save"), Run = SaveArt });
        rows.Add(new Row { Label = L("tags.undo_last"), Run = UndoLast });
    }

    /// <summary>Resposta do plugin (get_tags) para a faixa que está sendo editada.</summary>
    public void OnTags(JsonElement message)
    {
        if (wholeAlbum || tracks.Count == 0 || message.Str("url") != tracks[0].Url) return;
        JsonElement? tags = message.Obj("tags");
        if (tags is not JsonElement all) return;

        List<Row> fields = new();
        foreach ((string key, string label, bool numeric) in TrackFields)
            fields.Add(NewField(key, label, numeric, all.Str(key) ?? ""));
        foreach ((string key, string label, bool numeric) in ExtraFields)
        {
            if (all.ValueKind == JsonValueKind.Object && all.TryGetProperty(key, out _))
                fields.Add(NewField(key, label, numeric, all.Str(key) ?? ""));
        }

        rows.InsertRange(0, fields);
        loadedTags = true;
        status.Text = "";

        // Linha de informações do arquivo (formato, taxa de bits...)
        List<string> parts = new();
        if (message.Obj("properties") is JsonElement props)
        {
            foreach (string key in new[] { "format", "bitrate", "sample_rate" })
            {
                string? value = props.Str(key);
                if (!string.IsNullOrWhiteSpace(value)) parts.Add(value);
            }
        }
        info.Text = string.Join("  ·  ", parts);
        Render();
    }

    // ================================================================ desenho

    public override void OnShow()
    {
        Restyle();
        Render();
    }

    /// <summary>Puts the album's cover (or the artist's picture) in the corner; nothing to show: no room taken.</summary>
    private void ShowPicture()
    {
        picture.Visibility = Visibility.Collapsed;
        picture.Background = null;
        picture.CornerRadius = new CornerRadius(Host.Style.Look.CoverRadius);
        if (tracks.Count == 0) return;
        string url = tracks[0].Url;
        Host.Covers.Request(url, bitmap =>
        {
            if (bitmap == null || tracks.Count == 0 || tracks[0].Url != url) return;
            picture.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            picture.Visibility = Visibility.Visible;
        });
    }

    public override void Restyle()
    {
        ScreenTheme style = Host.Style;
        root.Margin = PageMargin;
        title.FontSize = style.Def.TitleSize;
        title.FontFamily = style.TitleFont;
        title.Foreground = style.TextBrush;
        title.Text = Host.MenuText(wholeAlbum ? L("tags.title_album") : L("tags.title_track")) + "   ·   " + heading;
        info.Foreground = style.DimBrush;
        status.Foreground = style.SecondaryBrush;
        if (wholeAlbum) info.Text = Host.Loc.Format("tags.album_info", tracks.Count);
        Refresh();
    }

    private void Render()
    {
        list.Children.Clear();
        foreach (Row row in rows)
        {
            if (row.Host.Child == null)
            {
                Grid grid = new();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ValueText.HorizontalAlignment = HorizontalAlignment.Right;
                row.ValueText.Margin = new Thickness(30, 0, 0, 0);
                row.ValueText.TextTrimming = TextTrimming.CharacterEllipsis;
                row.ValueText.MaxWidth = 560;
                Grid.SetColumn(row.ValueText, 1);
                grid.Children.Add(row.LabelText);
                grid.Children.Add(row.ValueText);
                row.Host.Child = grid;
                row.Host.Padding = new Thickness(16, 7, 16, 7);
                row.Host.Margin = new Thickness(0, 0, 0, 2);
                row.Host.Cursor = System.Windows.Input.Cursors.Hand;
                Row captured = row;
                row.Host.MouseLeftButtonUp += (_, _) =>
                {
                    selected = rows.IndexOf(captured);
                    Activate();
                };
            }
            list.Children.Add(row.Host);
        }
        selected = Math.Clamp(selected, 0, Math.Max(0, rows.Count - 1));
        Refresh();
    }

    private int DirtyCount => rows.Count(r => r.Dirty);

    private void Refresh()
    {
        ScreenTheme style = Host.Style;
        int dirty = DirtyCount;

        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            bool on = i == selected;
            double size = Math.Max(14, style.Def.SettingsRowSize);
            row.LabelText.FontSize = size;
            row.ValueText.FontSize = size;
            row.LabelText.FontFamily = style.Font;
            row.ValueText.FontFamily = style.Font;

            if (row.IsField)
            {
                string shown = row.Dirty ? row.Value : row.Mixed ? L("tags.various") : row.Value;
                row.LabelText.Text = row.Label;
                row.ValueText.Text = (row.Dirty ? "●  " : "") + (shown.Length == 0 ? "—" : shown);
                row.LabelText.Foreground = on ? style.TextBrush : style.SecondaryBrush;
                row.ValueText.Foreground = row.Dirty ? style.AccentBrush : on ? style.TextBrush : style.DimBrush;
            }
            else
            {
                bool isSave = row.Run == (Action)RequestSave;
                row.LabelText.Text = row.Label + (isSave && dirty > 0 ? $"  ({dirty})" : "");
                row.ValueText.Text = "";
                bool enabled = !isSave || dirty > 0;
                row.LabelText.Foreground = !enabled ? style.DimBrush : isSave ? style.AccentBrush : on ? style.TextBrush : style.SecondaryBrush;
                row.LabelText.FontWeight = isSave ? FontWeights.SemiBold : FontWeights.Normal;
            }
            style.Mark.Apply(row.Host, null, on, lead: 14, radius: style.Def.RowRadius);
        }

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            if (selected < rows.Count && rows[selected].Host.IsLoaded) SmoothScroll.Reveal(scroll, rows[selected].Host, list);
        }));
        Host.RefreshHints();
    }

    // ================================================================ ações

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints => new List<(InputAction, string)>
    {
        (InputAction.Accept, "hint.edit"),
        (InputAction.Left, "hint.revert"),
        (InputAction.TrackOptions, "hint.options"),
        (InputAction.Back, "hint.back"),
    };

    public override bool HandleAction(InputAction action)
    {
        if (rows.Count == 0) return action != InputAction.Back;

        switch (action)
        {
            case InputAction.Up:
                selected = (selected - 1 + rows.Count) % rows.Count;
                Refresh();
                return true;
            case InputAction.Down:
                selected = (selected + 1) % rows.Count;
                Refresh();
                return true;
            case InputAction.Accept:
                Activate();
                return true;
            case InputAction.Left:
                if (rows[selected].Dirty)
                {
                    rows[selected].Value = rows[selected].Original;
                    Refresh();
                }
                return true;
            case InputAction.TrackOptions:
            case InputAction.Options:
                OpenMenu();
                return true;
            case InputAction.Back:
                if (DirtyCount == 0) return false;
                AskDiscard();
                return true;
        }
        return false;
    }

    private void Activate()
    {
        if (selected >= rows.Count || busy) return;
        Row row = rows[selected];
        if (!row.IsField)
        {
            row.Run?.Invoke();
            return;
        }
        if (!loadedTags) return;

        Host.ShowTextEntry(row.Label, row.Value, value =>
        {
            row.Value = row.Numeric ? new string(value.Where(char.IsDigit).ToArray()) : value;
            Refresh();
        });
    }

    /// <summary>The album's artwork written out as a picture file (the folder is picked first).</summary>
    private void SaveArt()
    {
        if (tracks.Count == 0) return;
        LibTrack first = tracks[0];
        string artist = string.IsNullOrWhiteSpace(first.AlbumArtist) ? first.Artist : first.AlbumArtist;
        Host.SaveAlbumArt(first.Url, $"{artist} - {first.Album}".Trim(' ', '-'));
    }

    private void OpenMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = L("tags.save"), Activate = RequestSave },
            new PopupItem { Label = L("tags.revert_all"), Activate = () => { foreach (Row r in rows) if (r.IsField) r.Value = r.Original; Refresh(); } },
            new PopupItem { Label = L("tags.find_cover"), Activate = FindCover },
            new PopupItem { Label = L("tags.cover_save"), Activate = SaveArt },
            new PopupItem { Label = L("tags.by_sound"), Activate = NameBySound },
            new PopupItem { Label = L("tags.undo_last"), Activate = UndoLast },
        };
        Host.ShowPopup(L("hint.options"), items);
    }

    private void AskDiscard()
    {
        Host.ShowPopup(L("tags.unsaved"), new List<PopupItem>
        {
            new PopupItem { Label = L("tags.save"), Activate = RequestSave },
            new PopupItem { Label = L("tags.discard"), Activate = () => Host.GoBack() },
            new PopupItem { Label = L("tags.keep_editing"), Activate = () => { } },
        });
    }

    // ================================================================ gravar

    private void RequestSave()
    {
        if (busy) return;
        List<Row> dirty = rows.Where(r => r.Dirty).ToList();
        if (dirty.Count == 0)
        {
            Host.ShowToast(L("tags.no_changes"));
            return;
        }

        Dictionary<string, string> changes = dirty.ToDictionary(r => r.Key!, r => r.Value);
        List<string> urls = tracks.Select(t => t.Url).ToList();

        void Go()
        {
            busy = true;
            pendingChanges = changes;
            pendingUrls = urls;
            status.Text = L("tags.saving");
            Host.Send(new { cmd = "set_tags", urls, tags = changes });
        }

        if (!Host.Config.ConfirmTagSave)
        {
            Go();
            return;
        }

        Host.ShowPopup(Host.Loc.Format("tags.confirm_title", dirty.Count, urls.Count), new List<PopupItem>
        {
            new PopupItem { Label = L("tags.confirm_save"), Activate = Go },
            new PopupItem { Label = L("tags.cancel"), Activate = () => { } },
        });
    }

    public void OnJobProgress(JsonElement message)
    {
        if (!busy) return;
        status.Text = Host.Loc.Format("tags.progress", (int)message.Num("done"), (int)message.Num("total"));
    }

    public void OnJobDone(JsonElement message)
    {
        if (!busy) return;
        busy = false;
        string kind = message.Str("kind") ?? "";
        int failed = (int)message.Num("failed_count");
        status.Text = "";

        if (failed > 0)
        {
            string detail = "";
            foreach (JsonElement f in message.Arr("failures")) { detail = f.Str("error") ?? ""; break; }
            Host.ShowToast(Host.Loc.Format("tags.failed", failed, detail));
            SoundService.Instance?.Play(UiSound.Error);
            pendingChanges = null;
            return;
        }

        switch (kind)
        {
            case "set_tags":
                if (pendingChanges != null)
                {
                    Host.Library.ApplyTagChanges(pendingUrls, pendingChanges);
                    foreach (Row row in rows) if (row.Dirty) { row.Original = row.Value; row.Mixed = false; }
                }
                Host.ShowToast(L("tags.saved"));
                break;
            case "set_cover":
                Host.Covers.Forget(Host.Library.WithBundleMates(tracks.Select(t => t.Url)));
                Host.ShowToast(L("tags.cover_applied"));
                Host.Library.NotifyChanged();
                break;
            case "undo":
                Host.ShowToast(L("tags.undone"));
                Host.ReloadLibrary();
                if (!wholeAlbum && tracks.Count > 0) Host.Send(new { cmd = "get_tags", url = tracks[0].Url });
                break;
        }
        SoundService.Instance?.Play(UiSound.Success);
        pendingChanges = null;
        Refresh();
    }

    // ================================================================ name by sound

    /// <summary>The song named by its sound (fpcalc listens, AcoustID says what it is): what comes back is a list to pick
    /// from; the one picked fills the fields here (nothing is written until Save).</summary>
    private void NameBySound()
    {
        if (busy || tracks.Count == 0) return;
        status.Text = L("tags.by_sound_listening");
        Host.Send(new { cmd = "fingerprint", urls = tracks.Select(t => t.Url).ToList() });
    }

    /// <summary>The engine's answer: what AcoustID knows for that sound.</summary>
    public void OnFingerprint(System.Text.Json.JsonElement message)
    {
        status.Text = "";
        if (!message.Bool("has_key")) { Host.ShowToast(L("tags.by_sound_no_key")); return; }
        List<PopupItem> items = new();
        foreach (System.Text.Json.JsonElement found in message.Arr("matches"))
        {
            string title = found.Str("title") ?? "", artist = found.Str("artist") ?? "", album = found.Str("album") ?? "";
            string label = string.Join("  ·  ", new[] { title, artist, album }.Where(x => x.Length > 0));
            if (label.Length == 0) continue;
            items.Add(new PopupItem
            {
                Label = label,
                Activate = () =>
                {
                    if (tracks.Count == 1 && title.Length > 0) PutField("title", title);
                    if (artist.Length > 0) PutField("artist", artist);
                    if (album.Length > 0) PutField("album", album);
                    Refresh();
                },
            });
        }
        if (items.Count == 0) { Host.ShowToast(L("tags.by_sound_none")); return; }
        Host.ShowPopup(L("tags.by_sound_found"), items);
    }

    private void PutField(string key, string value)
    {
        Row? row = rows.FirstOrDefault(r => r.Key == key);
        if (row != null) row.Value = value;
    }

    // ================================================================ capas

    private void FindCover()
    {
        if (busy || tracks.Count == 0) return;
        LibTrack first = tracks[0];
        string artist = string.IsNullOrWhiteSpace(first.AlbumArtist) ? first.Artist : first.AlbumArtist;
        coverCandidates.Clear();
        currentCover = null;
        status.Text = L("tags.cover_searching");
        Host.Send(new { cmd = "search_covers", artist, album = first.Album, url = first.Url });
    }

    private (string Label, BitmapSource Image)? currentCover;   // the cover now (shown first, to compare)

    public void OnCoverCurrent(JsonElement message)
    {
        try
        {
            BitmapSource image = ImageTools.Decode(Convert.FromBase64String(message.Str("preview") ?? ""), 320);
            int w = (int)message.Num("width"), h = (int)message.Num("height");
            currentCover = (L("tags.cover_now") + (w > 0 ? $"  ·  {w}×{h}" : ""), image);
        }
        catch
        {
            currentCover = null;
        }
    }

    public void OnCoverCandidates(JsonElement message)
    {
        string source = message.Str("source") ?? "";
        foreach (JsonElement c in message.Arr("candidates"))
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(c.Str("preview") ?? "");
                BitmapSource image = ImageTools.Decode(bytes, 320);
                string text = $"{c.Str("title")}  ·  {source}" + (string.IsNullOrEmpty(c.Str("year")) ? "" : "  ·  " + c.Str("year"))
                    + (string.IsNullOrEmpty(c.Str("size_hint")) ? "" : "  ·  " + c.Str("size_hint"));
                coverCandidates.Add((c.Str("id") ?? "", text, image));
            }
            catch
            {
                // prévia ilegível: ignora
            }
        }
    }

    public void OnCoverSearchDone()
    {
        status.Text = "";
        if (coverCandidates.Count == 0)
        {
            Host.ShowToast(L("tags.cover_none"));
            return;
        }

        List<PickerItem> items = coverCandidates.Select(c => new PickerItem(c.Label, c.Image)).ToList();
        List<(string Id, string Label, BitmapSource Image)> snapshot = coverCandidates.ToList();
        // the cover the songs have now comes first, to compare (picking it keeps it)
        int offset = 0;
        if (currentCover is { } now)
        {
            items.Insert(0, new PickerItem(now.Label, now.Image));
            offset = 1;
        }
        Host.ShowImagePicker(L("tags.cover_pick"), items, picked =>
        {
            int index = picked - offset;
            if (index < 0 || index >= snapshot.Count) return;   // the cover now: nothing changes
            busy = true;
            status.Text = L("tags.cover_applying");
            Host.Send(new { cmd = "apply_cover", candidate_id = snapshot[index].Id, urls = tracks.Select(t => t.Url).ToList() });
        });
    }

    public void OnCoverFailed(JsonElement message)
    {
        busy = false;
        status.Text = "";
        Host.ShowToast(Host.Loc.Format("tags.cover_failed", message.Str("error") ?? ""));
        SoundService.Instance?.Play(UiSound.Error);
    }

    // ================================================================ desfazer

    private void UndoLast()
    {
        if (busy) return;
        Host.Send(new { cmd = "list_backups" });
    }

    public void OnBackups(JsonElement message)
    {
        string? id = null;
        int files = 0;
        foreach (JsonElement b in message.Arr("backups"))
        {
            id = b.Str("id");
            files = (int)b.Num("files");
            break;   // o plugin lista o mais recente primeiro
        }

        if (id == null)
        {
            Host.ShowToast(L("tags.no_backups"));
            return;
        }

        string backupId = id;
        Host.ShowPopup(Host.Loc.Format("tags.undo_title", files), new List<PopupItem>
        {
            new PopupItem
            {
                Label = L("tags.undo_confirm"),
                Activate = () =>
                {
                    busy = true;
                    status.Text = L("tags.undoing");
                    Host.Send(new { cmd = "undo_tags", backup_id = backupId });
                },
            },
            new PopupItem { Label = L("tags.cancel"), Activate = () => { } },
        });
    }
}
