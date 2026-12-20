using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>What the picker does with a choice (the tag editor's lookup and the review's lookup answer differently).</summary>
public sealed record ReleasePickerActions(Action<string> Choose, Action<string, string, string, string> Search, Action Skip);

/// <summary>
/// The releases a lookup found, to pick from: a frosted, see-through card with the list on the left and, on the right, what is
/// known of the release under the mouse (its cover, label, formats, genres and songs). A click picks it. The side's details come
/// from MusicBrainz once and are kept on disk, so the same release is never asked for twice. The lookup can be made again by
/// tags or by the sound (AcoustID), on MusicBrainz, VGMdb or Discogs.
/// </summary>
public sealed class DesktopReleasePicker : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 980, Height = 600 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    // (made anew with each look: a control still held by an earlier card can't be put in a new one)
    private StackPanel list = new();
    private StackPanel side = new();
    private TextBlock status = new();
    private string searchingText = "";   // not empty while a lookup is under way
    private DeskFloat? floating;
    private ReleasePickerActions? actions;
    private JsonElement data;
    private string hovered = "";
    private readonly Dictionary<string, JsonElement> peeked = new();
    private readonly Dictionary<string, Border> rows = new();

    public DesktopReleasePicker(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        Focusable = true;
        FocusVisualStyle = null;
        MouseLeftButtonUp += (_, e) => { if (e.OriginalSource == this) Skip(); };
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        card.Child = cardBody;
        Children.Add(card);
        SizeChanged += (_, _) =>
        {
            card.MaxHeight = Math.Max(380, ActualHeight * 0.92);
            card.MaxWidth = Math.Max(520, ActualWidth * 0.94);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Skip();
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>Shows what a lookup found (the engine's mb_candidates or review_candidates message).</summary>
    public void Open(JsonElement found, DesktopLook current, ReleasePickerActions what)
    {
        look = current;
        data = found.Clone();
        actions = what;
        hovered = "";
        searchingText = "";
        Build();
        Appear();
    }

    /// <summary>The picker opens at once, saying a lookup is under way (what it finds takes its place).</summary>
    public void OpenSearching(DesktopLook current, string text, string artist = "", string album = "", string source = "musicbrainz", string method = "tags")
    {
        look = current;
        string json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["artist"] = artist, ["album"] = album, ["source"] = source, ["method"] = method, ["candidates"] = Array.Empty<object>(),
        });
        using JsonDocument doc = JsonDocument.Parse(json);
        data = doc.RootElement.Clone();
        hovered = "";
        searchingText = text;
        Build();
        Appear();
    }

    /// <summary>A lookup that failed while the picker is open (or was waiting for it).</summary>
    public void OnFailed(string message)
    {
        if (!IsOpen || searchingText.Length == 0) return;
        searchingText = "";
        PaintStatus(message, false);
        list.Children.Clear();
        list.Children.Add(new TextBlock { Text = message, FontSize = 13.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 8, 6, 0) });
    }

    private void Appear()
    {
        if (!IsOpen)
        {
            Visibility = Visibility.Visible;
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            TranslateTransform rise = new(0, 18);
            card.RenderTransform = rise;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        }
        else card.BeginAnimation(OpacityProperty, new DoubleAnimation(card.Opacity, 1, Motion.DeskMs(120)));   // (also when it was fading out)
        Focus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) => { if (card.Opacity < 0.05) Visibility = Visibility.Collapsed; };
        card.BeginAnimation(OpacityProperty, away);
    }

    private string L(string key) => host.Loc[key];

    private void Skip()
    {
        ReleasePickerActions? a = actions;
        actions = null;
        Close();
        a?.Skip();
    }

    private void PaintStatus(string text, bool? good)
    {
        status.Text = (good == true ? "✓  " : good == false ? "✗  " : "⟳  ") + text;
        status.Foreground = good == true ? look.AccentBrush : good == false ? look.DimBrush : look.SecondaryBrush;
        if (good == null) status.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        else status.BeginAnimation(OpacityProperty, null);
    }

    private void Choose(string id)
    {
        ReleasePickerActions? a = actions;
        actions = null;
        Close();
        host.ShowToast(L("tools.mb_loading"));
        a?.Choose(id);
    }

    private void Build()
    {
        double radius = DesktopLook.R(12);
        card.CornerRadius = new CornerRadius(radius);
        card.BorderBrush = look.DividerBrush;
        if (glass == null)
        {
            glass = new DeskGlass(scene, card, look, radius, 30);
            cardBody.Children.Insert(0, glass);
        }
        else glass.SetLook(look, radius);
        while (cardBody.Children.Count > 1) cardBody.Children.RemoveAt(1);
        list = new StackPanel();
        side = new StackPanel();
        status = new TextBlock { FontSize = 12.5, FontFamily = look.Font, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock heading = new() { FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock subheading = new() { FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        rows.Clear();

        string source = data.Str("source") ?? "musicbrainz";
        string method = data.Str("method") ?? "tags";
        string artist = data.Str("artist") ?? "", album = data.Str("album") ?? "";

        Grid layout = new() { Margin = new Thickness(22, 18, 22, 16) };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // the heading: where it was looked up and what for
        DockPanel head = new() { Margin = new Thickness(0, 0, 0, 12) };
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("tools.mb_skip"));
        close.Click += Skip;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        StackPanel titles = new();
        heading.Text = L("picker.title") + "  ·  " + L("review.source_" + source);
        heading.FontFamily = look.TitleFont;
        heading.Foreground = look.TextBrush;
        subheading.Text = method == "fingerprint" ? L("picker.by_sound") : string.Join("  —  ", new[] { artist, album }.Where(x => x.Length > 0));
        subheading.FontFamily = look.Font;
        subheading.Foreground = look.SecondaryBrush;
        titles.Children.Add(heading);
        titles.Children.Add(subheading);
        titles.Children.Add(status);
        head.Children.Add(titles);
        Grid.SetRow(head, 0);
        layout.Children.Add(head);
        floating ??= DeskFloat.Make(this, card, host.Config, "releasepicker");
        floating.DragBy(head);

        // the list (left) and the details (right)
        Grid middle = new();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ScrollViewer listScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = list, Margin = new Thickness(0, 0, 8, 0) };
        ScrollViewer sideScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = side, Margin = new Thickness(14, 0, 0, 0) };
        Border divider = new() { Width = 1, Background = look.DividerBrush, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 0, 2) };
        Grid.SetColumn(sideScroll, 1);
        middle.Children.Add(listScroll);
        middle.Children.Add(divider);
        middle.Children.Add(sideScroll);
        Grid.SetRow(middle, 1);
        layout.Children.Add(middle);

        string first = "";
        foreach (JsonElement c in data.Arr("candidates"))
        {
            string id = c.Str("id") ?? "";
            if (first.Length == 0) first = id;
            list.Children.Add(Row(c, id));
        }
        int found = data.Arr("candidates").Count();
        if (searchingText.Length > 0) PaintStatus(searchingText, null);
        else if (found > 0) PaintStatus(host.Loc.Format("picker.found", found), true);
        else PaintStatus(data.Str("error") is { Length: > 0 } ? L("picker.failed") : L("picker.nothing"), false);
        if (searchingText.Length > 0) { /* the list stays empty until the answer */ }
        else if (first.Length == 0)
        {
            string error = data.Str("error") ?? "";
            list.Children.Add(new TextBlock
            {
                Text = error switch
                {
                    "discogs_token" => L("review.discogs_token_needed"),
                    "acoustid_key" => L("tags.by_sound_no_key"),
                    "fpcalc" => L("picker.no_fpcalc"),
                    "acoustid_none" => L("tags.by_sound_none"),
                    { Length: > 0 } => host.Loc.Format("tools.mb_error", error),
                    _ => L("tools.mb_none"),
                },
                FontSize = 13.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 8, 6, 0),
            });
        }
        else Show(first);

        // how to look again, and the way out
        WrapPanel again = new();
        again.Children.Add(Chip(L("picker.method_tags"), method == "tags" && source == "musicbrainz", _ => Again(artist, album, "musicbrainz", "tags")));
        again.Children.Add(Chip(L("picker.method_sound"), method == "fingerprint", _ => Again(artist, album, "musicbrainz", "fingerprint")));
        foreach (string other in new[] { "vgmdb", "discogs" })
        {
            string o = other;
            again.Children.Add(Chip(L("review.source_" + o), method == "tags" && source == o, _ => Again(artist, album, o, "tags")));
        }
        again.Children.Add(Chip(L("tools.mb_search_other"), false, at =>
            DeskPrompt.Show(at, look, L("tools.mb_search_artist"), artist, newArtist =>
                DeskPrompt.Show(at, look, L("tools.mb_search_album"), album, newAlbum => Again(newArtist.Trim(), newAlbum.Trim(), source, "tags"), above: true), above: true)));
        again.Children.Add(Chip(L("review.source_link"), false, at =>
            DeskPrompt.Show(at, look, L("review.source_link").TrimEnd('…'), "", text => { if (text.Trim().Length > 0) Choose(text.Trim()); }, above: true, wide: true)));
        again.Children.Add(Chip(L("tools.mb_skip"), false, _ => Skip()));
        Grid.SetRow(again, 2);
        again.Margin = new Thickness(0, 12, 0, 0);
        layout.Children.Add(again);
        cardBody.Children.Add(layout);
    }

    private void Again(string artist, string album, string source, string method)
    {
        ReleasePickerActions? a = actions;
        if (a == null) return;
        // (this card says it is looking; the answer takes its place)
        OpenSearching(look, method == "fingerprint" ? L("tags.by_sound_listening") : L("review.mb_searching"), artist, album, source, method);
        actions = a;
        a.Search(artist, album, source, method);
    }

    private Border Chip(string text, bool on, Action<Border> run)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(13)), Padding = new Thickness(12, 4, 12, 5), Margin = new Thickness(0, 0, 8, 4), Cursor = Cursors.Hand,
            Background = on ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font, Foreground = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(b); };
        return b;
    }

    /// <summary>One release in the list: its title and artist, then what tells its editions apart.</summary>
    private Border Row(JsonElement c, string id)
    {
        string date = c.Str("date") ?? "";
        string year = date.Length >= 4 ? date[..4] : "";
        string details = string.Join(" · ", new[] { year, c.Str("type") ?? "", c.Str("format") ?? "", c.Str("country") ?? "",
            host.Loc.Format("tools.mb_tracks", (int)c.Num("tracks")), c.Str("label") ?? "" }.Where(s => s.Length > 0));
        StackPanel text = new();
        text.Children.Add(new TextBlock
        {
            Text = (c.Str("title") ?? "") + (c.Str("artist") is { Length: > 0 } who ? "  —  " + who : ""),
            FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock { Text = details, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
        Border row = new()
        {
            Child = text, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(DesktopLook.R(7)),
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        rows[id] = row;
        row.MouseEnter += (_, _) => Show(id);
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Choose(id); };
        return row;
    }

    private JsonElement? CandidateOf(string id) => data.Arr("candidates").Cast<JsonElement?>().FirstOrDefault(c => c?.Str("id") == id);

    /// <summary>The side shows this release: what the list knew at once, then its songs and cover once they arrive.</summary>
    private void Show(string id)
    {
        hovered = id;
        foreach ((string key, Border row) in rows) row.Background = key == id ? look.HoverBrush : Brushes.Transparent;
        side.Children.Clear();
        JsonElement? c = CandidateOf(id);
        if (c is not JsonElement basic) return;
        if (peeked.TryGetValue(id, out JsonElement full)) Fill(basic, full);
        else
        {
            Fill(basic, null);
            side.Children.Add(new TextBlock { Text = L("tags.loading"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 12, 0, 0) });
            host.Send(new { cmd = "mb_peek", release_id = id });
        }
    }

    /// <summary>The engine's answer for a release (its songs, label, genres, cover).</summary>
    public void OnPeek(JsonElement m)
    {
        string id = m.Str("release_id") ?? "";
        if (m.Bool("missing")) { if (id == hovered) { side.Children.Clear(); side.Children.Add(new TextBlock { Text = "✗  " + L("picker.no_details"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 12, 0, 0) }); } return; }
        peeked[id] = m.Clone();
        if (IsOpen && id == hovered) Show(id);
    }

    private TextBlock Line(string text, double size, Brush brush, double top = 0, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, FontFamily = look.Font, Foreground = brush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), FontWeight = weight ?? FontWeights.Normal,
    };

    private void Fill(JsonElement basic, JsonElement? full)
    {
        DockPanel top = new();
        Border cover = new() { Width = 130, Height = 130, CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = look.HoverBrush, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(cover, Dock.Left);
        if (full is JsonElement f && f.Str("cover") is { Length: > 10 } b64)
        {
            try { cover.Background = new ImageBrush(ImageTools.Decode(Convert.FromBase64String(b64), 260)) { Stretch = Stretch.UniformToFill }; }
            catch { /* unreadable: no picture */ }
        }
        top.Children.Add(cover);
        StackPanel names = new();
        names.Children.Add(Line(basic.Str("title") ?? "", 17, look.TextBrush, 0, FontWeights.SemiBold));
        names.Children.Add(Line(basic.Str("artist") ?? "", 13.5, look.SecondaryBrush, 3));
        string date = full?.Str("date") is { Length: > 0 } d ? d : basic.Str("date") ?? "";
        string original = full?.Str("original_date") ?? "";
        names.Children.Add(Line(string.Join("  ·  ", new[] { date, basic.Str("country") ?? "", basic.Str("type") ?? "", basic.Str("format") ?? "" }.Where(x => x.Length > 0)), 12.5, look.DimBrush, 6));
        if (original.Length > 0 && original != date) names.Children.Add(Line(L("picker.original") + " " + original, 12.5, look.DimBrush, 2));
        string label = full?.Str("label") is { Length: > 0 } l ? l : basic.Str("label") ?? "";
        if (label.Length > 0) names.Children.Add(Line(label, 12.5, look.DimBrush, 2));
        top.Children.Add(names);
        side.Children.Add(top);
        if (full is not JsonElement more) return;

        List<string> media = more.Arr("media").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        if (media.Count > 0) side.Children.Add(Line(string.Join("   ·   ", media), 12.5, look.SecondaryBrush, 10));
        string genres = string.Join(", ", more.Arr("genres").Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Take(6));
        if (genres.Length > 0) side.Children.Add(Line(genres, 12.5, look.AccentBrush, 4));
        side.Children.Add(Line(look.Tab(host.Loc.Format("tools.mb_tracks", more.Arr("tracks").Count())), 12.5, look.SecondaryBrush, 14, FontWeights.SemiBold));
        int disc = -1;
        bool manyDiscs = (int)more.Num("discs") > 1;
        foreach (JsonElement t in more.Arr("tracks"))
        {
            int d2 = (int)t.Num("disc");
            if (manyDiscs && d2 != disc)
            {
                disc = d2;
                side.Children.Add(Line(host.Loc.Format("library.disc_header", disc), 12, look.DimBrush, 8, FontWeights.SemiBold));
            }
            long secs = (long)t.Num("seconds");
            DockPanel row = new() { Margin = new Thickness(0, 2, 8, 0) };
            TextBlock time = new() { Text = secs > 0 ? $"{secs / 60}:{secs % 60:00}" : "", FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(10, 0, 0, 0) };
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            row.Children.Add(new TextBlock { Text = (t.Str("number") ?? "") + "  ", Width = 34, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush });
            row.Children.Add(new TextBlock { Text = t.Str("title") ?? "", FontSize = 12.5, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            side.Children.Add(row);
        }
    }
}
