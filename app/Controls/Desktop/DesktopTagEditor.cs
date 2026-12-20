using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The desktop mode's tag editor, for the mouse and the keyboard: a frosted card over the window with every field as a
/// text box (a song: all its tags, read from the file; an album: the fields its songs share, "various" where they
/// differ), and Save, Find a cover, Undo the last change. The same work as the TV mode's editor (Screens/TagEditorScreen):
/// the tags are written by the engine or MusicBee's plugin, with a backup to undo.
/// </summary>
public sealed class DesktopTagEditor : Grid
{
    private sealed class Field
    {
        public string Key = "";
        public string Label = "";
        public bool Numeric;
        public bool Mixed;
        public string Original = "";
        public TextBox Box = null!;
        public TextBlock Hint = null!;
        public Border Frame = null!;
        public bool Dirty => Box.Text != Original;
    }

    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly TextBlock heading = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock info = new() { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    // the fields in groups, each under its heading (the main tags, classical, the soundtrack, sorting, romanization…)
    private readonly StackPanel form = new();
    private readonly WrapPanel quick = new() { Margin = new Thickness(0, 12, 0, 0) };   // under the artwork: pick a category, release type, edition...
    private readonly TextBox filterBox = new() { FontSize = 13.5, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(10, 6, 10, 6), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock filterHint = new() { FontSize = 13.5, IsHitTestVisible = false, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private Border? filterFrame;
    private readonly List<(string Group, UniformGrid Grid, Border? Fold, Action Paint)> groupViews = new();
    private readonly DeskScrollViewer scroll = new();
    private readonly WrapPanel covers = new() { Margin = new Thickness(28, 4, 28, 4), Visibility = Visibility.Collapsed };
    private readonly TextBlock status = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DeskButton close;
    // (a wrap panel: with the tag tools the buttons take two lines in a narrow window)
    private readonly WrapPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 12, 0, 0) };
    private Border saveButton = null!, coverButton = null!, undoButton = null!, revertButton = null!;

    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly List<Field> fields = new();
    private List<LibTrack> tracks = new();
    private bool wholeAlbum;
    private bool busy;
    private Dictionary<string, string>? pendingChanges;
    private List<string> pendingUrls = new();
    private readonly List<(string Id, string Label, BitmapSource Image)> candidates = new();
    private (string Label, BitmapSource Image)? currentCover;

    public DesktopTagEditor(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        // (a click away no longer closes it: it floats, and the window behind it stays usable)

        close = new DeskButton("close", 15, look.SecondaryBrush, tooltip: host.Loc["desktop.close"]);
        close.Click += () => AskClose(close);

        DockPanel page = new();
        DockPanel head = new() { Margin = new Thickness(28, 20, 16, 12) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        StackPanel names = new();
        names.Children.Add(heading);
        names.Children.Add(info);
        head.Children.Add(names);
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        Grid filterRow = new();
        filterRow.Children.Add(filterHint);
        filterRow.Children.Add(filterBox);
        filterFrame = new Border { Child = filterRow, CornerRadius = new CornerRadius(DesktopLook.R(6)), Margin = new Thickness(28, 0, 28, 8) };
        DockPanel.SetDock(filterFrame, Dock.Top);
        page.Children.Add(filterFrame);
        filterBox.TextChanged += (_, _) => ApplyFilter();
        floating = DeskFloat.Make(this, card, host.Config, "tags");
        floating.DragBy(head);

        StackPanel foot = new() { Margin = new Thickness(28, 10, 20, 10) };
        foot.Children.Add(status);
        foot.Children.Add(buttons);
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(foot);
        DockPanel.SetDock(covers, Dock.Bottom);
        page.Children.Add(covers);

        // the album's cover now, at the right of the fields, with its size in pixels under it
        StackPanel coverSide = new() { Margin = new Thickness(16, 4, 26, 10), Width = 190 };
        coverSide.Children.Add(sideCover);
        coverSide.Children.Add(sideCoverInfo);
        useCover = Button("tags.use_cover", UsePickedCover);
        useCover.Margin = new Thickness(0, 10, 0, 0);
        useCover.HorizontalAlignment = HorizontalAlignment.Center;
        useCover.Visibility = Visibility.Collapsed;
        coverSide.Children.Add(useCover);
        coverSide.Children.Add(quick);
        DockPanel.SetDock(coverSide, Dock.Right);
        page.Children.Add(coverSide);

        // the scroll bar exactly halfway between the fields and the cover: the fields end 16 px before the list's edge,
        // the list reaches 8.5 px into the cover's 16 px margin, and the 2.5 px bar sits 3 px from the list's edge
        // (its middle 11.75 px from each)
        form.Margin = new Thickness(22, 0, 16, 10);
        scroll.Margin = new Thickness(0, 0, -8.5, 0);
        scroll.Content = form;
        page.Children.Add(scroll);

        cardBody.Children.Add(page);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => SizeCard();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { AskClose(close); e.Handled = true; }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { Save(); e.Handled = true; }
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    private string L(string key) => host.Loc[key];

    private void SizeCard()
    {
        card.Width = Math.Max(560, Math.Min(900, ActualWidth - 80));
        card.Height = Math.Max(360, Math.Min(720, ActualHeight - 60));
    }

    // ================================================================ open

    /// <summary>Edits a song (all its tags, read from the file) or many (an album: the fields they share).</summary>
    public void Begin(IReadOnlyList<LibTrack> items, bool album, string title, DesktopLook current)
    {
        CrashLog.Mark($"tags: editing {items.Count} song(s) from "
            + $"{items.Select(t => t.Album).Distinct(StringComparer.OrdinalIgnoreCase).Count()} album(s): {title}");
        if (items.Count == 0) return;
        look = current;
        tracks = items.ToList();
        wholeAlbum = album || tracks.Count > 1;
        busy = false;
        pendingChanges = null;
        candidates.Clear();
        currentCover = null;
        covers.Children.Clear();
        covers.Visibility = Visibility.Collapsed;
        fields.Clear();
        filterBox.Text = "";
        heading.Text = L(wholeAlbum ? "tags.title_album" : "tags.title_track") + "  ·  " + title;
        ShowSideCover(tracks[0].Url);
        pickedId = null;
        useCover.Visibility = Visibility.Collapsed;
        info.Text = wholeAlbum ? host.Loc.Format("tags.album_info", tracks.Count) : "";
        status.Text = "";
        many.Clear();
        if (tracks.Count > 1 && tracks.Count <= 300)
        {
            // several songs (chosen together, or an album): every song's tags read from its file, then all the fields, "various" where they differ
            status.Text = L("tags.loading");
            foreach (LibTrack t in tracks) host.Send(new { cmd = "get_tags", url = t.Url });
            FallbackFields(album);
        }
        else if (wholeAlbum)
        {
            // (songs chosen together, not a whole album: their artist too)
            IEnumerable<string> keys = album ? TagEditorScreen.ManyKeysFor(tracks) : new[] { "artist" }.Concat(TagEditorScreen.ManyKeysFor(tracks));
            foreach (string key in keys)
            {
                var def = Array.Find(TagEditorScreen.TrackFields, f => f.Key == key);
                if (def.Key == null) def = Array.Find(TagEditorScreen.ExtraFields, f => f.Key == key);
                if (def.Key == null) continue;
                List<string> values = tracks.Select(t => key == "artist" ? t.Artist : TagEditorScreen.ValueOf(t, key)).Distinct().ToList();
                fields.Add(NewField(def.Key, def.Label, def.Numeric, values.Count == 1 ? values[0] : "", values.Count > 1));
            }
            AddRomanFields();
        }
        else
        {
            status.Text = L("tags.loading");
            host.Send(new { cmd = "get_tags", url = tracks[0].Url });
        }
        Restyle(current);
        Visibility = Visibility.Visible;
        SizeCard();
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        // (it rises in, fading: no zoom)
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        Dispatcher.BeginInvoke(new Action(() => fields.FirstOrDefault()?.Box.Focus()), System.Windows.Threading.DispatcherPriority.Input);
    }

    // the songs' tags as they come (songs chosen together)
    private readonly Dictionary<string, JsonElement> many = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Until every song's tags came: the fields the library knows.</summary>
    private void FallbackFields(bool album)
    {
        fields.Clear();
        IEnumerable<string> keys = album ? TagEditorScreen.ManyKeysFor(tracks) : new[] { "artist" }.Concat(TagEditorScreen.ManyKeysFor(tracks));
        foreach (string key in keys)
        {
            var def = Array.Find(TagEditorScreen.TrackFields, f => f.Key == key);
            if (def.Key == null) def = Array.Find(TagEditorScreen.ExtraFields, f => f.Key == key);
            if (def.Key == null) continue;
            List<string> values = tracks.Select(t => key == "artist" ? t.Artist : TagEditorScreen.ValueOf(t, key)).Distinct().ToList();
            fields.Add(NewField(def.Key, def.Label, def.Numeric, values.Count == 1 ? values[0] : "", values.Count > 1));
        }
        AddRomanFields();
    }

    /// <summary>All the songs' tags came: every field but the title and the number, with what they share.</summary>
    private void BuildManyFields()
    {
        fields.Clear();
        List<JsonElement> all = tracks.Select(t => many.TryGetValue(t.Url, out JsonElement e) ? e : default).Where(e => e.ValueKind == JsonValueKind.Object).ToList();
        foreach (var (key, label, numeric) in TagEditorScreen.TrackFields.Concat(TagEditorScreen.ExtraFields))
        {
            if (key is "title" or "track_no") continue;   // (each song's own)
            bool known = TagEditorScreen.TrackFields.Any(f => f.Key == key) || all.Any(e => e.TryGetProperty(key, out _))
                || (key is not "movement_name" and not "movement" && TagEditorScreen.AlwaysFor(tracks).Contains(key));
            if (!known) continue;
            List<string> values = all.Select(e => e.Str(key) ?? "").Distinct().ToList();
            fields.Add(NewField(key, label, numeric, values.Count == 1 ? values[0] : "", values.Count > 1));
        }
        AddRomanFields();
        status.Text = "";
        BuildForm();
        FillLanguage();
    }

    /// <summary>
    /// The romanized names (an artist, album or title in another script): shown as fields of their own, after the tags.
    /// They aren't written in the files — they're Lyra's romanizations (empty: worked out by itself again).
    /// </summary>
    private void AddRomanFields()
    {
        string Value(string key) => fields.FirstOrDefault(f => f.Key == key)?.Original ?? "";
        foreach ((string key, string source, string label) in new[]
                 {
                     ("roman:artist", "artist", "tags.roman_artist"), ("roman:album_artist", "album_artist", "tags.roman_album_artist"),
                     ("roman:album", "album", "tags.roman_album"), ("roman:title", "title", "tags.roman_title"),
                     ("roman:disc_name", "disc_name", "tags.roman_disc_name"),
                 })
        {
            string name = Value(source).Trim();
            if (name.Length == 0 || !Romanizer.NeedsRomanization(name) || fields.Any(f => f.Key == key)) continue;
            if (source == "album_artist" && name == Value("artist").Trim()) continue;
            fields.Add(NewField(key, label, false, host.RomanizationOf(name) ?? "", false));
            romanOf[key] = name;
        }
    }

    private readonly Dictionary<string, string> romanOf = new();   // a romanized field's key → the name it's for

    private Field NewField(string key, string labelKey, bool numeric, string value, bool mixed) =>
        new() { Key = key, Label = L(labelKey), Numeric = numeric, Original = value, Mixed = mixed };

    /// <summary>The song's tags, read from the file (a song only).</summary>
    public void OnTags(JsonElement message)
    {
        if (!IsOpen || tracks.Count == 0) return;
        if (tracks.Count > 1)
        {
            // one of the songs chosen together
            string? url = message.Str("url");
            if (url == null || !tracks.Any(t => string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase))) return;
            if (message.Obj("tags") is JsonElement each) many[url] = each.Clone();
            if (many.Count >= tracks.Count && !fields.Any(f => f.Dirty)) BuildManyFields();
            else if (many.Count < tracks.Count) status.Text = host.Loc.Format("tags.progress", many.Count, tracks.Count);
            return;
        }
        if (wholeAlbum || message.Str("url") != tracks[0].Url) return;
        if (message.Obj("tags") is not JsonElement all) return;
        fields.Clear();
        foreach (var (key, label, numeric) in TagEditorScreen.TrackFields)
            fields.Add(NewField(key, label, numeric, all.Str(key) ?? "", false));
        // (a classical song's work, part and movement, a soundtrack's franchise: shown even when the file has none yet)
        string[] always = TagEditorScreen.AlwaysFor(tracks);
        foreach (var (key, label, numeric) in TagEditorScreen.ExtraFields)
            if (all.ValueKind == JsonValueKind.Object && all.TryGetProperty(key, out _) || always.Contains(key))
                if (!fields.Any(f => f.Key == key))
                    fields.Add(NewField(key, label, numeric, all.ValueKind == JsonValueKind.Object ? all.Str(key) ?? "" : "", false));
        List<string> parts = new();
        if (message.Obj("properties") is JsonElement props)
            foreach (string key in new[] { "format", "bitrate", "sample_rate" })
                if (props.Str(key) is { Length: > 0 } v) parts.Add(v);
        info.Text = string.Join("  ·  ", parts);
        AddRomanFields();
        status.Text = "";
        BuildForm();
        FillLanguage();
    }

    // ================================================================ drawing

    public void Restyle(DesktopLook current)
    {
        look = current;
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);
        heading.Foreground = look.TextBrush;
        heading.FontFamily = look.TitleFont;
        info.Foreground = status.Foreground = look.DimBrush;
        info.FontFamily = status.FontFamily = look.Font;
        close.SetLook(look.SecondaryBrush, look.HoverBrush);
        scroll.BarBrush = look.SecondaryBrush;
        filterBox.Foreground = look.TextBrush;
        filterBox.CaretBrush = look.TextBrush;
        filterHint.Foreground = look.DimBrush;
        filterHint.FontFamily = filterBox.FontFamily = look.Font;
        filterHint.Text = L("tags.filter");
        if (filterFrame != null) filterFrame.Background = look.HoverBrush;
        BuildButtons();
        BuildForm();
    }

    /// <summary>Which group a field belongs to (its heading in the editor).</summary>
    private static string GroupOf(string key) => key switch
    {
        "roman:artist" or "roman:album_artist" or "roman:album" or "roman:title" or "roman:disc_name" or "romanized" or "translated" => "roman",
        "composer" or "work" or "opus" or "work_key" or "composed" or "section" or "movement_name" or "movement" or "movement_total"
            or "conductor" or "orchestra" or "soloists" or "choir" or "arranger" or "lyricist" => "classical",
        "franchise" or "st_type" or "st_title" or "score_kind" => "soundtrack",
        "artist_sort" or "album_artist_sort" or "title_sort" or "album_sort" or "composer_sort" => "sort",
        "title" or "artist" or "album" or "album_artist" or "year" or "track_no" or "track_count" or "disc_no" or "disc_count"
            or "genre" or "release_type" or "media_type" or "release_version" or "version_of" or "version_kind" or "disc_name" or "category" => "main",
        _ => "other",
    };

    private static readonly string[] GroupOrder = { "main", "classical", "soundtrack", "roman", "sort", "other" };

    private void BuildForm()
    {
        form.Children.Clear();
        // each group under its heading, its fields in two columns
        Dictionary<string, UniformGrid> grids = new();
        groupViews.Clear();
        foreach (string group in GroupOrder)
        {
            if (!fields.Any(f => GroupOf(f.Key) == group)) continue;
            UniformGrid grid = new() { Columns = 2 };
            grids[group] = grid;
            Border? foldBar = null;
            Action repaint = () => { };
            // a heading that folds its fields away (the main tags are always there); each group remembers its state
            if (group != "main")
            {
                string name = group;
                TextBlock arrow = new()
                {
                    FontSize = 10, FontFamily = look.Font, Foreground = look.DimBrush,
                    Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                };
                TextBlock text = new()
                {
                    Text = L("tags.group_" + group), FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
                    Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center,
                };
                StackPanel line = new() { Orientation = Orientation.Horizontal };
                line.Children.Add(arrow);
                line.Children.Add(text);
                Border fold = new()
                {
                    Child = line, Cursor = Cursors.Hand, Background = Brushes.Transparent, Padding = new Thickness(8, 5, 8, 3),
                    CornerRadius = new CornerRadius(DesktopLook.R(6)), Margin = new Thickness(0, 12, 0, 0),
                };
                void Paint()
                {
                    bool shut = host.Config.TagGroupsFolded.Contains(name);
                    arrow.Text = shut ? "\u25B8" : "\u25BE";
                    grid.Visibility = shut ? Visibility.Collapsed : Visibility.Visible;
                }
                fold.MouseEnter += (_, _) => fold.Background = look.HoverBrush;
                fold.MouseLeave += (_, _) => fold.Background = Brushes.Transparent;
                fold.MouseLeftButtonUp += (_, _) =>
                {
                    if (!host.Config.TagGroupsFolded.Remove(name)) host.Config.TagGroupsFolded.Add(name);
                    Paint();
                };
                Paint();
                foldBar = fold;
                repaint = Paint;
                form.Children.Add(fold);
            }
            groupViews.Add((group, grid, foldBar, repaint));
            form.Children.Add(grid);
        }
        foreach (Field f in fields)
        {
            StackPanel cell = new() { Margin = new Thickness(6, 6, 6, 8) };
            cell.Children.Add(new TextBlock { Text = f.Label, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(2, 0, 0, 4) });
            f.Box = new TextBox
            {
                Text = f.Original,
                FontSize = 13.5,
                FontFamily = look.Font,
                Foreground = look.TextBrush,
                CaretBrush = look.TextBrush,
                SelectionBrush = look.AccentBrush,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 6, 8, 6),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            // "various" shown in an album's field whose songs differ (typing gives them all the same)
            f.Hint = new TextBlock
            {
                Text = f.Mixed ? L("tags.various") : "", FontSize = 13.5, FontFamily = look.Font, FontStyle = FontStyles.Italic,
                Foreground = look.DimBrush, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            };
            Grid box = new();
            box.Children.Add(f.Hint);
            box.Children.Add(f.Box);
            f.Frame = new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = look.HoverBrush, BorderThickness = new Thickness(0, 0, 0, 1.5), Child = box };
            Field field = f;
            f.Box.TextChanged += (_, _) =>
            {
                if (field.Numeric && field.Box.Text.Any(c => !char.IsDigit(c)))
                {
                    int caret = field.Box.CaretIndex;
                    field.Box.Text = new string(field.Box.Text.Where(char.IsDigit).ToArray());
                    field.Box.CaretIndex = Math.Min(caret, field.Box.Text.Length);
                }
                PaintField(field);
                PaintButtons();
            };
            f.Box.GotKeyboardFocus += (_, _) => PaintField(field);
            f.Box.LostKeyboardFocus += (_, _) => PaintField(field);
            PaintField(f);
            cell.Children.Add(f.Frame);
            grids[GroupOf(f.Key)].Children.Add(cell);
        }
        BuildQuick();
        ApplyFilter();
        PaintButtons();
    }

    /// <summary>The LANGUAGE field, when empty, takes the language the titles are written in (saved with the next save).</summary>
    private void FillLanguage()
    {
        Field? f = fields.FirstOrDefault(x => x.Key == "x_language");
        if (f == null || f.Mixed || f.Box.Text.Trim().Length > 0) return;
        string guess = AlbumLanguage.Detected(tracks.Select(t => t.Title).Concat(tracks.Select(t => t.Album)));
        if (guess.Length > 0) f.Box.Text = guess;
    }

    private static string Current(LibTrack t, string key) => key switch
    {
        "release_version" => t.ReleaseVersion,
        "version_kind" => t.VersionKind,
        "version_of" => t.VersionOf,
        "category" => t.Category,
        "x_language" => t.Custom != null && t.Custom.TryGetValue("x_language", out string? language) ? language : "",
        _ => TagEditorScreen.ValueOf(t, key),
    };

    /// <summary>Under the artwork: a button each for the tags picked from what the library already has (category, release type, edition,
    /// media type, version type). The fields stay as they are, typeable: this is a shortcut.</summary>
    private void BuildQuick()
    {
        quick.Children.Clear();
        void Add(string labelKey, string key, string[] fixedValues)
        {
            Field? field = fields.FirstOrDefault(f => f.Key == key);
            if (field == null) return;
            Border b = new()
            {
                CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand, Background = look.HoverBrush,
                Child = new TextBlock { Text = L(labelKey) + "  \u25BE", FontSize = 12.5, FontFamily = look.Font, Foreground = look.TextBrush },
            };
            b.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                List<string> values = fixedValues.Concat(host.Library.AllTracks.Select(t => Current(t, key)))
                    .Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase).ToList();
                List<DeskMenu.Item> items = new();
                foreach (string v in values) { string chosen = v; items.Add(new DeskMenu.Item(key == "category" ? CategoryName(v) : v, () => field.Box.Text = chosen)); }
                if (items.Count == 0) items.Add(new DeskMenu.Item(L("tags.pick_none"), null));
                else { items.Add(DeskMenu.Item.Line); items.Add(new DeskMenu.Item(L("tags.pick_clear"), () => field.Box.Text = "", "clear")); }
                DeskMenu.Show(b, look, items);
            };
            quick.Children.Add(b);
        }
        Add("tags.pick_category", "category", new[] { "modern", "classical", "soundtracks" });
        Add("tags.pick_release_type", "release_type", Array.Empty<string>());
        Add("tags.pick_edition", "release_version", Array.Empty<string>());
        Add("tags.pick_media", "media_type", Array.Empty<string>());
        Add("tags.pick_version", "version_kind", new[] { "remix", "instrumental", "live", "cover" });
        Add("tags.pick_language", "x_language", new[] { "English", "Japanese", "Portuguese", "Spanish", "Korean", "Chinese", "French", "German", "Italian", "Russian", "Instrumental" });
    }

    private string CategoryName(string v) => v switch
    {
        "modern" => L("category.modern"), "classical" => L("category.classical"), "soundtracks" => L("category.soundtracks"), _ => v,
    };

    /// <summary>The filter box: only the fields whose name, tag or text has what is typed stay; a group with none gives way.</summary>
    private void ApplyFilter()
    {
        string q = filterBox.Text.Trim();
        filterHint.Visibility = filterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (Field f in fields)
        {
            if (f.Frame?.Parent is not FrameworkElement cell) continue;
            bool hit = q.Length == 0 || f.Label.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                || f.Key.Contains(q, StringComparison.OrdinalIgnoreCase) || f.Box.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            cell.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach ((string group, UniformGrid grid, Border? fold, Action paint) in groupViews)
        {
            if (q.Length == 0) { if (fold != null) fold.Visibility = Visibility.Visible; paint(); continue; }
            bool any = fields.Any(f => GroupOf(f.Key) == group && f.Frame?.Parent is FrameworkElement c && c.Visibility == Visibility.Visible);
            grid.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (fold != null) fold.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void PaintField(Field f)
    {
        f.Hint.Visibility = f.Box.Text.Length == 0 && f.Mixed ? Visibility.Visible : Visibility.Collapsed;
        f.Frame.BorderBrush = f.Dirty ? look.AccentBrush : f.Box.IsKeyboardFocused ? look.SecondaryBrush : Brushes.Transparent;
    }

    private Border Button(string textKey, Action run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 8),
            Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock
            {
                Text = L(textKey), FontSize = 13, FontFamily = look.Font,
                FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
            },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = b.IsEnabled ? 1 : 0.45;
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (b.IsEnabled && !busy) run();
        };
        return b;
    }

    private void BuildButtons()
    {
        buttons.Children.Clear();
        coverButton = Button("tags.find_cover", FindCover);
        Border fileCover = Button("tags.cover_file", CoverFromFile);
        Border noCover = Button("tags.cover_remove", () => { });   // (its menu: below)
        noCover.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (busy || tracks.Count == 0) return;
            DeskMenu.Show(noCover, look, new List<DeskMenu.Item>
            {
                new(L("tags.cover_remove_ask"), null),
                DeskMenu.Item.Line,
                new(L("tags.cover_remove_go"), () =>
                {
                    busy = true;
                    status.Text = L("tags.cover_applying");
                    PaintButtons();
                    host.Send(new { cmd = "remove_cover", urls = tracks.Select(t => t.Url).ToList() });
                }, "clear"),
                new(L("tags.cancel"), null, "back"),
            });
        };
        undoButton = Button("tags.undo_last", () => host.Send(new { cmd = "list_backups" }));
        revertButton = Button("tags.revert_all", () =>
        {
            foreach (Field f in fields) f.Box.Text = f.Original;
        });
        saveButton = Button("tags.save", Save, main: true);
        // the tag tools for these songs: their tags downloaded again (MusicBrainz, then VGMdb / Discogs), and cleaned up
        Border download = Button("review.retag", () => host.RetagAlbums(tracks.Select(t => t.Url).ToList()));   // (a release picker or a "Tag lookups" page: Settings › Library)
        Border clean = Button("tools.clean", () =>
        {
            host.Send(new { cmd = "clean_tags", urls = tracks.Select(t => t.Url).ToList() });
            host.ShowToast(host.Loc.Format("tools.clean_started", tracks.Count));
        });
        Border saveCover = Button("tags.cover_save", SaveCoverToFile);
        // the songs looked up on MusicBrainz: by their tags, or by what they sound like (AcoustID); the releases found are picked from a list
        Border? find = null;
        find = Button("tags.find_release", () =>
        {
            List<string> urlsOf = tracks.Select(t => t.Url).ToList();
            DeskMenu.Show(find!, look, new List<DeskMenu.Item>
            {
                new(L("picker.method_tags"), () => { host.ShowReleaseSearching(L("review.mb_searching")); host.Send(new { cmd = "mb_lookup", urls = urlsOf, method = "tags", auto = false }); }, "search"),
                new(L("picker.method_sound"), () => { host.ShowReleaseSearching(L("tags.by_sound_listening")); host.Send(new { cmd = "mb_lookup", urls = urlsOf, method = "fingerprint", auto = false }); }, "search"),
            });
        });
        foreach (Border b in new[] { download, find, clean, coverButton, fileCover, saveCover, noCover, undoButton, revertButton, saveButton }) buttons.Children.Add(b);
    }

    /// <summary>A field filled in from elsewhere (the sound lookup): as if it had been typed.</summary>
    private void Put(string key, string value)
    {
        Field? field = fields.FirstOrDefault(f => f.Key == key);
        if (field == null) return;
        field.Box.Text = value;
    }

    /// <summary>The album's artwork written out as a picture file, where the user says (Windows' save box).</summary>
    private void SaveCoverToFile()
    {
        if (tracks.Count == 0) return;
        LibTrack first = tracks[0];
        string artist = string.IsNullOrWhiteSpace(first.AlbumArtist) ? first.Artist : first.AlbumArtist;
        string name = $"{artist} - {first.Album}".Trim(' ', '-');
        foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, ' ');
        Microsoft.Win32.SaveFileDialog box = new()
        {
            Title = L("tags.cover_save").TrimEnd('\u2026', '.'),
            FileName = (name.Length > 0 ? name : "cover") + ".jpg",
            Filter = "JPEG (*.jpg)|*.jpg|PNG (*.png)|*.png",
            AddExtension = true,
        };
        if (box.ShowDialog() != true) return;
        status.Text = L("tags.cover_saving");
        host.Send(new { cmd = "save_cover", url = first.Url, to = box.FileName });
    }

    /// <summary>The engine's answer: the artwork is on disk (or it could not be written).</summary>
    public void OnCoverSaved(JsonElement message)
    {
        string path = message.Str("path") ?? "";
        status.Text = "";
        host.ShowToast(host.Loc.Format("tags.cover_saved", Path.GetFileName(path)));
    }

    /// <summary>A picture from the computer (Windows' file picker) put in the songs as their cover.</summary>
    private void CoverFromFile()
    {
        if (busy || tracks.Count == 0) return;
        Microsoft.Win32.OpenFileDialog pick = new()
        {
            Filter = L("tags.cover_file_filter") + "|*.jpg;*.jpeg;*.png;*.webp;*.bmp",
            InitialDirectory = System.IO.Path.GetDirectoryName(tracks[0].Url) ?? "",
        };
        if (pick.ShowDialog() != true) return;
        byte[] data;
        try { data = System.IO.File.ReadAllBytes(pick.FileName); }
        catch (Exception ex) { status.Text = ex.Message; return; }
        busy = true;
        status.Text = L("tags.cover_applying");
        PaintButtons();
        host.Send(new { cmd = "set_cover", urls = tracks.Select(t => t.Url).ToList(), data = Convert.ToBase64String(data) });
    }

    private void PaintButtons()
    {
        int dirty = fields.Count(f => f.Dirty);
        foreach (Border b in new[] { saveButton, revertButton })
        {
            b.IsEnabled = dirty > 0 && !busy;
            b.Opacity = b.IsEnabled ? 1 : 0.45;
        }
        if (saveButton.Child is TextBlock t) t.Text = L("tags.save") + (dirty > 0 ? $"  ({dirty})" : "");
    }

    // ================================================================ closing

    private void AskClose(UIElement at)
    {
        if (!fields.Any(f => f.Dirty) || busy)
        {
            Close();
            return;
        }
        DeskMenu.Show(at, look, new List<DeskMenu.Item>
        {
            new(L("tags.save"), Save),
            new(L("tags.discard"), Close, "clear"),
            new(L("tags.keep_editing"), null, "back"),
        });
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity < 0.05) Visibility = Visibility.Collapsed;
        };
        card.BeginAnimation(OpacityProperty, away);
        Keyboard.ClearFocus();
        Window.GetWindow(this)?.Focus();
    }

    // ================================================================ saving

    private void Save()
    {
        if (busy) return;
        // the romanized names: Lyra's own, saved at once (not in the files)
        bool romanSaved = false;
        foreach (Field f in fields.Where(f => f.Dirty && f.Key.StartsWith("roman:", StringComparison.Ordinal)).ToList())
        {
            if (romanOf.TryGetValue(f.Key, out string? name)) host.SetRomanization(name, f.Box.Text.Trim());
            f.Original = f.Box.Text;
            romanSaved = true;
        }
        if (host.Config.AutoSortTags)
        {
            // the empty sort tags take their names (artist sort = artist...)
            foreach ((string sort, string name) in new[] { ("artist_sort", "artist"), ("album_artist_sort", "album_artist"), ("title_sort", "title"), ("album_sort", "album"), ("composer_sort", "composer") })
            {
                Field? s = fields.FirstOrDefault(f => f.Key == sort), n = fields.FirstOrDefault(f => f.Key == name);
                if (s != null && n != null && s.Box.Text.Trim().Length == 0 && n.Box.Text.Trim().Length > 0 && !n.Mixed) s.Box.Text = n.Box.Text.Trim();
            }
        }
        Dictionary<string, string> changes = fields.Where(f => f.Dirty && !f.Key.StartsWith("roman:", StringComparison.Ordinal)).ToDictionary(f => f.Key, f => f.Box.Text.Trim());
        if (changes.Count == 0 && romanSaved)
        {
            status.Text = L("tags.saved");
            PaintButtons();
            return;
        }
        if (changes.Count == 0)
        {
            host.ShowToast(L("tags.no_changes"));
            return;
        }
        busy = true;
        pendingChanges = changes;
        pendingUrls = tracks.Select(t => t.Url).ToList();
        status.Text = L("tags.saving");
        PaintButtons();
        host.Send(new { cmd = "set_tags", urls = pendingUrls, tags = changes });
    }

    public void OnJobProgress(JsonElement message)
    {
        if (!busy) return;
        status.Text = host.Loc.Format("tags.progress", (int)message.Num("done"), (int)message.Num("total"));
    }

    public void OnJobDone(JsonElement message)
    {
        if (!busy) return;
        busy = false;
        status.Text = "";
        int failed = (int)message.Num("failed_count");
        if (failed > 0)
        {
            string detail = "";
            foreach (JsonElement f in message.Arr("failures")) { detail = f.Str("error") ?? ""; break; }
            status.Text = host.Loc.Format("tags.failed", failed, detail);
            pendingChanges = null;
            PaintButtons();
            return;
        }
        switch (message.Str("kind") ?? "")
        {
            case "set_tags":
                if (pendingChanges != null)
                {
                    host.Library.ApplyTagChanges(pendingUrls, pendingChanges);
                    foreach (Field f in fields)
                        if (f.Dirty)
                        {
                            f.Original = f.Box.Text.Trim();
                            f.Mixed = false;
                            PaintField(f);
                        }
                }
                status.Text = L("tags.saved");
                break;
            case "set_cover":
                host.Covers.Forget(host.Library.WithBundleMates(tracks.Select(t => t.Url)));
                host.Library.NotifyChanged();
                status.Text = L("tags.cover_applied");
                covers.Visibility = Visibility.Collapsed;
                ShowSideCover(tracks[0].Url);   // (the new one, with its real size)
                break;
            case "undo":
                status.Text = L("tags.undone");
                host.ReloadLibrary();
                if (!wholeAlbum && tracks.Count > 0) host.Send(new { cmd = "get_tags", url = tracks[0].Url });
                break;
        }
        pendingChanges = null;
        PaintButtons();
    }

    // ================================================================ covers

    private Border useCover = null!;
    private string? pickedId;
    private string sideNowText = "";

    /// <summary>"Use this cover": the chosen one is downloaded (full size) and put in the songs.</summary>
    private void UsePickedCover()
    {
        if (pickedId == null || busy) return;
        busy = true;
        status.Text = L("tags.cover_applying");
        useCover.Visibility = Visibility.Collapsed;
        PaintButtons();
        host.Send(new { cmd = "apply_cover", candidate_id = pickedId, urls = tracks.Select(t => t.Url).ToList() });
        pickedId = null;
    }

    private readonly Border sideCover = new() { Width = 190, Height = 190, CornerRadius = new CornerRadius(8) };
    private readonly TextBlock sideCoverInfo = new() { FontSize = 12, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
    private int sideVersion;

    /// <summary>The cover in the file (else the folder's picture), shown whole beside the fields, with its resolution.</summary>
    private void ShowSideCover(string url)
    {
        int mine = ++sideVersion;
        sideCover.Background = look.HoverBrush;
        sideCoverInfo.Foreground = look.DimBrush;
        sideCoverInfo.FontFamily = look.Font;
        sideCoverInfo.Text = "";
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            byte[]? bytes = null;
            string where = "";
            try
            {
                if (System.IO.File.Exists(url))
                {
                    bytes = HtpcPlayer.Core.Local.TagIO.ReadPicture(url);
                    where = L("tags.cover_in_file");
                    if (bytes == null && HtpcPlayer.Core.Local.CoverFinder.FolderCover(url) is string folder && System.IO.File.Exists(folder))
                    {
                        bytes = System.IO.File.ReadAllBytes(folder);
                        where = L("tags.cover_in_folder");
                    }
                }
                BitmapSource? image = bytes == null ? null : ImageTools.DecodeAny(bytes, 400);
                (int w, int h) = bytes == null ? (0, 0) : ImageTools.SizeOf(bytes);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (mine != sideVersion) return;
                    if (image == null) { sideCoverInfo.Text = L("tags.cover_none_here"); return; }
                    sideCover.Background = new ImageBrush(image) { Stretch = Stretch.Uniform };
                    sideCoverInfo.Text = sideNowText = (w > 0 ? $"{w} × {h}" : "") + (where.Length > 0 ? "\n" + where : "");
                }));
            }
            catch
            {
                // (no picture: the frame stays empty)
            }
        });
    }

    private void FindCover()
    {
        if (tracks.Count == 0) return;
        LibTrack first = tracks[0];
        string artist = string.IsNullOrWhiteSpace(first.AlbumArtist) ? first.Artist : first.AlbumArtist;
        candidates.Clear();
        currentCover = null;
        covers.Children.Clear();
        covers.Visibility = Visibility.Collapsed;
        status.Text = L("tags.cover_searching");
        host.Send(new { cmd = "search_covers", artist, album = first.Album, url = first.Url });
    }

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
                BitmapSource image = ImageTools.Decode(Convert.FromBase64String(c.Str("preview") ?? ""), 320);
                string text = string.Join("  ·  ", new[] { c.Str("title") ?? "", source, c.Str("year") ?? "", c.Str("size_hint") ?? "" }.Where(x => x.Length > 0));
                candidates.Add((c.Str("id") ?? "", text, image));
            }
            catch
            {
                // an unreadable preview
            }
        }
    }

    /// <summary>The covers found, in a row under the fields (the cover now first): a click applies one.</summary>
    public void OnCoverSearchDone()
    {
        status.Text = "";
        covers.Children.Clear();
        if (candidates.Count == 0)
        {
            status.Text = L("tags.cover_none");
            return;
        }
        if (currentCover is { } now) covers.Children.Add(CoverTile(now.Label, now.Image, null));
        foreach (var c in candidates.Take(12)) covers.Children.Add(CoverTile(c.Label, c.Image, c.Id));
        covers.Visibility = Visibility.Visible;
        status.Text = L("tags.cover_pick");
    }

    private FrameworkElement CoverTile(string label, BitmapSource image, string? id)
    {
        Border tile = new()
        {
            Width = 92, Height = 92, Margin = new Thickness(0, 0, 8, 8),
            CornerRadius = new CornerRadius(DesktopLook.R(6)),
            Background = new ImageBrush(image) { Stretch = Stretch.Uniform },
            BorderThickness = new Thickness(2),
            BorderBrush = id == null ? look.AccentBrush : Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = label,
        };
        tile.MouseEnter += (_, _) => { if (pickedId != id || id == null) tile.Opacity = 0.85; };
        tile.MouseLeave += (_, _) => tile.Opacity = 1;
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            // chosen, not downloaded: shown big at the right with its source and size, and "Use this cover" applies it
            pickedId = id;
            foreach (Border other in covers.Children.OfType<Border>()) other.BorderBrush = Brushes.Transparent;
            tile.BorderBrush = look.AccentBrush;
            sideCover.Background = new ImageBrush(image) { Stretch = Stretch.Uniform };
            sideCoverInfo.Text = id == null ? sideNowText : label.Replace("  ·  ", "\n");
            useCover.Visibility = id == null ? Visibility.Collapsed : Visibility.Visible;
            status.Text = id == null ? "" : L("tags.cover_picked");
        };
        return tile;
    }

    public void OnCoverFailed(JsonElement message)
    {
        busy = false;
        status.Text = host.Loc.Format("tags.cover_failed", message.Str("error") ?? "");
        PaintButtons();
    }

    // ================================================================ undo

    public void OnBackups(JsonElement message)
    {
        string? id = null;
        int files = 0;
        foreach (JsonElement b in message.Arr("backups"))
        {
            id = b.Str("id");
            files = (int)b.Num("files");
            break;   // (the newest first)
        }
        if (id == null)
        {
            status.Text = L("tags.no_backups");
            return;
        }
        string backupId = id;
        DeskMenu.Show(undoButton, look, new List<DeskMenu.Item>
        {
            new(host.Loc.Format("tags.undo_title", files), null),
            DeskMenu.Item.Line,
            new(L("tags.undo_confirm"), () =>
            {
                busy = true;
                status.Text = L("tags.undoing");
                PaintButtons();
                host.Send(new { cmd = "undo_tags", backup_id = backupId });
            }, "back"),
            new(L("tags.cancel"), null, "clear"),
        });
    }

    /// <summary>A message for the editor (while it is open): true when it was one.</summary>
    public bool OnMessage(string type, JsonElement m)
    {
        if (!IsOpen) return false;
        switch (type)
        {
            case "tags": OnTags(m); return true;
            case "job_progress": OnJobProgress(m); return true;
            case "job_done": OnJobDone(m); return true;
            case "cover_current": OnCoverCurrent(m); return true;
            case "cover_candidates": OnCoverCandidates(m); return true;
            case "cover_search_done": OnCoverSearchDone(); return true;
            case "cover_apply_failed": OnCoverFailed(m); return true;
            case "cover_saved": OnCoverSaved(m); return true;
            case "backups": OnBackups(m); return true;
        }
        return false;
    }
}
