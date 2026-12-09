using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// The settings screen's other looks (Settings › Appearance › Settings style). The same categories, rows and submenus, the
// same keys; only how they are shown and moved through changes:
//   list    — the two columns (categories, their rows) with the help under the list (MainWindow.Settings.cs);
//   tiles   — a grid of the categories (an icon, what is inside); A opens one, full width, with where you are on top;
//   preview — one list (the categories, then a category's rows) and, on the right, a live preview of the look with the help;
//   cards   — a rail of icons; a category's rows in cards by section, its submenus as tabs (LB / RB), each row's help under it,
//             on/off as switches.
public partial class MainWindow
{
    private string SettingsStyle => config.SettingsStyle is "tiles" or "preview" or "cards" ? config.SettingsStyle : "list";

    private ScrollViewer? tilesScroll;
    private readonly WrapPanel tilesWrap = new() { Orientation = Orientation.Horizontal };
    private readonly List<Border> tileHosts = new();
    private readonly List<SettingCategory> tileOwners = new();
    /// <summary>How many tiles fit across (the grid wraps to the screen's width).</summary>
    private int TileColumns => tilesScroll == null || tilesScroll.ViewportWidth <= 0 ? 4 : Math.Max(1, (int)((tilesScroll.ViewportWidth + 20) / (404 + 20)));

    private Border? samplePanel;
    private readonly Border settingsSearchButton = new() { Cursor = Cursors.Hand, Margin = new Thickness(18, 0, 0, 0) };

    /// <summary>The search button: a bar with what is searched (✕ clears it), only the magnifier, or nothing.</summary>
    private void UpdateSettingsSearchButton()
    {
        string mode = config.SettingsSearchButton is "icon" or "off" ? config.SettingsSearchButton : "bar";
        settingsSearchButton.Visibility = mode == "off" ? Visibility.Collapsed : Visibility.Visible;
        if (mode == "off") return;
        double size = Math.Max(16, screenTheme.Def.SettingsTitleSize * 0.42);
        bool searching = settingsQuery.Length > 0;
        Brush text = Solid(T.Colors.Text), secondary = Solid(T.Colors.TextSecondary);
        StackPanel inside = new() { Orientation = Orientation.Horizontal };
        inside.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M10,3 A7,7 0 1 1 9.99,3 Z M15.2,15.2 L21,21"),
            Stroke = searching ? text : secondary,
            StrokeThickness = 2.2,
            Stretch = Stretch.Uniform,
            Width = size * 0.95, Height = size * 0.95,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (mode == "bar")
        {
            inside.Children.Add(new TextBlock
            {
                Text = searching ? settingsQuery : loc["settings.search_title"],
                FontSize = size * 0.9,
                FontFamily = screenTheme.Font,
                Foreground = searching ? text : secondary,
                Margin = new Thickness(size * 0.5, 0, searching ? size * 0.4 : 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 340,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (searching) inside.Children.Add(new TextBlock { Text = "✕", FontSize = size * 0.8, Foreground = Solid(T.Colors.TextDim), VerticalAlignment = VerticalAlignment.Center, Tag = "clear" });
        }
        settingsSearchButton.Child = inside;
        settingsSearchButton.Padding = mode == "bar" ? new Thickness(size * 0.9, size * 0.5, size * 0.9, size * 0.55) : new Thickness(size * 0.6);
        settingsSearchButton.Background = config.LibrarySearchBackground ? new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255)) : Brushes.Transparent;
        settingsSearchButton.CornerRadius = new CornerRadius(screenTheme.Def.RowRadius);
    }
    private StackPanel? cardsTabs;
    private ScrollViewer? cardsTabsScroll;   // the tabs scroll sideways when they don't fit
    private readonly Dictionary<SettingCategory, System.Windows.Shapes.Path> railIcons = new();

    private static readonly Color StyleFill = Color.FromArgb(0x16, 255, 255, 255);
    private static readonly Color StyleFillOn = Color.FromArgb(0x26, 255, 255, 255);

    // a category's icon (tiles, rail), by its title key
    private static readonly Dictionary<string, string> CategoryIcons = new()
    {
        ["settings.cat.search"] = "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM21 21l-5-5",
        ["settings.cat.general"] = "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM4 12h2M18 12h2M12 4v2M12 18v2",
        ["settings.cat.appearance"] = "M4 20l6-14 4 9 2-4 4 9z",
        ["settings.cat.sound"] = "M5 10v4h3l5 4V6l-5 4zM16 9a4 4 0 0 1 0 6M18.5 6.5a8 8 0 0 1 0 11",
        ["settings.cat.libsearch"] = "M4 7h16M4 12h10M4 17h6",
        ["settings.m.cat.menus"] = "M4 7h16M4 12h10M4 17h6",
        ["settings.cat.player"] = "M4 19V5M9 19V5M14 19l4-14 3 1-4 14z",
        ["settings.cat.sharing"] = "M6 12a3 3 0 1 0 0 .01M18 6a3 3 0 1 0 0 .01M18 18a3 3 0 1 0 0 .01M8.6 10.7l6.8-3.4M8.6 13.3l6.8 3.4",
        ["settings.cat.tagfiles"] = "M4 4h9l7 7-9 9-7-7zM8 8h.01",
        ["settings.cat.controls"] = "M6 9h12a3 3 0 0 1 3 3v2a3 3 0 0 1-5 2l-1-1H9l-1 1a3 3 0 0 1-5-2v-2a3 3 0 0 1 3-3zM8 11v3M6.5 12.5h3",
        ["settings.cat.videos"] = "M4 6h12v12H4zM16 10l5-3v10l-5-3z",
        ["settings.cat.mini"] = "M4 14h10v6H4zM4 4h16v8",
        ["settings.m.cat.mini"] = "M4 14h10v6H4zM4 4h16v8",
        ["settings.cat.musicbee"] = "M9 18V5l12-2v13M9 18a3 3 0 1 1-6 0 3 3 0 0 1 6 0zM21 16a3 3 0 1 1-6 0 3 3 0 0 1 6 0z",
        ["settings.cat.addons"] = "M12 4v16M4 12h16",
        ["settings.cat.advanced"] = "M8 8l-4 4 4 4M16 8l4 4-4 4",
        ["settings.m.cat.home"] = "M4 11l8-7 8 7v9H4z",
    };

    private static System.Windows.Shapes.Path CategoryIcon(string key, double size) => new()
    {
        Data = Geometry.Parse(CategoryIcons.GetValueOrDefault(key, "M5 5h14v14H5z")),
        StrokeThickness = 1.8,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
    };

    /// <summary>A row's grid: its label and value (or switch) on one line, its help under them (the cards style).</summary>
    private static Grid RowGrid(SettingRow row)
    {
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(row.ValueText, 1);
        Grid.SetColumn(row.Switch, 1);
        row.Switch.Child = row.Knob;
        Grid.SetRow(row.HelpLine, 1);
        Grid.SetColumnSpan(row.HelpLine, 2);
        grid.Children.Add(row.Label);
        grid.Children.Add(row.ValueText);
        grid.Children.Add(row.Switch);
        grid.Children.Add(row.HelpLine);
        return grid;
    }

    /// <summary>Takes an element out of the panel or border it is in (a row moving between the list and a card).</summary>
    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Panel panel) panel.Children.Remove(element);
        else if (element.Parent is Decorator decorator) decorator.Child = null;
        else if (element.Parent is ContentControl content) content.Content = null;
    }

    /// <summary>Where you are, for the styles that show it in the title: Settings › Appearance › Library.</summary>
    private string SettingsPath()
    {
        string path = MenuCase(loc["settings.title"]);
        bool inCategory = inOptions || SettingsStyle == "cards";
        if (inCategory && categories.Count > 0) path += "  ›  " + MenuCase(loc[categories[categoryIndex].TitleKey]);
        if (subCategory != null) path += "  ›  " + MenuCase(loc[subCategory.TitleKey]);
        return path;
    }

    // ---------------------------------------------------------------- layout

    /// <summary>Puts the columns, the tiles, the preview and the tabs where the chosen style wants them.</summary>
    private void ApplySettingsLayout()
    {
        if (CategoryScroll.Parent is not Grid grid) return;
        EnsureStyleParts(grid);
        string look = SettingsStyle;

        static void Place(UIElement e, int row, int column, int span)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
            Grid.SetColumnSpan(e, span);
        }

        grid.ColumnDefinitions[0].Width = new GridLength(look == "cards" ? 132 : 330);
        CategoryScroll.Margin = new Thickness(0, 26, 0, 0);
        SettingsScroll.Margin = new Thickness(0, 26, 0, 0);
        CategoryScroll.Visibility = Visibility.Visible;
        SettingsScroll.Visibility = Visibility.Visible;
        tilesScroll!.Visibility = Visibility.Collapsed;
        samplePanel!.Visibility = Visibility.Collapsed;
        cardsTabsScroll!.Visibility = Visibility.Collapsed;
        Place(CategoryScroll, 1, 0, 1);
        Place(SettingsScroll, 1, 2, 1);
        Place(SettingsHelp, 2, 2, 1);

        switch (look)
        {
            case "tiles":
                CategoryScroll.Visibility = Visibility.Collapsed;
                SettingsScroll.Visibility = inOptions ? Visibility.Visible : Visibility.Collapsed;
                tilesScroll.Visibility = inOptions ? Visibility.Collapsed : Visibility.Visible;
                Place(SettingsScroll, 1, 0, 3);
                Place(SettingsHelp, 2, 0, 3);
                break;
            case "preview":
                CategoryScroll.Visibility = inOptions ? Visibility.Collapsed : Visibility.Visible;
                SettingsScroll.Visibility = inOptions ? Visibility.Visible : Visibility.Collapsed;
                Place(CategoryScroll, 1, 0, 3);
                Place(SettingsScroll, 1, 0, 3);
                CategoryScroll.Margin = new Thickness(0, 26, 580, 0);
                SettingsScroll.Margin = new Thickness(0, 26, 580, 0);
                samplePanel.Visibility = Visibility.Visible;
                break;
            case "cards":
                cardsTabsScroll.Visibility = Visibility.Visible;
                SettingsScroll.Margin = new Thickness(0, 84, 0, 0);
                break;
        }
    }

    private void EnsureStyleParts(Grid grid)
    {
        if (tilesScroll != null) return;
        tilesScroll = new ScrollViewer
        {
            Margin = new Thickness(0, 26, 0, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Focusable = false,
            Content = tilesWrap,
            Visibility = Visibility.Collapsed,
        };
        Grid.SetRow(tilesScroll, 1);
        Grid.SetColumnSpan(tilesScroll, 3);
        grid.Children.Add(tilesScroll);
        EdgeFade.Attach(tilesScroll);   // the top and bottom edges fade where tiles are hidden
        tilesScroll.SizeChanged += (_, _) => { if (SettingsStyle == "tiles" && !inOptions) SizeTiles(); };

        samplePanel = new Border
        {
            Width = 540,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 26, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        Grid.SetRow(samplePanel, 1);
        Grid.SetColumnSpan(samplePanel, 3);
        grid.Children.Add(samplePanel);

        cardsTabs = new StackPanel { Orientation = Orientation.Horizontal };
        cardsTabsScroll = new ScrollViewer
        {
            Content = cardsTabs,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 30, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        Grid.SetRow(cardsTabsScroll, 1);
        Grid.SetColumn(cardsTabsScroll, 2);
        grid.Children.Add(cardsTabsScroll);

        // the search for the mouse, at the top right in every style (like the library's)
        settingsSearchButton.HorizontalAlignment = HorizontalAlignment.Right;
        settingsSearchButton.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(settingsSearchButton, 0);
        Grid.SetColumnSpan(settingsSearchButton, 3);
        grid.Children.Add(settingsSearchButton);
        settingsSearchButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (e.OriginalSource is FrameworkElement { Tag: "clear" }) ClearSettingsSearch();
            else AskSettingsSearch();
        };

        // the mouse wheel over the tiles scrolls them
        tilesScroll.PreviewMouseWheel += (_, e) =>
        {
            tilesScroll.ScrollToVerticalOffset(tilesScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
    }

    // ---------------------------------------------------------------- per-row and per-category looks

    /// <summary>The cards style's rail (an icon over a short name) or the list's plain name.</summary>
    private void StyleCategoryEntry(SettingCategory category, bool selected)
    {
        Brush color = selected ? Solid(T.Colors.Text) : Solid(T.Colors.TextDim);
        if (SettingsStyle == "cards")
        {
            if (!railIcons.TryGetValue(category, out System.Windows.Shapes.Path? icon))
                railIcons[category] = icon = CategoryIcon(category.TitleKey, 26);
            if (category.Host.Child is not StackPanel)
            {
                category.Host.Child = null;
                Detach(icon);
                StackPanel stack = new() { HorizontalAlignment = HorizontalAlignment.Center };
                stack.Children.Add(icon);
                stack.Children.Add(category.Label);
                category.Host.Child = stack;
            }
            icon.Stroke = color;
            category.Label.FontSize = 13;
            category.Label.TextAlignment = TextAlignment.Center;
            category.Label.TextWrapping = TextWrapping.Wrap;
            category.Label.Margin = new Thickness(0, 5, 0, 0);
            category.Label.Text = loc[category.TitleKey];
            category.Host.Padding = new Thickness(6, 10, 6, 10);
            return;
        }
        if (category.Host.Child is StackPanel old)
        {
            old.Children.Remove(category.Label);
            category.Host.Child = category.Label;
        }
        category.Label.TextAlignment = TextAlignment.Left;
        category.Label.TextWrapping = TextWrapping.NoWrap;
        category.Label.Margin = new Thickness(0);
        category.Host.Padding = new Thickness(18, 8, 14, 8);
    }

    /// <summary>The cards style: the row's help under it, and a switch in place of On / Off.</summary>
    private void StyleRowForCards(SettingRow row)
    {
        bool cards = SettingsStyle == "cards";
        string helpKey = row.LabelKey + ".help";
        bool help = cards && row.LabelKey.Length > 0 && loc.Has(helpKey);
        row.HelpLine.Visibility = help ? Visibility.Visible : Visibility.Collapsed;
        if (help)
        {
            row.HelpLine.Text = loc[helpKey];
            row.HelpLine.Foreground = Solid(T.Colors.TextDim);
            row.HelpLine.FontFamily = screenTheme.Font;
        }

        string value = row.ValueText.Text;
        bool onOff = cards && !row.IsSub && (value == loc["value.on"] || value == loc["value.off"]);
        row.Switch.Visibility = onOff ? Visibility.Visible : Visibility.Collapsed;
        row.ValueText.Visibility = onOff ? Visibility.Collapsed : Visibility.Visible;
        if (!onOff) return;
        bool on = value == loc["value.on"];
        row.Switch.Background = on ? accentBrush : new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255));
        row.Knob.Background = on ? new SolidColorBrush(Color.FromRgb(0x10, 0x12, 0x16)) : Solid(T.Colors.TextSecondary);
        row.Knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    /// <summary>The cards style: a card per section (its title on top), in two columns, the shorter one filled first.</summary>
    private void RenderCards(SettingCategory list)
    {
        List<(FrameworkElement? Title, List<SettingRow> Rows)> groups = new();
        foreach (SettingRow row in list.Rows)
        {
            if (row.IsHeader) groups.Add((row.Host, new List<SettingRow>()));
            else
            {
                if (groups.Count == 0) groups.Add((null, new List<SettingRow>()));
                groups[^1].Rows.Add(row);
            }
        }

        // a single card: the whole width (two columns only when there is something for both)
        if (groups.Count == 1)
        {
            StackPanel only = new();
            if (groups[0].Title != null) only.Children.Add(groups[0].Title!);
            foreach (SettingRow row in groups[0].Rows) only.Children.Add(row.Host);
            SettingsList.Children.Add(new Border { Child = only, CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(StyleFill), Padding = new Thickness(10, 12, 10, 12) });
            return;
        }

        Grid columns = new();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        StackPanel left = new(), right = new();
        Grid.SetColumn(right, 2);
        columns.Children.Add(left);
        columns.Children.Add(right);
        int leftWeight = 0, rightWeight = 0;

        foreach ((FrameworkElement? title, List<SettingRow> rows) in groups)
        {
            StackPanel inner = new();
            if (title != null) inner.Children.Add(title);
            foreach (SettingRow row in rows) inner.Children.Add(row.Host);
            Border card = new()
            {
                Child = inner,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(StyleFill),
                Padding = new Thickness(10, title == null ? 12 : 2, 10, 12),
                Margin = new Thickness(0, 0, 0, 18),
            };
            int weight = rows.Count * 2 + 1;
            if (leftWeight <= rightWeight) { left.Children.Add(card); leftWeight += weight; }
            else { right.Children.Add(card); rightWeight += weight; }
        }
        SettingsList.Children.Add(columns);
    }

    // ---------------------------------------------------------------- what each style draws on refresh

    private void RefreshSettingsStyle(SettingCategory current)
    {
        switch (SettingsStyle)
        {
            case "tiles":
                if (!inOptions) RefreshTiles();
                break;
            case "preview":
                RefreshSample(current);
                break;
            case "cards":
                RefreshCardsTabs();
                break;
        }
    }

    // ---- tiles

    /// <summary>The tiles share the whole width: as many as fit across, each as wide as the screen allows.</summary>
    private void SizeTiles()
    {
        if (tilesScroll == null) return;
        double width = tilesScroll.ViewportWidth > 0 ? tilesScroll.ViewportWidth : tilesScroll.ActualWidth;
        if (width <= 0) return;
        int columns = TileColumns;
        double tile = Math.Floor(width / columns) - 20;
        foreach (Border t in tileHosts)
        {
            t.Width = Math.Max(200, tile);
            t.Height = Math.Clamp(tile * 0.4, 150, 220);
        }
    }

    private void RefreshTiles()
    {
        if (!tileOwners.SequenceEqual(categories)) BuildTiles();
        SizeTiles();
        Brush text = Solid(T.Colors.Text), dim = Solid(T.Colors.TextSecondary);
        for (int i = 0; i < tileHosts.Count; i++)
        {
            bool on = i == categoryIndex;
            Border tile = tileHosts[i];
            tile.BorderBrush = on ? accentBrush : Brushes.Transparent;
            tile.Background = new SolidColorBrush(on ? StyleFillOn : StyleFill);
            if (tile.Child is DockPanel dock)
                foreach (UIElement part in dock.Children)
                {
                    if (part is System.Windows.Shapes.Path icon) icon.Stroke = on ? text : dim;
                    else if (part is StackPanel words && words.Children.Count > 0 && words.Children[0] is TextBlock name)
                    {
                        name.Foreground = text;
                        name.FontFamily = screenTheme.TitleFont;
                        name.Text = MenuCase(loc[categories[i].TitleKey]);
                        if (words.Children.Count > 1 && words.Children[1] is TextBlock about) about.Foreground = dim;
                    }
                }
        }
    }

    private void BuildTiles()
    {
        tilesWrap.Children.Clear();
        tileHosts.Clear();
        tileOwners.Clear();
        for (int i = 0; i < categories.Count; i++)
        {
            SettingCategory category = categories[i];
            int index = i;
            System.Windows.Shapes.Path icon = CategoryIcon(category.TitleKey, 34);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            DockPanel.SetDock(icon, Dock.Top);
            StackPanel words = new();
            words.Children.Add(new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock { Text = TileAbout(category), FontSize = 15, Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            DockPanel.SetDock(words, Dock.Bottom);
            DockPanel dock = new() { LastChildFill = false };
            dock.Children.Add(icon);
            dock.Children.Add(words);
            Border tile = new()
            {
                Child = dock,
                Width = 404,
                Height = 156,
                Margin = new Thickness(0, 0, 20, 20),
                Padding = new Thickness(20, 18, 20, 18),
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(3),
                Cursor = Cursors.Hand,
            };
            tile.MouseMove += (_, e) =>
            {
                if (categoryIndex == index || !MouseNav.Hover(e)) return;
                categoryIndex = index;
                subCategory = null;
                RenderCategory();
                RefreshSettings();
            };
            tile.MouseLeftButtonUp += (_, _) =>
            {
                categoryIndex = index;
                subCategory = null;
                RenderCategory();
                if (categories[index].Rows.Count > 0) inOptions = true;
                RefreshSettings();
            };
            tilesWrap.Children.Add(tile);
            tileHosts.Add(tile);
            tileOwners.Add(category);
        }
    }

    /// <summary>What a category holds, in a line: its submenus' names, else its first rows'.</summary>
    private string TileAbout(SettingCategory category)
    {
        List<string> names = category.Rows.Where(r => r.IsSub).Select(r => loc[r.LabelKey]).ToList();
        if (names.Count == 0) names = category.Rows.Where(r => !r.IsHeader).Select(r => r.Text ?? loc[r.LabelKey]).ToList();
        return string.Join(", ", names.Take(4)) + (names.Count > 4 ? "…" : "");
    }

    private void RevealTile()
    {
        if (tilesScroll == null || categoryIndex >= tileHosts.Count) return;
        SmoothScroll.Reveal(tilesScroll, tileHosts[categoryIndex], tilesWrap);
    }

    // ---- preview

    /// <summary>
    /// The preview: a small library header (the categories with the highlight and the capitals chosen, the tabs), list rows
    /// with the selection mark, Now Playing's line in the title font and the accent; then what the chosen setting does.
    /// Drawn again on every change, so it follows the setting as it changes.
    /// </summary>
    private void RefreshSample(SettingCategory current)
    {
        if (samplePanel == null) return;
        ScreensDef def = screenTheme.Def;
        Brush text = Solid(T.Colors.Text), secondary = Solid(T.Colors.TextSecondary), dim = Solid(T.Colors.TextDim);
        StackPanel root = new();
        root.Children.Add(new TextBlock { Text = MenuCase(loc["settings.preview"]), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = accentBrush, Margin = new Thickness(4, 0, 0, 8) });

        StackPanel inner = new();
        // the categories, as the library shows them
        StackPanel cats = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        string shown = library.Category;
        foreach (string category in new[] { "modern", "classical", "soundtracks" })
        {
            string name = loc["category." + category];
            if (config.CategoryCaps) name = name.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
            bool on = category == shown;
            Border chip = new()
            {
                Child = new TextBlock { Text = name, FontSize = 19, FontWeight = FontWeights.Bold, FontFamily = screenTheme.TitleFont, Foreground = on ? new SolidColorBrush(LibraryScreen.CategoryColor(category)) : dim },
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 10, 0),
            };
            screenTheme.Mark.Apply(chip, null, on, lead: 10, radius: def.RowRadius);
            cats.Children.Add(chip);
        }
        inner.Children.Add(cats);

        // a few rows, the first chosen
        List<string> names = library.Albums.Select(a => a.Title).Where(t => t.Length > 0).Take(3).ToList();
        while (names.Count < 3) names.Add("—");
        for (int i = 0; i < names.Count; i++)
        {
            Border row = new()
            {
                Child = new TextBlock { Text = names[i], FontSize = def.SettingsRowSize, Foreground = i == 0 ? text : secondary, FontFamily = screenTheme.Font, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(0, 0, 0, 2),
            };
            screenTheme.Mark.Apply(row, null, i == 0, lead: 14, radius: def.RowRadius);
            inner.Children.Add(row);
        }

        // Now Playing's line
        TrackInfo? track = NpTrack;
        inner.Children.Add(new TextBlock
        {
            Text = track == null ? loc["home.nothing_playing"] : (string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.Url) : track.Title),
            FontSize = 22, FontWeight = FontWeights.SemiBold, FontFamily = screenTheme.TitleFont, Foreground = text,
            Margin = new Thickness(4, 18, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        double duration = NpDuration, position = NpPosition;
        Grid bar = new() { Margin = new Thickness(4, 10, 4, 0), Height = 5 };
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, duration > 0 ? position / duration : 0.4), GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, duration > 0 ? 1 - position / duration : 0.6), GridUnitType.Star) });
        Grid.SetColumnSpan(bar.Children[0], 2);
        bar.Children.Add(new Border { CornerRadius = new CornerRadius(2.5), Background = accentBrush });
        inner.Children.Add(bar);

        root.Children.Add(new Border
        {
            Child = inner,
            Padding = new Thickness(20),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255)),
            BorderThickness = new Thickness(1),
        });

        // what the chosen setting (or category) does
        string helpKey = inOptions && current.Rows.Count > 0 && current.Selected < current.Rows.Count ? current.Rows[current.Selected].LabelKey + ".help" : "";
        string help = helpKey.Length > 0 && loc.Has(helpKey) ? loc[helpKey] : !inOptions && categories.Count > 0 ? TileAbout(categories[categoryIndex]) : "";
        if (help.Length > 0)
            root.Children.Add(new TextBlock { Text = help, FontSize = 17, Foreground = secondary, FontFamily = screenTheme.Font, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 18, 0, 0), LineHeight = 25 });
        // taller than the screen (small windows): it scrolls, its bar hidden
        samplePanel.Child = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    }

    // ---- cards

    /// <summary>The cards style's tabs: the category itself, then its submenus.</summary>
    private List<(SettingCategory? Sub, string Name)> CardTabs()
    {
        List<(SettingCategory?, string)> tabs = new();
        if (categories.Count == 0) return tabs;
        SettingCategory top = categories[categoryIndex];
        tabs.Add((null, loc["settings.cards_overview"]));
        foreach (SettingRow row in top.Rows)
            if (row.IsSub && row.Sub != null) tabs.Add((row.Sub, loc[row.LabelKey]));
        return tabs;
    }

    private void RefreshCardsTabs()
    {
        if (cardsTabs == null) return;
        cardsTabs.Children.Clear();
        List<(SettingCategory? Sub, string Name)> tabs = CardTabs();
        if (tabs.Count < 2) return;   // no submenus: no tabs
        Border? chosen = null;
        foreach ((SettingCategory? sub, string name) in tabs)
        {
            bool on = sub == subCategory;
            StackPanel item = new() { Margin = new Thickness(0, 0, 26, 0) };
            item.Children.Add(new TextBlock { Text = MenuCase(name), FontSize = 18, FontWeight = FontWeights.SemiBold, FontFamily = screenTheme.TitleFont, Foreground = on ? Solid(T.Colors.Text) : Solid(T.Colors.TextDim) });
            item.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 5, 0, 0), Background = on ? accentBrush : Brushes.Transparent });
            Border host = new() { Child = item, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            SettingCategory? target = sub;
            host.MouseLeftButtonUp += (_, _) =>
            {
                subCategory = target;
                inOptions = true;
                RenderCategory();
                RefreshSettings();
            };
            cardsTabs.Children.Add(host);
            if (on) chosen = host;
        }
        // the chosen tab in view (the list of tabs can be wider than the screen)
        if (chosen != null && cardsTabsScroll != null)
        {
            Border tab = chosen;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    cardsTabsScroll.UpdateLayout();
                    double left = tab.TransformToAncestor(cardsTabs).Transform(new Point(0, 0)).X;
                    double view = cardsTabsScroll.ViewportWidth, width = tab.ActualWidth;
                    if (view <= 0) return;
                    if (left - 60 < cardsTabsScroll.HorizontalOffset) cardsTabsScroll.ScrollToHorizontalOffset(Math.Max(0, left - 60));
                    else if (left + width + 60 > cardsTabsScroll.HorizontalOffset + view) cardsTabsScroll.ScrollToHorizontalOffset(left + width + 60 - view);
                }
                catch { /* not laid out yet */ }
            }));
        }
    }

    // ---------------------------------------------------------------- input

    /// <summary>The styles' own moves: the tiles' grid, the cards' tabs (LB / RB). True when the action was used.</summary>
    private bool HandleSettingsStyleAction(InputAction action)
    {
        string look = SettingsStyle;
        if (look == "tiles" && !inOptions)
        {
            int count = categories.Count;
            int to = action switch
            {
                InputAction.Left => categoryIndex - 1,
                InputAction.Right => categoryIndex + 1,
                InputAction.Up => categoryIndex - TileColumns,
                InputAction.Down => categoryIndex + TileColumns,
                _ => -99,
            };
            if (to != -99)
            {
                categoryIndex = Math.Clamp(to, 0, count - 1);
                subCategory = null;
                RenderCategory();
                return true;
            }
            if (action == InputAction.Accept)
            {
                if (categories[categoryIndex].Rows.Count > 0) inOptions = true;
                return true;
            }
            return false;
        }
        if (look == "cards" && action is InputAction.PrevTrack or InputAction.NextTrack)
        {
            List<(SettingCategory? Sub, string Name)> tabs = CardTabs();
            if (tabs.Count < 2) return true;
            int at = Math.Max(0, tabs.FindIndex(t => t.Sub == subCategory));
            int next = Wrap(at, tabs.Count, action == InputAction.PrevTrack ? -1 : 1);
            subCategory = tabs[next].Sub;
            inOptions = true;
            RenderCategory();
            return true;
        }
        return false;
    }
}
