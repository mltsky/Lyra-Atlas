using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer.Screens;

/// <summary>
/// The review of new music, full screen: the releases waiting on the left; on the right the chosen one with its covers
/// (now and new, side by side), what MusicBrainz matched, the actions, and every song's tags compared field by field
/// (what the file has now, what it will have). Its data come from the engine; its actions go through the host.
/// </summary>
public sealed class ReviewScreen : ScreenPage
{
    private enum Zone { List, Actions, Songs }

    private readonly Grid root = new();
    private readonly TextBlock title = new();
    private readonly TextBlock status = new();
    private readonly StackPanel listPanel = new();
    private readonly ScrollViewer listScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly StackPanel detail = new();
    private readonly ScrollViewer songsScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly StackPanel songsPanel = new();
    private readonly WrapPanel actionsPanel = new() { Orientation = Orientation.Horizontal };
    private readonly Image coverNow = new() { Stretch = Stretch.UniformToFill };
    private readonly Image coverNew = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock coverNowLabel = new(), coverNewLabel = new();
    private readonly TextBlock releaseTitle = new(), releaseMeta = new(), releaseMb = new();

    private List<JsonElement> releases = new();
    private JsonElement? release;
    private string? selectedId;
    private int listIndex, actionIndex, songIndex;
    private Zone zone = Zone.List;
    private bool showAll;
    private readonly List<Border> listCards = new();
    private readonly List<Border> actionButtons = new();
    private readonly List<(TextBlock Label, bool Main)> actionLooks = new();
    private Color releaseColor = LibraryScreen.CategoryColor("modern");
    private readonly List<(Border Row, string Path)> songRows = new();
    private List<(string Key, Action Run)> actions = new();

    public ReviewScreen(IScreenHost host) : base(host)
    {
        root.Margin = PageMargin;
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        StackPanel head = new() { Margin = new Thickness(0, 0, 0, 22) };
        head.Children.Add(title);
        head.Children.Add(status);
        Grid.SetColumnSpan(head, 2);
        root.Children.Add(head);

        listScroll.Content = listPanel;
        listScroll.Margin = new Thickness(0, 0, 28, 0);
        Grid.SetRow(listScroll, 1);
        root.Children.Add(listScroll);

        // the release: covers (now / new) beside its name, what MusicBrainz says, the actions; then the songs
        Grid top = new();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.Children.Add(CoverBox(coverNow, coverNowLabel, 0));
        top.Children.Add(CoverBox(coverNew, coverNewLabel, 1));
        StackPanel info = new() { Margin = new Thickness(26, 4, 0, 0) };
        info.Children.Add(releaseTitle);
        info.Children.Add(releaseMeta);
        info.Children.Add(releaseMb);
        Grid.SetColumn(info, 2);
        top.Children.Add(info);
        detail.Children.Add(top);
        actionsPanel.Margin = new Thickness(0, 18, 0, 14);
        detail.Children.Add(actionsPanel);

        Grid right = new();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.Children.Add(detail);
        songsScroll.Content = songsPanel;
        Grid.SetRow(songsScroll, 1);
        right.Children.Add(songsScroll);
        Grid.SetRow(right, 1);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        Children.Add(root);
        EdgeFade.Attach(songsScroll);
        EdgeFade.Attach(listScroll);
    }

    private static Border CoverBox(Image image, TextBlock label, int column)
    {
        StackPanel stack = new() { Margin = new Thickness(column == 0 ? 0 : 14, 0, 0, 0) };
        Border frame = new()
        {
            Width = 170,
            Height = 170,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255)),
            Child = image,
            ClipToBounds = true,
        };
        stack.Children.Add(frame);
        label.Margin = new Thickness(2, 8, 0, 0);
        label.FontSize = 14;
        stack.Children.Add(label);
        Border holder = new() { Child = stack };
        Grid.SetColumn(holder, column);
        return holder;
    }

    // ================================================================ data from the engine

    public void SetList(JsonElement m)
    {
        releases = m.Arr("releases").Select(r => r.Clone()).ToList();
        bool adding = m.Bool("applying");
        title.Text = L("review.screen_title");
        status.Text = adding ? L("review.title_adding") : Host.Loc.Format("review.title", releases.Count);
        if (selectedId != null) listIndex = Math.Max(0, releases.FindIndex(r => r.Str("id") == selectedId));
        listIndex = Math.Clamp(listIndex, 0, Math.Max(0, releases.Count - 1));
        BuildList();
        if (releases.Count == 0)
        {
            release = null;
            selectedId = null;
            ShowRelease();
            zone = Zone.List;
        }
        else if (release == null || releases.All(r => r.Str("id") != release?.Str("id"))) Select(listIndex);
        Refresh();
    }

    public void SetRelease(JsonElement m)
    {
        if (m.Str("id") != selectedId) return;
        bool sameCover = release?.Str("cover") == m.Str("cover") && release?.Str("mb_id") == m.Str("mb_id");
        release = m.Clone();
        ShowRelease();
        if (!sameCover) Host.Send(new { cmd = "review_previews", id = selectedId });
        // the list's line for it follows (its MusicBrainz state, its category)
        int at = releases.FindIndex(r => r.Str("id") == selectedId);
        if (at >= 0) Host.Send(new { cmd = "review_list" });
        Refresh();
    }

    public void SetPreviews(JsonElement m)
    {
        if (m.Str("id") != selectedId) return;
        coverNow.Source = Decode(m.Str("now"));
        coverNew.Source = Decode(m.Str("chosen"));
        coverNowLabel.Text = L(coverNow.Source == null ? "review.cover_none" : "review.cover_now") + (SizeText(m, "now", Host.Loc) is { Length: > 0 } nw ? "  ·  " + nw : "");
        coverNewLabel.Text = coverNew.Source != null ? L("review.cover_new") : release?.Str("cover") is string c && c.StartsWith("candidate:", StringComparison.Ordinal)
            ? L("review.cover_new") + " · " + (release?.Str("cover_label") ?? "") : L("review.cover_same");
        if (coverNew.Source != null && SizeText(m, "chosen", Host.Loc) is { Length: > 0 } cw) coverNewLabel.Text += "  ·  " + cw;
    }

    /// <summary>"1200 × 1200" for a cover's size in the review (the new one: "up to" when only its preview was measured).</summary>
    public static string SizeText(JsonElement m, string which, Localizer loc)
    {
        int w = (int)m.Num(which + "_w"), h = (int)m.Num(which + "_h");
        if (w <= 0 || h <= 0) return "";
        return which == "chosen" && !m.Bool("chosen_full") ? loc.Format("review.cover_size_preview", w, h) : $"{w} × {h}";
    }

    private static BitmapSource? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return ImageTools.Decode(Convert.FromBase64String(base64), 340); }
        catch { return null; }
    }

    // ================================================================ drawing

    private SolidColorBrush Fill(byte alpha) => new(Color.FromArgb(alpha, 255, 255, 255));

    private TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = Host.Style.Font,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private void BuildList()
    {
        listPanel.Children.Clear();
        listCards.Clear();
        ScreenTheme s = Host.Style;
        foreach (JsonElement r in releases)
        {
            string category = r.Str("category") ?? "modern";
            StackPanel inside = new();
            string year = r.Str("year") ?? "";
            inside.Children.Add(Text((r.Str("album") ?? "") + (year.Length > 0 ? "  (" + year + ")" : ""), 18, s.TextBrush, FontWeights.SemiBold));
            inside.Children.Add(Text(r.Str("artist") ?? "", 15, s.SecondaryBrush));
            string mb = (r.Str("mb") ?? "").Length > 0 ? L(r.Bool("mb_suggested") ? "review.mb_suggested_short" : "review.mb_chosen_short") : L("review.mb_none_short");
            StackPanel line = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            line.Children.Add(new Border
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(LibraryScreen.CategoryColor(category)),
            });
            line.Children.Add(Text(string.Join(" · ", Host.Loc.Format("review.songs", (int)r.Num("count")), mb, L("review.state_" + (r.Str("state") ?? "new"))), 13, s.DimBrush));
            inside.Children.Add(line);
            Border card = new()
            {
                Child = inside,
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 10),
                CornerRadius = new CornerRadius(14),
                Background = Fill(0x14),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            int index = listCards.Count;
            card.MouseLeftButtonUp += (_, _) => { zone = Zone.List; Select(index); Refresh(); };
            listCards.Add(card);
            listPanel.Children.Add(card);
        }
        if (releases.Count == 0)
            listPanel.Children.Add(Text(L("review.empty"), 18, s.SecondaryBrush));
    }

    private void Select(int index)
    {
        if (index < 0 || index >= releases.Count) return;
        listIndex = index;
        string? id = releases[index].Str("id");
        if (id == selectedId && release != null) return;
        selectedId = id;
        release = null;
        songIndex = 0;
        actionIndex = 0;
        coverNow.Source = coverNew.Source = null;
        ShowRelease();
        Host.Send(new { cmd = "review_get", id });
        Host.Send(new { cmd = "review_previews", id });
    }

    private void ShowRelease()
    {
        ScreenTheme s = Host.Style;
        actionsPanel.Children.Clear();
        actionButtons.Clear();
        actionLooks.Clear();
        songsPanel.Children.Clear();
        songRows.Clear();
        if (release is not JsonElement r)
        {
            releaseTitle.Text = releases.Count == 0 ? "" : L("tools.mb_loading");
            releaseMeta.Text = releaseMb.Text = "";
            detail.Visibility = releases.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        detail.Visibility = Visibility.Visible;
        string category = r.Str("category") ?? "modern";
        releaseColor = LibraryScreen.CategoryColor(category);
        releaseTitle.Text = r.Str("album") ?? "";
        releaseTitle.FontSize = Math.Max(26, s.Def.TitleSize * 0.85);
        releaseTitle.FontFamily = s.TitleFont;
        releaseTitle.FontWeight = FontWeights.SemiBold;
        releaseTitle.Foreground = s.TextBrush;
        releaseTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        string year = r.Str("year") ?? "";
        releaseMeta.Text = string.Join(" · ", new[] { r.Str("artist") ?? "", year, Host.Loc.Format("review.songs", (int)r.Num("count")), L("category." + category) }.Where(x => x.Length > 0));
        releaseMeta.FontSize = 18;
        releaseMeta.Foreground = s.SecondaryBrush;
        releaseMeta.Margin = new Thickness(0, 6, 0, 0);
        string mb = r.Str("mb") ?? "";
        releaseMb.Text = mb.Length == 0 ? L("review.mb_none") : (r.Str("mb_source") ?? "MusicBrainz") + ": " + mb + (r.Bool("mb_suggested") ? "  (" + L("review.mb_suggested") + ")" : "");
        releaseMb.FontSize = 15;
        releaseMb.Foreground = mb.Length == 0 ? s.DimBrush : new SolidColorBrush(LibraryScreen.CategoryColor(category));
        releaseMb.Margin = new Thickness(0, 10, 0, 0);
        releaseMb.TextWrapping = TextWrapping.Wrap;
        releaseMb.FontFamily = s.Font;
        releaseMeta.FontFamily = s.Font;
        coverNowLabel.Foreground = coverNewLabel.Foreground = s.DimBrush;

        // the actions, as buttons (A on one does it)
        string id = r.Str("id") ?? "";
        actions = new()
        {
            ("review.add_now", () => Host.ReviewAction("add", id)),
            ("review.mb", () => Host.ReviewAction("mb", id)),
            ("review.other_sources", () => Host.ReviewAction("sources", id)),
            ("review.cover", () => Host.ReviewAction("cover", id)),
            ("review.category", () => Host.ReviewAction("category", id)),
            ("review.album_details", () => Host.ReviewAction("album", id)),
            (r.Str("state") == "ready" ? "review.unmark_ready" : "review.mark_ready_short", () => Host.ReviewAction(r.Str("state") == "ready" ? "new" : "ready", id)),
            ("review.later", () => Host.ReviewAction("later", id)),
            ("review.refuse", () => Host.ReviewAction("refuse", id)),
        };
        if (mb.Length > 0) actions.Insert(2, ("review.mb_clear_short", () => Host.ReviewAction("clear_mb", id)));
        foreach ((string key, Action run) in actions)
        {
            TextBlock label = Text(L(key), 16, s.TextBrush, key == "review.add_now" ? FontWeights.SemiBold : FontWeights.Normal);
            Border button = new()
            {
                Child = label,
                Padding = new Thickness(18, 11, 18, 12),
                Margin = new Thickness(0, 0, 10, 10),
                CornerRadius = new CornerRadius(14),   // (rounded squares, not pills)
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            actionLooks.Add((label, key == "review.add_now"));
            Action go = run;
            int index = actionButtons.Count;
            button.MouseLeftButtonUp += (_, _) => { zone = Zone.Actions; actionIndex = index; Refresh(); go(); };
            actionButtons.Add(button);
            actionsPanel.Children.Add(button);
        }

        // the songs: each with the fields that change, now → new, side by side
        Grid heading = Row(L("review.col_field"), L("review.col_now"), L("review.col_new"), s.DimBrush, s.DimBrush, s.DimBrush, 13, FontWeights.SemiBold);
        heading.Margin = new Thickness(16, 0, 16, 6);
        songsPanel.Children.Add(heading);
        foreach (JsonElement t in r.Arr("tracks"))
        {
            string path = t.Str("path") ?? "";
            JsonElement tags = t.Obj("tags") ?? default;
            JsonElement old = t.Obj("old") ?? default;
            HashSet<string> changed = new(t.Arr("changed").Select(c => c.GetString() ?? ""));
            StackPanel block = new();
            string no = tags.Str("track_no") ?? "";
            string name = tags.Str("title") is { Length: > 0 } ti ? ti : t.Str("file") ?? "";
            block.Children.Add(Text((no.Length > 0 ? no.PadLeft(2, '0') + ".  " : "") + name + (changed.Count > 0 ? "" : "   ✓"), 17, s.TextBrush, FontWeights.SemiBold));
            block.Children.Add(Text(t.Str("file") ?? "", 12, s.DimBrush));
            string[] fields = { "title", "artist", "album", "album_artist", "year", "track_no", "disc_no", "genre", "label", "release_type", "composer", "work", "movement_name", "conductor", "franchise", "st_type", "st_title", "category" };
            foreach (string key in fields)
            {
                string now = old.ValueKind == JsonValueKind.Object ? old.Str(key) ?? "" : "";
                string next = tags.ValueKind == JsonValueKind.Object ? tags.Str(key) ?? "" : "";
                bool differs = changed.Contains(key);
                if (!differs && !(showAll && (now.Length > 0 || next.Length > 0))) continue;
                Grid line = Row(L("tags." + key), now.Length == 0 ? "—" : now, next.Length == 0 ? "—" : next,
                                s.SecondaryBrush, differs ? s.DimBrush : s.SecondaryBrush, differs ? new SolidColorBrush(LibraryScreen.CategoryColor(category)) : s.SecondaryBrush, 15,
                                differs ? FontWeights.SemiBold : FontWeights.Normal);
                line.Margin = new Thickness(0, 4, 0, 0);
                block.Children.Add(line);
            }
            Border row = new()
            {
                Child = block,
                Padding = new Thickness(16, 10, 16, 12),
                Margin = new Thickness(0, 0, 0, 8),
                CornerRadius = new CornerRadius(12),
                Background = Fill(0x10),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            int index = songRows.Count;
            row.MouseLeftButtonUp += (_, _) => { zone = Zone.Songs; songIndex = index; Refresh(); Host.ReviewAction("track", id, path); };
            songRows.Add((row, path));
            songsPanel.Children.Add(row);
        }
        songIndex = Math.Clamp(songIndex, 0, Math.Max(0, songRows.Count - 1));
        actionIndex = Math.Clamp(actionIndex, 0, Math.Max(0, actionButtons.Count - 1));
        Refresh();
    }

    private Grid Row(string field, string now, string next, Brush fieldBrush, Brush nowBrush, Brush nextBrush, double size, FontWeight weight)
    {
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock a = Text(field, size * 0.9, fieldBrush), b = Text(now, size, nowBrush), arrow = Text("→", size, Host.Style.DimBrush), c = Text(next, size, nextBrush, weight);
        Grid.SetColumn(b, 1);
        Grid.SetColumn(arrow, 2);
        Grid.SetColumn(c, 3);
        arrow.HorizontalAlignment = HorizontalAlignment.Center;
        g.Children.Add(a);
        g.Children.Add(b);
        g.Children.Add(arrow);
        g.Children.Add(c);
        return g;
    }

    /// <summary>The selection marks (the zone with the cursor gets the accent border) and the titles' look.</summary>
    private void Refresh()
    {
        ScreenTheme s = Host.Style;
        title.FontSize = s.Def.TitleSize;
        title.FontFamily = s.TitleFont;
        title.Foreground = s.TextBrush;
        status.FontSize = 16;
        status.Foreground = s.SecondaryBrush;
        status.FontFamily = s.Font;
        for (int i = 0; i < listCards.Count; i++)
        {
            bool on = i == listIndex;
            listCards[i].BorderBrush = on && zone == Zone.List ? s.FrameBrush : Brushes.Transparent;
            listCards[i].Background = Fill(on ? (byte)0x2A : (byte)0x14);
        }
        // the buttons in the look chosen in the settings (the main one, "Add now", in it; the others quiet)
        Color color = PillLook.ColorOf(Host.Config.ReviewButtonColor, releaseColor, s);
        for (int i = 0; i < actionButtons.Count && i < actionLooks.Count; i++)
            PillLook.Apply(actionButtons[i], actionLooks[i].Label, actionLooks[i].Main, zone == Zone.Actions && i == actionIndex, color, Host.Config.ReviewButtonStyle, s,
                restFill: Color.FromArgb(0x18, 255, 255, 255));
        for (int i = 0; i < songRows.Count; i++)
            songRows[i].Row.BorderBrush = zone == Zone.Songs && i == songIndex ? s.FrameBrush : Brushes.Transparent;
        if (zone == Zone.List && listIndex < listCards.Count) listCards[listIndex].BringIntoView();
        if (zone == Zone.Songs && songIndex < songRows.Count) songRows[songIndex].Row.BringIntoView();
        Host.RefreshHints();
    }

    // ================================================================ the screen's life and the controller

    public override void OnShow()
    {
        zone = Zone.List;
        Refresh();
        Host.Send(new { cmd = "review_list" });
    }

    public override void Restyle()
    {
        BuildList();
        ShowRelease();
        Refresh();
    }

    public override bool HandleAction(InputAction action)
    {
        switch (action)
        {
            case InputAction.Up: Move(-1); return true;
            case InputAction.Down: Move(1); return true;
            case InputAction.Left:
                if (zone == Zone.Actions && actionIndex > 0) { actionIndex--; Refresh(); }
                else if (zone != Zone.List) { zone = Zone.List; Refresh(); }
                return true;
            case InputAction.Right:
                if (zone == Zone.List && release != null) zone = Zone.Actions;
                else if (zone == Zone.Actions && actionIndex < actionButtons.Count - 1) actionIndex++;
                Refresh();
                return true;
            case InputAction.PrevTrack: zone = Zone.List; Select(listIndex - 1); Refresh(); return true;
            case InputAction.NextTrack: zone = Zone.List; Select(listIndex + 1); Refresh(); return true;
            case InputAction.Accept:
                if (zone == Zone.List) { if (release != null) { zone = Zone.Actions; Refresh(); } }
                else if (zone == Zone.Actions && actionIndex < actions.Count) actions[actionIndex].Run();
                else if (zone == Zone.Songs && songIndex < songRows.Count) Host.ReviewAction("track", selectedId ?? "", songRows[songIndex].Path);
                return true;
            case InputAction.Options:
            case InputAction.TrackOptions:
                if (selectedId != null) Host.ReviewAction("menu", selectedId);
                return true;
            case InputAction.Search:
                showAll = !showAll;
                ShowRelease();
                Refresh();
                return true;
            case InputAction.QueueAdd:
                Host.ReviewAction("add_ready", "");
                return true;
            case InputAction.Back:
                if (zone != Zone.List) { zone = Zone.List; Refresh(); return true; }
                return false;   // the host goes back
        }
        return false;
    }

    /// <summary>The button's line top (the buttons wrap).</summary>
    private double LineOf(int i)
    {
        try { return Math.Round(actionButtons[i].TranslatePoint(new Point(0, 0), actionsPanel).Y); }
        catch { return 0; }
    }

    /// <summary>The button on the line above (d &lt; 0) or below, nearest across to the chosen one; null: no such line.</summary>
    private int? ActionOnOtherLine(int d)
    {
        if (actionIndex < 0 || actionIndex >= actionButtons.Count) return null;
        double y = LineOf(actionIndex);
        double x;
        try { x = actionButtons[actionIndex].TranslatePoint(new Point(actionButtons[actionIndex].ActualWidth / 2, 0), actionsPanel).X; }
        catch { return null; }
        List<int> others = Enumerable.Range(0, actionButtons.Count).Where(i => d > 0 ? LineOf(i) > y + 1 : LineOf(i) < y - 1).ToList();
        if (others.Count == 0) return null;
        double line = d > 0 ? others.Min(LineOf) : others.Max(LineOf);
        return others.Where(i => Math.Abs(LineOf(i) - line) < 1)
            .OrderBy(i =>
            {
                try { return Math.Abs(actionButtons[i].TranslatePoint(new Point(actionButtons[i].ActualWidth / 2, 0), actionsPanel).X - x); }
                catch { return double.MaxValue; }
            }).First();
    }

    private void Move(int d)
    {
        switch (zone)
        {
            case Zone.List:
                Select(Math.Clamp(listIndex + d, 0, Math.Max(0, releases.Count - 1)));
                break;
            case Zone.Actions:
                // the buttons wrap onto lines: ↑ ↓ go to the line above / below (the button nearest across), then to the songs
                if (ActionOnOtherLine(d) is int other) actionIndex = other;
                else if (d > 0 && songRows.Count > 0) { zone = Zone.Songs; songIndex = 0; }
                break;
            case Zone.Songs:
                if (d < 0 && songIndex == 0)
                {
                    zone = Zone.Actions;
                    // (back up to the buttons' last line)
                    if (actionButtons.Count > 0 && LineOf(actionIndex) < LineOf(actionButtons.Count - 1))
                        actionIndex = actionButtons.Count - 1;
                }
                else songIndex = Math.Clamp(songIndex + d, 0, songRows.Count - 1);
                break;
        }
        Refresh();
    }

    public override IReadOnlyList<(InputAction Action, string LabelKey)> Hints
    {
        get
        {
            List<(InputAction, string)> hints = new() { (InputAction.Accept, zone == Zone.Songs ? "hint.edit" : "hint.select") };
            hints.Add((InputAction.PrevTrack, "hint.review_prev"));
            hints.Add((InputAction.NextTrack, "hint.review_next"));
            hints.Add((InputAction.Search, showAll ? "hint.review_changes" : "hint.review_all_fields"));
            hints.Add((InputAction.QueueAdd, "hint.review_add_ready"));
            hints.Add((InputAction.Back, "hint.back"));
            return hints;
        }
    }
}
