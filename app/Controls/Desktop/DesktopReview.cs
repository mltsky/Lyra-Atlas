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

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// The review of new music, for the mouse: a large frosted card. At the left, the releases the new-music folder found
/// (each with its songs' count, its match and its state), *Add the ready ones* and *Check the folder*. At the right, the
/// release chosen: its cover now and the new one, its match (MusicBrainz, VGMdb, Discogs), the actions, its album details
/// and its songs as text boxes (a change is sent when the box is left, or with Enter). A search shows its matches in
/// place of the songs; a cover search shows the covers found. The engine keeps the list (LocalBridge.Review.cs): the same
/// work as the TV mode's review, with the same commands.
/// </summary>
public sealed class DesktopReview : Grid
{
    private static readonly string[] AlbumFields = { "album", "album_artist", "year", "genre", "release_type", "label" };
    private static readonly string[] TrackFields = { "track_no", "title", "artist", "disc_no" };

    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1) };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly StackPanel list = new() { Margin = new Thickness(14, 0, 10, 16) };
    private readonly DeskScrollViewer listScroll = new();
    private readonly StackPanel detail = new() { Margin = new Thickness(26, 0, 26, 24) };
    private readonly DeskScrollViewer detailScroll = new();
    private readonly TextBlock heading = new() { FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(22, 20, 12, 10) };
    private readonly StackPanel listButtons = new() { Margin = new Thickness(18, 0, 14, 10) };
    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly DeskButton close;
    private readonly Border divider = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 16) };

    private List<JsonElement> releases = new();
    private JsonElement? release;
    private string? selectedId;
    private BitmapSource? coverNow, coverNew;
    private string sizeNow = "", sizeNew = "";
    private bool libraryPage;   // the "Tag lookups" page: the albums already in the library whose tags were searched (New music: the rest)
    private JsonElement? candidates;   // a search's matches, shown in place of the songs
    private readonly List<(string Choice, string Label, BitmapSource Image)> covers = new();
    private bool coversShown;
    private bool applying;

    public DesktopReview(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent;
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == this) Close();
        };
        close = new DeskButton("close", 15, look.SecondaryBrush, tooltip: host.Loc["desktop.close"]);
        close.Click += Close;

        Grid layout = new();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(host.Config.ReviewListWidth, 260, 760)), MinWidth = 240, MaxWidth = 800 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        DockPanel left = new();
        DockPanel.SetDock(heading, Dock.Top);
        left.Children.Add(heading);
        DockPanel.SetDock(listButtons, Dock.Top);
        left.Children.Add(listButtons);
        listScroll.Content = list;
        left.Children.Add(listScroll);
        floating = DeskFloat.Make(this, card, host.Config, "review");
        floating.FitInside = true;
        floating.DragBy(heading);
        layout.Children.Add(left);
        layout.Children.Add(divider);
        // the list's width follows the mouse on this strip (kept for next time)
        GridSplitter splitter = new()
        {
            Width = 8, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent, ResizeDirection = GridResizeDirection.Columns,
            Margin = new Thickness(-4, 16, 0, 16), ToolTip = L("review.resize"),
        };
        Grid.SetColumn(splitter, 1);
        Panel.SetZIndex(splitter, 5);
        splitter.DragCompleted += (_, _) =>
        {
            host.Config.ReviewListWidth = layout.ColumnDefinitions[0].ActualWidth;
            host.SaveConfig();
        };
        layout.Children.Add(splitter);

        DockPanel right = new() { Margin = new Thickness(0, 18, 0, 0) };
        detailScroll.Content = detail;
        right.Children.Add(detailScroll);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);

        cardBody.Children.Add(layout);
        // the close button: a small square in the card's top right corner (it filled the whole width of a row before)
        close.Width = close.Height = 32;
        close.Padding = new Thickness(8);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, 10, 10, 0);
        Panel.SetZIndex(close, 10);
        cardBody.Children.Add(close);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        SizeChanged += (_, _) => SizeCard();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox) { Close(); e.Handled = true; }
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    private string L(string key) => host.Loc[key];

    private void SizeCard()
    {
        card.Width = Math.Max(760, Math.Min(1900, ActualWidth - 30));
        card.Height = Math.Max(420, Math.Min(1300, ActualHeight - 24));
    }

    public void Open(DesktopLook current, bool library = false)
    {
        look = current;
        libraryPage = library;
        release = null;
        selectedId = null;
        candidates = null;
        coversShown = false;
        Restyle();
        list.Children.Clear();
        detail.Children.Clear();
        detail.Children.Add(Note(L("tags.loading")));
        Visibility = Visibility.Visible;
        SizeCard();
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(180)));
        host.Send(new { cmd = "review_list" });
    }

    public void Close()
    {
        if (!IsOpen) return;
        DoubleAnimation away = new(0, TimeSpan.FromMilliseconds(140));
        away.Completed += (_, _) =>
        {
            if (card.Opacity >= 0.05) return;
            Visibility = Visibility.Collapsed;
            // (what it held goes with it: the covers found, the release and the search's matches)
            covers.Clear();
            candidates = null;
            release = null;
            detail.Children.Clear();
        };
        card.BeginAnimation(OpacityProperty, away);
        Keyboard.ClearFocus();
        Window.GetWindow(this)?.Focus();   // (the window keeps the keyboard: letters typed jump to an artist again)
    }

    private void Restyle()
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
        heading.Foreground = look.TextBrush;
        heading.FontFamily = look.TitleFont;
        close.SetLook(look.SecondaryBrush, look.HoverBrush);
        listScroll.BarBrush = detailScroll.BarBrush = look.SecondaryBrush;
        divider.Background = look.DividerBrush;
    }

    // ================================================================ the engine's messages

    /// <summary>A review message while open: true when it was one.</summary>
    public bool OnMessage(string type, JsonElement m)
    {
        if (!IsOpen) return false;
        switch (type)
        {
            case "review_list":
                releases = m.Arr("releases").Where(r => r.Bool("from_library") == libraryPage).Select(r => r.Clone()).ToList();
                applying = m.Bool("applying");
                BuildList();
                if (selectedId == null || releases.All(r => r.Str("id") != selectedId))
                {
                    if (releases.Count > 0) Select(releases[0].Str("id") ?? "");
                    else
                    {
                        release = null;
                        BuildDetail();
                    }
                }
                return true;
            case "review_release":
                if (m.Str("id") != selectedId) return true;
                release = m.Clone();
                candidates = null;
                int at = releases.FindIndex(r => r.Str("id") == selectedId);
                if (at >= 0) host.Send(new { cmd = "review_list" });   // (its line in the list follows)
                BuildDetail();
                return true;
            case "review_previews":
                if (m.Str("id") != selectedId) return true;
                coverNow = Decode(m.Str("now"));
                coverNew = Decode(m.Str("chosen"));
                sizeNow = HtpcPlayer.Screens.ReviewScreen.SizeText(m, "now", host.Loc);
                sizeNew = HtpcPlayer.Screens.ReviewScreen.SizeText(m, "chosen", host.Loc);
                BuildDetail();
                return true;
            case "review_candidates":
                candidates = null;
                host.ShowReleasePicker(m, true, m.Str("id") ?? selectedId ?? "");
                return true;
            case "review_cover_search_started":
                covers.RemoveAll(c => c.Choice.StartsWith("candidate:", StringComparison.Ordinal));
                host.ShowToast(L("review.cover_searching"));
                return true;
            case "review_cover_candidates":
                foreach (JsonElement c in m.Arr("candidates"))
                {
                    try
                    {
                        BitmapSource image = ImageTools.Decode(Convert.FromBase64String(c.Str("preview") ?? ""), 300);
                        string label = string.Join(" · ", new[] { c.Str("source") ?? "", c.Str("size_hint") ?? "" }.Where(s => s.Length > 0));
                        covers.Add(("candidate:" + (c.Str("id") ?? ""), label, image));
                    }
                    catch { /* an unreadable preview */ }
                }
                return true;
            case "review_cover_extra":
                try
                {
                    BitmapSource image = ImageTools.Decode(Convert.FromBase64String(m.Str("preview") ?? ""), 300);
                    string choice = m.Str("choice") ?? "keep";
                    covers.RemoveAll(c => c.Choice == choice);
                    covers.Insert(0, (choice, L(choice == "mb" ? "review.cover_mb" : "review.cover_now"), image));
                }
                catch { /* an unreadable preview */ }
                return true;
            case "review_cover_search_done":
                coversShown = true;
                if (covers.Count == 0) host.ShowToast(L("review.cover_nothing"));
                BuildDetail();
                return true;
            case "review_count" or "review_cover_downloaded":
                return true;
        }
        return false;
    }

    private static BitmapSource? Decode(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try { return ImageTools.Decode(Convert.FromBase64String(base64), 400); }
        catch { return null; }
    }

    private void Select(string id)
    {
        selectedId = id;
        release = null;
        candidates = null;
        coversShown = false;
        covers.Clear();
        coverNow = coverNew = null;
        sizeNow = sizeNew = "";
        BuildList();
        detail.Children.Clear();
        detail.Children.Add(Note(L("tags.loading")));
        host.Send(new { cmd = "review_get", id });
        host.Send(new { cmd = "review_previews", id });
    }

    // ================================================================ the list

    private void BuildList()
    {
        heading.Text = applying ? L("review.title_adding") : host.Loc.Format(libraryPage ? "review.title_library" : "review.title", releases.Count);
        listButtons.Children.Clear();
        int ready = releases.Count(r => r.Str("state") == "ready");
        WrapPanel buttons = new();
        if (ready > 0) buttons.Children.Add(Button(host.Loc.Format("review.add_ready", ready), () => host.Send(new { cmd = "review_apply", organize = host.Config.ReviewOrganize }), main: true));
        // the tick: the songs added are moved into place by the folder patterns too
        buttons.Children.Add(Button((host.Config.ReviewOrganize ? "☑  " : "☐  ") + L("review.add_organize"), () =>
        {
            host.Config.ReviewOrganize = !host.Config.ReviewOrganize;
            host.SaveConfig();
            BuildList();
        }));
        buttons.Children.Add(Button(L("tools.inbox_check"), () =>
        {
            host.Send(new { cmd = "inbox_check" });
            host.ShowToast(L("tools.inbox_looking"));
        }));
        // every row folded to its title, or all open again
        if (releases.Count > 1)
        {
            bool allFolded = releases.All(r => folded.Contains(r.Str("id") ?? ""));
            buttons.Children.Add(Button(L(allFolded ? "review.expand_all" : "review.collapse_all"), () =>
            {
                if (allFolded) folded.Clear();
                else foreach (JsonElement r in releases) folded.Add(r.Str("id") ?? "");
                BuildList();
            }));
        }
        // the whole list cleared at once: nothing is refused (the files stay, and the next look finds them again)
        if (releases.Count > 0)
        {
            Border clearAll = Button(L("review.clear_all"), null);
            clearAll.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                DeskMenu.Show(clearAll, look, new List<DeskMenu.Item>
                {
                    new(host.Loc.Format("review.clear_all_ask", releases.Count), null),
                    DeskMenu.Item.Line,
                    new(L("review.clear_all_go"), () =>
                    {
                        host.Send(new { cmd = "review_clear_all" });
                        selectedId = null;
                    }, "clear"),
                    new(L("review.refuse_all_go"), () =>
                    {
                        host.Send(new { cmd = "review_refuse_all" });
                        selectedId = null;
                    }, "ban"),
                    new(L("tags.cancel"), () => { }, "close"),
                });
            };
            buttons.Children.Add(clearAll);
        }
        // the albums refused before ("_Refused" in the new-music folder) come back to be looked at again
        buttons.Children.Add(Button(L("review.unrefuse"), () =>
        {
            host.Send(new { cmd = "review_unrefuse" });
            host.ShowToast(L("tools.inbox_looking"));
        }));
        // where the new music comes from and where it goes (and what happens to the files it leaves behind)
        string inbox = host.Config.InboxFolder;
        string[] destinations = releases.Select(r => r.Str("dest") ?? "").Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (inbox.Length > 0) listButtons.Children.Add(PathLine(L("review.from_folder"), inbox));
        listButtons.Children.Add(PathLine(L("review.to_folder"), !host.Config.ReviewOrganize ? L("review.dest_stay")
            : destinations.Length == 0 ? "—" : string.Join("   ·   ", destinations)));
        WrapPanel deleting = new() { Margin = new Thickness(0, 6, 0, 0) };
        deleting.Children.Add(Button((host.Config.OrganizeMove ? "☑  " : "☐  ") + L("review.delete_originals"), () =>
        {
            host.Config.OrganizeMove = !host.Config.OrganizeMove;
            host.SaveConfig();
            BuildList();
        }));
        deleting.Children.Add(Button((host.Config.InboxRefused == "recycle" ? "☑  " : "☐  ") + L("review.delete_refused"), () =>
        {
            host.Config.InboxRefused = host.Config.InboxRefused == "recycle" ? "move" : "recycle";
            host.SaveConfig();
            BuildList();
        }));
        listButtons.Children.Add(deleting);
        listButtons.Children.Add(buttons);
        // the filter: the albums of the queue narrowed by what is typed (kept as it is while the list is rebuilt)
        if (filterBox == null)
        {
            filterBox = new TextBox
            {
                FontSize = 13, FontFamily = look.Font, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 8, 0, 0),
                BorderThickness = new Thickness(1), ToolTip = L("review.filter"),
            };
            filterBox.TextChanged += (_, _) => BuildRows();
        }
        filterBox.Foreground = look.TextBrush;
        filterBox.CaretBrush = look.TextBrush;
        filterBox.Background = look.HoverBrush;
        filterBox.BorderBrush = look.DividerBrush;
        if (releases.Count > 3 || filterBox.Text.Length > 0) listButtons.Children.Add(filterBox);
        BuildRows();
    }

    private TextBox? filterBox;

    /// <summary>A line naming a folder ("From: …"), the folder itself shown in full under a click-to-copy tooltip.</summary>
    private TextBlock PathLine(string name, string path) => new()
    {
        Text = name + ":  " + path, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis,
        ToolTip = path, Margin = new Thickness(0, 0, 0, 3),
    };
    private readonly HashSet<string> folded = new();

    private void BuildRows()
    {
        list.Children.Clear();
        string[] words = SearchText.Normalize(filterBox?.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        List<JsonElement> shown = words.Length == 0 ? releases
            : releases.Where(r => { string hay = SearchText.Normalize((r.Str("album") ?? "") + " " + (r.Str("artist") ?? "")); return words.All(hay.Contains); }).ToList();
        if (releases.Count == 0) list.Children.Add(Note(L("review.empty")));
        else if (shown.Count == 0) list.Children.Add(Note(L("review.filter_none")));
        foreach (JsonElement r in shown)
        {
            string id = r.Str("id") ?? "";
            bool on = id == selectedId;
            StackPanel inside = new();
            string year = r.Str("year") ?? "";
            bool isFolded = folded.Contains(id);
            // the title line, with the fold arrow at its end
            DockPanel titleLine = new() { LastChildFill = true };
            TextBlock arrow = new()
            {
                Text = isFolded ? "▸" : "▾", FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, Cursor = Cursors.Hand,
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = L(isFolded ? "review.expand" : "review.collapse"),
            };
            arrow.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!folded.Remove(id)) folded.Add(id);
                BuildList();
            };
            DockPanel.SetDock(arrow, Dock.Right);
            titleLine.Children.Add(arrow);
            titleLine.Children.Add(new TextBlock
            {
                Text = (r.Str("album") ?? "") + (year.Length > 0 ? "  (" + year + ")" : ""), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
                FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            inside.Children.Add(titleLine);
            if (!isFolded)
            {
                inside.Children.Add(new TextBlock { Text = r.Str("artist") ?? "", FontSize = 12.5, FontFamily = look.Font, Foreground = look.SecondaryBrush, TextTrimming = TextTrimming.CharacterEllipsis });
                string mb = (r.Str("mb") ?? "").Length > 0 ? L(r.Bool("mb_suggested") ? "review.mb_suggested_short" : "review.mb_chosen_short") : L("review.mb_none_short");
                string state = r.Str("state") ?? "new";
                inside.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", host.Loc.Format("review.songs", (int)r.Num("count")), mb, L("review.state_" + state)), FontSize = 11.5,
                    FontFamily = look.Font, Foreground = state == "ready" ? look.AccentBrush : look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis,
                });
                // where the songs came from (the new-music folder it was found in)
                string folder = r.Str("folder") ?? "";
                if (folder.Length > 0)
                    inside.Children.Add(new TextBlock
                    {
                        Text = "📁 " + ShortFolder(folder), FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, ToolTip = folder,
                        TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0),
                    });
            }
            Border row = new()
            {
                Child = inside, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(DesktopLook.R(7)),
                Background = on ? look.HoverBrush : Brushes.Transparent, Cursor = Cursors.Hand,
                BorderThickness = new Thickness(on ? 2 : 0, 0, 0, 0), BorderBrush = look.AccentBrush,
            };
            if (!on)
            {
                row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
                row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            }
            row.MouseLeftButtonUp += (_, _) => { if (id != selectedId) Select(id); };
            // drag one release onto another: its songs join it (the two were one album the tagger split)
            Point? pressedAt = null;
            row.PreviewMouseLeftButtonDown += (_, e) => pressedAt = e.GetPosition(row);
            row.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || pressedAt is not Point p0) return;
                Point now = e.GetPosition(row);
                if (Math.Abs(now.X - p0.X) < 6 && Math.Abs(now.Y - p0.Y) < 6) return;
                pressedAt = null;
                DragDrop.DoDragDrop(row, new DataObject("lyra-release", id), DragDropEffects.Move);
            };
            row.AllowDrop = true;
            row.DragEnter += (_, e) => { if (e.Data.GetDataPresent("lyra-release")) row.Background = look.HoverBrush; };
            row.DragLeave += (_, _) => row.Background = on ? look.HoverBrush : Brushes.Transparent;
            row.DragOver += (_, e) =>
            {
                e.Effects = e.Data.GetDataPresent("lyra-release") && (string)e.Data.GetData("lyra-release")! != id ? DragDropEffects.Move : DragDropEffects.None;
                e.Handled = true;
            };
            row.Drop += (_, e) =>
            {
                e.Handled = true;
                if (!e.Data.GetDataPresent("lyra-release")) return;
                string from = (string)e.Data.GetData("lyra-release")!;
                if (from == id) return;
                string? mbId = r.Str("mb");
                host.Send(new { cmd = "review_join", from, into = id });
                selectedId = id;
                host.Send(new { cmd = "review_get", id });
                if (!string.IsNullOrEmpty(mbId)) host.Send(new { cmd = "review_choose", id, mbid = mbId });
                host.ShowToast(L("review.joined"));
            };
            list.Children.Add(row);
        }
    }

    // ================================================================ the release

    private void BuildDetail()
    {
        detail.Children.Clear();
        if (release is not JsonElement r)
        {
            if (releases.Count == 0) detail.Children.Add(Note(L("review.empty")));
            return;
        }
        string id = r.Str("id") ?? "";
        string category = r.Str("category") ?? "modern";

        // the covers (now and new) beside the title, the details and the match
        DockPanel top = new();
        StackPanel pics = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 0) };
        // each with its size in pixels (the original's and the new one's)
        pics.Children.Add(CoverBox(coverNow, L("review.cover_now") + (sizeNow.Length > 0 ? "\n" + sizeNow : "")));
        pics.Children.Add(CoverBox(coverNew, coverNew != null ? L("review.cover_new") + (sizeNew.Length > 0 ? "\n" + sizeNew : "") : L("review.cover_same")));
        DockPanel.SetDock(pics, Dock.Left);
        top.Children.Add(pics);
        StackPanel names = new() { VerticalAlignment = VerticalAlignment.Top };
        names.Children.Add(new TextBlock { Text = r.Str("album") ?? "", FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush, TextWrapping = TextWrapping.Wrap });
        string year = r.Str("year") ?? "";
        names.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", new[] { r.Str("artist") ?? "", year, host.Loc.Format("review.songs", (int)r.Num("count")), L("category." + category) }.Where(x => x.Length > 0)),
            FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        if ((r.Str("folder") ?? "") is { Length: > 0 } source)
            names.Children.Add(new TextBlock
            {
                Text = "📁 " + L("review.source") + ": " + source, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush,
                Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
        if ((r.Str("dest") ?? "") is { Length: > 0 } dest && host.Config.ReviewOrganize)
            names.Children.Add(new TextBlock
            {
                Text = "➜ " + L("review.to_folder") + ": " + dest, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush,
                Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
        string mb = r.Str("mb") ?? "";
        names.Children.Add(new TextBlock
        {
            Text = mb.Length == 0 ? L("review.mb_none") : (r.Str("mb_source") ?? "MusicBrainz") + ": " + mb + (r.Bool("mb_suggested") ? "  (" + L("review.mb_suggested") + ")" : ""),
            FontSize = 12.5, FontFamily = look.Font, Foreground = mb.Length > 0 ? look.AccentBrush : look.DimBrush, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
        });
        top.Children.Add(names);
        detail.Children.Add(top);

        // the actions
        WrapPanel actions = new() { Margin = new Thickness(0, 16, 0, 0) };
        string state = r.Str("state") ?? "new";
        actions.Children.Add(Button(L("review.add_now"), () => host.Send(new { cmd = "review_apply", ids = new[] { id }, organize = host.Config.ReviewOrganize }), main: true));
        actions.Children.Add(Button(L(state == "ready" ? "review.unmark_ready" : "review.mark_ready_short"), () => host.Send(new { cmd = "review_state", id, state = state == "ready" ? "new" : "ready" })));
        actions.Children.Add(Button(L("review.later"), () => host.Send(new { cmd = "review_state", id, state = "later" })));
        Border search = Button(L("review.mb") + "  ▾", null);
        search.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            List<DeskMenu.Item> items = new[] { "musicbrainz", "vgmdb", "discogs" }.Select(s => new DeskMenu.Item(L("review.search_" + s), () =>
            {
                host.ShowReleaseSearching(L("review.mb_searching"));
                host.Send(new { cmd = "review_search", id, source = s });
            }, "search")).ToList();
            // by what the first song sounds like (AcoustID), then the releases it is on
            items.Insert(1, new DeskMenu.Item(L("review.search_fingerprint"), () =>
            {
                host.ShowReleaseSearching(L("tags.by_sound_listening"));
                host.Send(new { cmd = "review_search", id, source = "musicbrainz", method = "fingerprint" });
            }, "search"));
            if (mb.Length > 0) items.Add(new DeskMenu.Item(L("review.mb_clear"), () => host.Send(new { cmd = "review_clear_mb", id }), "clear"));
            DeskMenu.Show(search, look, items);
        };
        actions.Children.Add(search);
        Border cover = Button(L("review.cover") + "  ▾", null);
        cover.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            List<DeskMenu.Item> items = new()
            {
                new(L(r.Bool("has_cover") ? "review.cover_keep" : "review.cover_none"), () => host.Send(new { cmd = "review_cover", id, choice = "keep", label = "" })),
            };
            if (r.Bool("mb_has_front")) items.Add(new(L("review.cover_mb"), () => host.Send(new { cmd = "review_cover", id, choice = "mb", label = "MusicBrainz" })));
            items.Add(new(L("review.cover_search"), () =>
            {
                covers.Clear();
                coversShown = false;
                host.Send(new { cmd = "review_cover_search", id });
            }, "search"));
            DeskMenu.Show(cover, look, items);
        };
        actions.Children.Add(cover);
        Border cat = Button(L("review.category") + ": " + L("category." + category) + "  ▾", null);
        cat.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            DeskMenu.Show(cat, look, new[] { "modern", "classical", "soundtracks" }.Select(c => new DeskMenu.Item(L("category." + c) + (c == category ? "  ✓" : ""),
                () => host.Send(new { cmd = "review_category", id, category = c }))).ToList());
        };
        actions.Children.Add(cat);
        bool fromLibrary = r.Bool("from_library");   // (an album of the library, its tags looked up again: "refuse" leaves it as it is)
        Border refuse = Button(L(fromLibrary ? "review.retag_skip" : "review.refuse"), null);
        refuse.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (fromLibrary)
            {
                host.Send(new { cmd = "review_refuse", id });
                selectedId = null;
                return;
            }
            DeskMenu.Show(refuse, look, new List<DeskMenu.Item>
            {
                new(host.Loc.Format("review.refuse_ask", r.Str("album") ?? ""), null),
                DeskMenu.Item.Line,
                new(L("review.refuse_go"), () => { host.Send(new { cmd = "review_refuse", id }); selectedId = null; }, "clear"),
                new(L("review.dismiss"), () => { host.Send(new { cmd = "review_dismiss", id }); selectedId = null; }, "ban"),
                new(L("tags.cancel"), null, "back"),
            });
        };
        actions.Children.Add(refuse);
        detail.Children.Add(actions);

        // the covers found (a click chooses one)
        if (coversShown && covers.Count > 0)
        {
            detail.Children.Add(Group(L("review.cover_pick")));
            WrapPanel tiles = new();
            foreach ((string choice, string label, BitmapSource image) in covers)
            {
                string c = choice, l = label;
                Border tile = new()
                {
                    Width = 110, Height = 110, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(DesktopLook.R(6)),
                    Background = new ImageBrush(image) { Stretch = Stretch.Uniform }, Cursor = Cursors.Hand, ToolTip = label,
                    BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                };
                tile.MouseEnter += (_, _) => tile.BorderBrush = look.AccentBrush;
                tile.MouseLeave += (_, _) => tile.BorderBrush = Brushes.Transparent;
                tile.MouseLeftButtonUp += (_, _) =>
                {
                    coversShown = false;
                    host.Send(new { cmd = "review_cover", id, choice = c, label = c == "keep" ? "" : c == "mb" ? "MusicBrainz" : l });
                };
                tiles.Children.Add(tile);
            }
            detail.Children.Add(tiles);
        }

        // a search's matches, in place of the details and songs
        if (candidates is JsonElement found)
        {
            detail.Children.Add(Group(L("review.source_" + (found.Str("source") ?? "musicbrainz"))));
            foreach (JsonElement c in found.Arr("candidates"))
            {
                string mbid = c.Str("id") ?? "";
                string y = (c.Str("date") ?? "").Length >= 4 ? c.Str("date")![..4] : "";
                string details = string.Join(" · ", new[] { y, c.Str("type") ?? "", c.Str("format") ?? "", c.Str("country") ?? "",
                    host.Loc.Format("tools.mb_tracks", (int)c.Num("tracks")), c.Str("label") ?? "" }.Where(s => s.Length > 0));
                detail.Children.Add(Choice((c.Str("title") ?? "") + (c.Str("artist") is { Length: > 0 } who ? "  —  " + who : ""), details, () =>
                {
                    host.ShowToast(L("tools.mb_loading"));
                    host.Send(new { cmd = "review_choose", id, mbid });
                }));
            }
            if (!found.Arr("candidates").Any())
                detail.Children.Add(Note(found.Str("error") == "discogs_token" ? L("review.discogs_token_needed")
                    : (found.Str("error") is string err && err.Length > 0) ? host.Loc.Format("tools.mb_error", err) : L("tools.mb_none")));
            detail.Children.Add(Button("‹  " + L("hint.back"), () => { candidates = null; BuildDetail(); }));
            return;
        }

        // the album's details
        detail.Children.Add(Group(L("review.album_details")));
        JsonElement fields = r.Obj("album_fields") ?? default;
        string[] keys = category switch
        {
            "classical" => AlbumFields.Concat(new[] { "composer", "work", "conductor" }).ToArray(),
            "soundtracks" => AlbumFields.Concat(new[] { "franchise", "st_type", "st_title" }).ToArray(),
            _ => AlbumFields,
        };
        UniformGrid grid = new() { Columns = 3 };
        foreach (string k in keys)
            grid.Children.Add(Field(L("tags." + k), fields.ValueKind == JsonValueKind.Object ? fields.Str(k) ?? "" : "", false, v => host.Send(new { cmd = "review_edit", id, key = k, value = v })));
        detail.Children.Add(grid);

        // the songs: their number, title, artist and disc, edited in place (a change in the accent)
        detail.Children.Add(Group(L("review.songs_menu") + "  ·  " + L("review.changed_mark")));
        if (r.Arr("mb_tracks").Any()) detail.Children.Add(new TextBlock { Text = L("review.match_tip"), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(2, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        List<JsonElement> mbTracks = r.Arr("mb_tracks").ToList();
        foreach (JsonElement t in r.Arr("tracks"))
        {
            string path = t.Str("path") ?? "";
            JsonElement tags = t.Obj("tags") ?? default;
            HashSet<string> changed = new(t.Arr("changed").Select(c => c.GetString() ?? ""));
            Grid row = new() { Margin = new Thickness(0, 0, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });
            int column = 0;
            foreach (string k in TrackFields)
            {
                string key = k;
                string value = tags.ValueKind == JsonValueKind.Object ? tags.Str(k) ?? "" : "";
                FrameworkElement box = Field(null, value, changed.Contains(k), v => host.Send(new { cmd = "review_edit", id, path, key, value = v }));
                Grid.SetColumn(box, column++);
                row.Children.Add(box);
            }
            // the file's name, and which track of the chosen release it is matched to: drag a song onto another to swap their
            // tracks, or click the match to pick any track of the release for it
            StackPanel one = new() { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 0) };
            one.Children.Add(row);
            DockPanel under = new() { Margin = new Thickness(8, -2, 0, 6) };
            int matched = (int)t.Num("match");
            if (mbTracks.Count > 0)
            {
                TextBlock match = new()
                {
                    Text = "⇄ " + (matched >= 0 && matched < mbTracks.Count ? mbTracks[matched].Str("number") + "  " + mbTracks[matched].Str("title") : L("review.no_match")),
                    FontSize = 11.5, FontFamily = look.Font, Foreground = matched >= 0 ? look.AccentBrush : look.DimBrush, Cursor = Cursors.Hand,
                    Margin = new Thickness(14, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = L("review.match_tip"),
                };
                DockPanel.SetDock(match, Dock.Right);
                match.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    List<DeskMenu.Item> pick = new() { new(L("review.match_pick"), null), DeskMenu.Item.Line };
                    foreach (JsonElement mt in mbTracks)
                    {
                        int index = (int)mt.Num("i");
                        pick.Add(new((index == matched ? "✓  " : "") + mt.Str("number") + "  " + mt.Str("title"), () => host.Send(new { cmd = "review_assign", id, path, index }), "queue"));
                    }
                    pick.Add(DeskMenu.Item.Line);
                    pick.Add(new(L("review.no_match"), () => host.Send(new { cmd = "review_assign", id, path, index = -1 }), "clear"));
                    DeskMenu.Show(match, look, pick);
                };
                under.Children.Add(match);
            }
            if (mbTracks.Count > 0)
                under.Children.Add(new TextBlock { Text = "⠿", FontSize = 14, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            under.Children.Add(new TextBlock { Text = t.Str("file") ?? "", FontSize = 11, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis });
            one.Children.Add(under);
            if (mbTracks.Count > 0)
            {
                Point? pressedAt = null;
                // (grabbed by the line with the file's name, so the text boxes above still select text)
                under.Background = Brushes.Transparent;
                under.Cursor = Cursors.SizeAll;
                under.PreviewMouseLeftButtonDown += (_, e) => pressedAt = e.GetPosition(under);
                under.MouseMove += (_, e) =>
                {
                    if (e.LeftButton != MouseButtonState.Pressed || pressedAt is not Point p0) return;
                    Point now = e.GetPosition(under);
                    if (Math.Abs(now.X - p0.X) < 6 && Math.Abs(now.Y - p0.Y) < 6) return;
                    pressedAt = null;
                    DragDrop.DoDragDrop(one, new DataObject("lyra-review-song", path), DragDropEffects.Move);
                };
                one.AllowDrop = true;
                one.DragOver += (_, e) =>
                {
                    e.Effects = e.Data.GetDataPresent("lyra-review-song") && (string)e.Data.GetData("lyra-review-song")! != path ? DragDropEffects.Move : DragDropEffects.None;
                    e.Handled = true;
                };
                one.DragEnter += (_, e) => { if (e.Data.GetDataPresent("lyra-review-song")) one.Background = look.HoverBrush; };
                one.DragLeave += (_, _) => one.Background = Brushes.Transparent;
                one.Drop += (_, e) =>
                {
                    e.Handled = true;
                    one.Background = Brushes.Transparent;
                    if (!e.Data.GetDataPresent("lyra-review-song")) return;
                    string from = (string)e.Data.GetData("lyra-review-song")!;
                    if (from != path) host.Send(new { cmd = "review_swap", id, a = from, b = path });
                };
            }
            detail.Children.Add(one);
        }
    }

    // ================================================================ pieces

    private FrameworkElement CoverBox(BitmapSource? image, string label)
    {
        StackPanel box = new() { Margin = new Thickness(0, 0, 10, 0), Width = 130 };
        box.Children.Add(new Border
        {
            Width = 130, Height = 130, CornerRadius = new CornerRadius(DesktopLook.R(6)),
            Background = image != null ? new ImageBrush(image) { Stretch = Stretch.Uniform } : look.HoverBrush,
        });
        box.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        return box;
    }

    /// <summary>A text box: the change is sent when the box is left (or with Enter); a changed value in the accent.</summary>
    private FrameworkElement Field(string? label, string value, bool changed, Action<string> commit)
    {
        StackPanel cell = new() { Margin = new Thickness(3, 3, 3, 3) };
        if (label != null) cell.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(2, 0, 0, 3) });
        TextBox box = new()
        {
            Text = value, FontSize = 13, FontFamily = look.Font, Foreground = changed ? look.AccentBrush : look.TextBrush, CaretBrush = look.TextBrush,
            SelectionBrush = look.AccentBrush, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(7, 5, 7, 5),
        };
        string original = value;
        void Commit()
        {
            string now = box.Text.Trim();
            if (now == original) return;
            original = now;
            commit(now);
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Commit(); e.Handled = true; }
            else if (e.Key == Key.Escape) { box.Text = original; e.Handled = true; }
        };
        cell.Children.Add(new Border { CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = look.HoverBrush, Child = box });
        return cell;
    }

    private Border Choice(string text, string details, Action run)
    {
        StackPanel inside = new();
        inside.Children.Add(new TextBlock { Text = text, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        inside.Children.Add(new TextBlock { Text = details, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextTrimming = TextTrimming.CharacterEllipsis });
        Border row = new() { Child = inside, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(DesktopLook.R(6)), Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 2) };
        row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => run();
        return row;
    }

    private TextBlock Group(string text) => new()
    {
        Text = text.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.AccentBrush, Margin = new Thickness(0, 20, 0, 8),
    };

    /// <summary>The last two folders of a path ("Soulseek\\complete\\Kiss (2012)" → "complete\\Kiss (2012)").</summary>
    private static string ShortFolder(string path)
    {
        string[] parts = path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 2 ? path : string.Join("\\", parts[^2..]);
    }

    private TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 10, 0, 10),
    };

    /// <summary>A value still being typed is sent first: the buttons don't take the keyboard, so the box never lost it — a
    /// name typed and then "Add" pressed went in with the old tags (and was put in the wrong folder by them).</summary>
    private void CommitTyping()
    {
        if (Keyboard.FocusedElement is TextBox box && IsAncestorOf(box))
        {
            Keyboard.ClearFocus();   // (its LostKeyboardFocus sends the value, before the button's own message)
            Focus();
        }
    }

    private Border Button(string text, Action? run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8), Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush },
        };
        b.MouseEnter += (_, _) => b.Opacity = 0.85;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        if (run != null) b.MouseLeftButtonUp += (_, e) => { e.Handled = true; CommitTyping(); run(); };
        return b;
    }
}
