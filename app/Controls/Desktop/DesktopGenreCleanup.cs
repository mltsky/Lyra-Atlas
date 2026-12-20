using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// Cleaning up genres (Tools › Clean up genres): the library's genres spelled in slightly different ways, in groups. In
/// each group, a click on a name makes it the one they all become (✎: a name of one's own), a right-click leaves a name
/// out, the switch skips the group. Below, any genres can be picked by hand and joined into one. Apply writes the songs'
/// genre tags.
/// </summary>
public sealed class DesktopGenreCleanup : Grid
{
    private readonly IDesktopHost host;
    private readonly Visual scene;
    private DesktopLook look;
    private readonly Border card = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), Width = 820 };
    private readonly Grid cardBody = new();
    private DeskGlass? glass;
    private readonly Grid content = new() { Margin = new Thickness(26, 20, 24, 20) };
    private readonly StackPanel top = new();
    private DeskFloat floating = null!;   // dragged by its heading, left where it was put
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly StackPanel list = new();
    private readonly StackPanel bottom = new() { Margin = new Thickness(0, 12, 0, 0) };

    private List<GenreCleanup.Group> groups = new();
    private List<GenreCleanup.Variant> census = new();
    private readonly HashSet<string> picked = new(StringComparer.Ordinal);   // "by hand": the genres chosen to join
    private GenreCleanup.Group? naming;                                    // a group whose name is being typed
    private TextBox? nameBox, handBox;
    private string filter = "";
    private bool confirming;

    public DesktopGenreCleanup(IDesktopHost host, DesktopLook look, Visual scene)
    {
        this.host = host;
        this.look = look;
        this.scene = scene;
        Visibility = Visibility.Collapsed;
        // (it floats: a click away no longer closes it, and the window behind it stays usable)
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        scroll.Content = list;
        SetRow(scroll, 1);
        SetRow(bottom, 2);
        content.Children.Add(top);
        content.Children.Add(scroll);
        content.Children.Add(bottom);
        cardBody.Children.Add(content);
        card.Child = cardBody;
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black };
        card.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Children.Add(card);
        floating = DeskFloat.Make(this, card, host.Config, "genres");
        floating.DragBy(top);
        SizeChanged += (_, _) => card.Height = Math.Max(380, ActualHeight * 0.86);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (naming != null) { naming = null; Build(); }
            else if (confirming) { confirming = false; Build(); }
            else Close();
            e.Handled = true;
        };
    }

    public bool IsOpen => Visibility == Visibility.Visible;
    private string L(string key) => host.Loc[key];

    public void Open(DesktopLook current)
    {
        look = current;
        if (!host.Library.Loaded)
        {
            host.ShowToast(L("desktop.loading"));
            return;
        }
        groups = GenreCleanup.FindGroups(host.Library.AllTracks);
        census = GenreCleanup.Census(host.Library.AllTracks);
        picked.Clear();
        naming = null;
        confirming = false;
        filter = "";
        handBox = null;
        Build();
        Visibility = Visibility.Visible;
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        // (it rises in, fading: no zoom)
        TranslateTransform rise = new(0, 18);
        card.RenderTransform = rise;
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.DeskMs(200)) { EasingFunction = ease });
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, Motion.DeskMs(260)) { EasingFunction = ease });
        Focus();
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
    }

    private int SongsToChange => GenreCleanup.Plan(host.Library.AllTracks, GenreCleanup.RenamesOf(groups)).Sum(kv => kv.Value.Count);

    // ================================================================ drawing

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

        // ---- the heading
        top.Children.Clear();
        DockPanel head = new();
        DeskButton close = new("close", 15, look.SecondaryBrush, tooltip: L("desktop.close"));
        close.Click += Close;
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new TextBlock { Text = L("genres.title"), FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = look.TitleFont, Foreground = look.TextBrush });
        top.Children.Add(head);
        top.Children.Add(new TextBlock { Text = L(onTree ? "genres.tree_intro" : "genres.intro"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) });
        // ---- the two sides of the manager: joining genres, and how they sit under one another
        WrapPanel tabs = new() { Margin = new Thickness(0, 0, 0, 10) };
        foreach ((string key, bool tree) in new[] { ("genres.tab_merge", false), ("genres.tab_tree", true) })
        {
            bool wanted = tree;
            Border tab = Chip(L(key), onTree == tree, false);
            tab.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (onTree == wanted) return;
                onTree = wanted;
                Build();
            };
            tabs.Children.Add(tab);
        }
        top.Children.Add(tabs);

        list.Children.Clear();
        if (onTree)
        {
            BuildTree();
            bottom.Children.Clear();
            return;
        }

        // ---- the groups found
        list.Children.Add(Heading(groups.Count == 0 ? L("genres.none") : host.Loc.Format("genres.title_found", groups.Count)));
        foreach (GenreCleanup.Group g in groups) list.Children.Add(GroupRow(g));

        // ---- by hand: any genres joined into one
        list.Children.Add(Heading(L("genres.by_hand")));
        list.Children.Add(new TextBlock { Text = L("genres.by_hand_help"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        WrapPanel handRow = new() { Margin = new Thickness(0, 0, 0, 8) };
        TextBox search = Box(filter, 200);
        search.TextChanged += (_, _) =>
        {
            filter = search.Text;
            PaintCensus();
        };
        handRow.Children.Add(Label(L("genres.find")));
        handRow.Children.Add(Wrap(search));
        list.Children.Add(handRow);
        censusPanel = new WrapPanel();
        list.Children.Add(censusPanel);
        PaintCensus();
        handBox ??= Box("", 220);
        if (handBox.Parent is Border oldHand) oldHand.Child = null;
        WrapPanel join = new() { Margin = new Thickness(0, 10, 0, 6) };
        join.Children.Add(Label(L("genres.join_into")));
        join.Children.Add(Wrap(handBox));
        join.Children.Add(Button(L("genres.join"), JoinPicked, main: true));
        list.Children.Add(join);

        // ---- the foot
        bottom.Children.Clear();
        WrapPanel foot = new();
        int songs = SongsToChange;
        if (confirming)
        {
            foot.Children.Add(Label(host.Loc.Format("genres.confirm", songs)));
            foot.Children.Add(Button(L("genres.apply_now"), Apply, main: true));
            foot.Children.Add(Button(L("tags.cancel"), () => { confirming = false; Build(); }));
        }
        else
        {
            // one genre renamed everywhere: picked from the list (typing narrows it), then its new name
            Border renameOne = Button(L("genres.rename") + "…", null);
            renameOne.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                List<string> all = host.Library.AllTracks.SelectMany(t => GenreTree.All(t.Genre)).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();
                DeskPicker.Show(renameOne, look, L("genres.rename"), all, genre =>
                    DeskPrompt.Show(renameOne, look, host.Loc.Format("genres.rename_prompt", genre), genre, name =>
                    {
                        string to = name.Trim();
                        if (to.Length > 0 && to != genre) host.ApplyGenreRenames(new Dictionary<string, string> { [genre] = to });
                    }));
            };
            foot.Children.Add(renameOne);
            foot.Children.Add(Label(host.Loc.Format("genres.songs", songs)));
            foot.Children.Add(Button(L("genres.apply"), () =>
            {
                if (SongsToChange == 0) return;
                confirming = true;
                Build();
            }, main: songs > 0));
        }
        bottom.Children.Add(foot);
    }

    private bool onTree;   // which side is shown: joining genres, or the hierarchy

    /// <summary>
    /// The hierarchy: every genre with the genre it is part of, the children indented under their parent, and the rule
    /// that makes a song tagged with a sub-genre count under its parent too.
    /// </summary>
    private void BuildTree()
    {
        Dictionary<string, string> parents = host.Config.GenreParents;
        List<string> all = host.Library.AllTracks.SelectMany(t => GenreTree.All(t.Genre))
            .Concat(parents.Values.Where(v => v.Length > 0))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();

        // the rule
        WrapPanel rule = new() { Margin = new Thickness(0, 0, 0, 10) };
        rule.Children.Add(Label(L("genres.roll_up")));
        rule.Children.Add(Switch(() => host.Config.GenreRollUp, v =>
        {
            host.Config.GenreRollUp = v;
            host.SaveConfig();
            host.Library.GenreRollUp = v;
            host.Library.NotifyChanged();
        }));
        list.Children.Add(rule);
        list.Children.Add(new TextBlock
        {
            Text = L("genres.roll_up_help"), FontSize = 12.5, FontFamily = look.Font, Foreground = look.DimBrush,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });

        list.Children.Add(Heading(L("genres.tree_title")));
        // the top level first, then what is under each of them
        List<string> top = all.Where(g => !parents.TryGetValue(g, out string? p) || p.Length == 0
            || !all.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (string parent in top)
        {
            list.Children.Add(TreeRow(parent, all, 0));
            foreach (string child in all.Where(g => parents.TryGetValue(g, out string? p) && string.Equals(p, parent, StringComparison.OrdinalIgnoreCase)))
                list.Children.Add(TreeRow(child, all, 1));
        }
    }

    /// <summary>A genre in the hierarchy: its name, how many songs have it, and the genre it is part of (or none).</summary>
    private FrameworkElement TreeRow(string genre, List<string> all, int depth)
    {
        int songs = host.Library.AllTracks.Count(t => GenreTree.All(t.Genre).Contains(genre, StringComparer.OrdinalIgnoreCase));
        DockPanel row = new();
        Border part = Button(host.Config.GenreParents.TryGetValue(genre, out string? has) && has.Length > 0 ? has : L("genres.top_level"), null);
        part.Margin = new Thickness(10, 0, 0, 0);
        part.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            List<string> choices = new() { L("genres.top_level") };
            choices.AddRange(all.Where(g => !string.Equals(g, genre, StringComparison.OrdinalIgnoreCase)));
            DeskPicker.Show(part, look, host.Loc.Format("genres.part_of", genre), choices, chosen =>
            {
                foreach (string old in host.Config.GenreParents.Keys.Where(k => string.Equals(k, genre, StringComparison.OrdinalIgnoreCase)).ToList())
                    host.Config.GenreParents.Remove(old);
                if (chosen != L("genres.top_level")) host.Config.GenreParents[genre] = chosen;
                host.SaveConfig();
                host.Library.ChosenGenreParents = host.Config.GenreParents;
                host.Library.NotifyChanged();
                Build();
            });
        };
        DockPanel.SetDock(part, Dock.Right);
        row.Children.Add(part);
        row.Children.Add(new TextBlock
        {
            Text = genre + "   " + songs, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return new Border
        {
            Child = row, CornerRadius = new CornerRadius(DesktopLook.R(8)), Background = depth > 0 ? Brushes.Transparent : look.HoverBrush,
            Padding = new Thickness(12, 7, 10, 7), Margin = new Thickness(depth * 22, 0, 0, 5),
        };
    }

    private WrapPanel censusPanel = new();

    /// <summary>Every genre (those the search finds) as a chip: a click picks it (or not) for joining by hand.</summary>
    private void PaintCensus()
    {
        censusPanel.Children.Clear();
        string f = filter.Trim();
        foreach (GenreCleanup.Variant v in census.Where(v => f.Length == 0 || v.Name.Contains(f, StringComparison.CurrentCultureIgnoreCase) || picked.Contains(v.Name)).Take(300))
        {
            bool on = picked.Contains(v.Name);
            Border chip = Chip(v.Name + "  " + v.Songs, on, false);
            string name = v.Name;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!picked.Remove(name)) picked.Add(name);
                if (picked.Count == 1 && handBox != null && handBox.Text.Trim().Length == 0) handBox.Text = name;
                PaintCensus();
            };
            censusPanel.Children.Add(chip);
        }
    }

    private FrameworkElement GroupRow(GenreCleanup.Group g)
    {
        Border box = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(8)), Background = look.HoverBrush, Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6),
            Opacity = g.Apply ? 1 : 0.55,
        };
        DockPanel row = new();
        FrameworkElement onOff = Switch(() => g.Apply, v => { g.Apply = v; Build(); });
        onOff.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(onOff, Dock.Right);
        row.Children.Add(onOff);
        StackPanel left = new();
        WrapPanel names = new();
        foreach (GenreCleanup.Variant v in g.Variants)
        {
            bool target = v.Name == g.Target, leftOut = g.Left.Contains(v.Name);
            Border chip = Chip(v.Name + "  " + v.Songs, target, leftOut);
            chip.ToolTip = L("genres.chip_help");
            string name = v.Name;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                g.Target = name;
                g.Left.Remove(name);
                g.Apply = true;
                Build();
            };
            chip.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!g.Left.Remove(name)) g.Left.Add(name);
                Build();
            };
            names.Children.Add(chip);
        }
        left.Children.Add(names);
        // what they become (a name of one's own: ✎)
        WrapPanel becomes = new() { Margin = new Thickness(0, 4, 0, 0) };
        becomes.Children.Add(new TextBlock { Text = "→", FontSize = 14, FontFamily = look.Font, Foreground = look.AccentBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) });
        if (naming == g && nameBox != null)
        {
            if (nameBox.Parent is Border oldName) oldName.Child = null;
            becomes.Children.Add(Wrap(nameBox));
            becomes.Children.Add(Button(L("eq.save"), () => SaveName(g), main: true));
        }
        else
        {
            becomes.Children.Add(new TextBlock { Text = g.Target, FontSize = 14, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.TextBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            DeskButton edit = new("settings", 12, look.SecondaryBrush, tooltip: L("genres.name_prompt"), padding: 4);
            edit.Click += () =>
            {
                naming = g;
                nameBox = Box(g.Target, 220);
                nameBox.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter) { SaveName(g); e.Handled = true; }
                };
                Build();
                Dispatcher.BeginInvoke(new Action(() => { nameBox?.Focus(); nameBox?.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
            };
            becomes.Children.Add(edit);
            if (g.SongsChanged > 0)
                becomes.Children.Add(new TextBlock { Text = host.Loc.Format("genres.songs", g.SongsChanged), FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        }
        left.Children.Add(becomes);
        row.Children.Add(left);
        box.Child = row;
        return box;
    }

    private void SaveName(GenreCleanup.Group g)
    {
        string name = nameBox?.Text.Trim() ?? "";
        naming = null;
        nameBox = null;
        if (name.Length > 0)
        {
            g.Target = name;
            g.Apply = true;
        }
        Build();
    }

    /// <summary>The genres picked by hand become a group of their own (into the name typed).</summary>
    private void JoinPicked()
    {
        string into = handBox?.Text.Trim() ?? "";
        if (picked.Count < 1 || into.Length == 0)
        {
            host.ShowToast(L("genres.join_need"));
            return;
        }
        GenreCleanup.Group g = new() { Target = into };
        foreach (string name in picked)
            if (census.FirstOrDefault(v => v.Name == name) is GenreCleanup.Variant v) g.Variants.Add(v);
        // (a name already in another group: it's taken out of that one)
        foreach (GenreCleanup.Group other in groups)
            foreach (string name in picked) other.Left.Add(name);
        groups.Insert(0, g);
        picked.Clear();
        handBox = null;
        Build();
    }

    private void Apply()
    {
        int songs = host.ApplyGenreRenames(GenreCleanup.RenamesOf(groups));
        confirming = false;
        if (songs > 0) Close();
        else Build();
    }

    // ================================================================ parts

    private TextBlock Heading(string text) => new()
    {
        Text = look.Tab(text), FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = look.Font, Foreground = look.SecondaryBrush, Margin = new Thickness(0, 12, 0, 8),
    };

    private TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.SecondaryBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
    };

    private Border Chip(string text, bool on, bool faded)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(12)),
            Padding = new Thickness(10, 3, 10, 4),
            Margin = new Thickness(0, 2, 6, 2),
            Cursor = Cursors.Hand,
            Background = on ? look.AccentBrush : Brushes.Transparent,
            BorderBrush = on ? look.AccentBrush : look.DividerBrush,
            BorderThickness = new Thickness(1),
            Opacity = faded ? 0.4 : 1,
            Child = new TextBlock
            {
                Text = text, FontSize = 12.5, FontFamily = look.Font,
                Foreground = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
                TextDecorations = faded ? TextDecorations.Strikethrough : null,
            },
        };
        return b;
    }

    private TextBox Box(string text, double width) => new()
    {
        Text = text, MinWidth = width, FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush, CaretBrush = look.TextBrush,
        Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5),
    };

    private Border Wrap(TextBox box) => new()
    {
        CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, ClipToBounds = true, Background = look.HoverBrush, Margin = new Thickness(0, 0, 8, 0),
    };

    private Border Button(string text, Action? run, bool main = false)
    {
        Border b = new()
        {
            CornerRadius = new CornerRadius(DesktopLook.R(7)),
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 2, 8, 2),
            Cursor = Cursors.Hand,
            Background = main ? look.AccentBrush : look.HoverBrush,
            Child = new TextBlock
            {
                Text = text, FontSize = 13, FontFamily = look.Font,
                Foreground = main ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
            },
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
