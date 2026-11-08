using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer.Controls;

/// <summary>As configurações do próprio mini player (fundo, escurecimento, animações, alfinete, nome, atalho, posição...).</summary>
public sealed class MiniSettingsPage : MiniPage
{
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
    private readonly StackPanel list = new();
    private readonly StackPanel tabBar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
    private readonly List<(Border Tab, TextBlock Text, string Group)> tabs = new();
    private List<string> groups = new();
    private int tabIndex;
    private List<MiniSetting> visible = new();
    private readonly List<(Border Row, TextBlock Label, TextBlock Value)> rows = new();
    private IReadOnlyList<MiniSetting> settings = Array.Empty<MiniSetting>();
    private int selected;

    public override string TitleKey => "menu.settings";

    public MiniSettingsPage(IScreenHost host, MiniPanel shell) : base(host, shell)
    {
        scroll.Content = list;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Children.Add(tabBar);
        SetRow(scroll, 1);
        Children.Add(scroll);
    }

    private void BuildTabs()
    {
        tabBar.Children.Clear();
        tabs.Clear();
        groups = settings.Select(x => x.Group).Distinct().ToList();
        tabIndex = Math.Clamp(tabIndex, 0, Math.Max(0, groups.Count - 1));
        for (int i = 0; i < groups.Count; i++)
        {
            int index = i;
            TextBlock text = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Border tab = new() { Child = text, Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            tab.MouseLeftButtonUp += (_, _) => SelectTab(index);
            tabBar.Children.Add(tab);
            tabs.Add((tab, text, groups[i]));
        }
    }

    private void SelectTab(int index)
    {
        if (groups.Count == 0) return;
        index = (index % groups.Count + groups.Count) % groups.Count;
        if (index == tabIndex && rows.Count > 0) return;
        tabIndex = index;
        selected = 0;
        Build();
        Refresh();
        scroll.ScrollToTop();
        for (int i = 0; i < rows.Count; i++) MiniMotion.Fade(rows[i].Row, 1, Shell.Ms(200), from: 0, delay: Shell.Ms(18) * i);
    }

    public override void OnEnter(object? argument)
    {
        settings = Host.MiniSettings;
        selected = 0;
        tabIndex = 0;
        BuildTabs();
        Build();
        Restyle();
        for (int i = 0; i < rows.Count; i++) MiniMotion.Fade(rows[i].Row, 1, Shell.Ms(240), from: 0, delay: Shell.Ms(25) * i);
        scroll.ScrollToTop();
    }

    private void Build()
    {
        list.Children.Clear();
        rows.Clear();
        string group = groups.Count > 0 ? groups[tabIndex] : "look";
        visible = settings.Where(x => x.Group == group).ToList();
        for (int i = 0; i < visible.Count; i++)
        {
            int index = i;
            TextBlock label = new() { FontSize = 15.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            TextBlock value = new() { FontSize = 15.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(14, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(label);
            SetColumn(value, 1);
            grid.Children.Add(value);

            Border row = new() { Child = grid, Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 2), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            row.MouseLeftButtonUp += (_, _) =>
            {
                selected = index;
                Activate();
            };
            row.MouseMove += (_, e) =>
            {
                if (selected == index || !MouseNav.Hover(e)) return;
                selected = index;
                Refresh();
            };
            list.Children.Add(row);
            rows.Add((row, label, value));
        }
    }

    public override void Restyle() => Refresh();
    public override void Tick() => Refresh();

    private void Refresh()
    {
        ScreenTheme style = Host.Style;
        for (int t = 0; t < tabs.Count; t++)
        {
            bool current = t == tabIndex;
            tabs[t].Text.Text = Host.Loc["settings.mini_tab_" + tabs[t].Group];
            tabs[t].Text.FontFamily = style.Font;
            tabs[t].Text.Foreground = current ? style.TextBrush : style.DimBrush;
            style.Mark.Apply(tabs[t].Tab, null, current, true, HorizontalAlignment.Center, 10, style.Def.RowRadius);
        }
        for (int i = 0; i < rows.Count && i < visible.Count; i++)
        {
            bool on = i == selected;
            rows[i].Label.Text = Host.Loc[visible[i].LabelKey];
            rows[i].Label.FontFamily = style.Font;
            rows[i].Label.Foreground = on ? style.TextBrush : style.SecondaryBrush;
            rows[i].Value.Text = visible[i].Value();
            rows[i].Value.FontFamily = style.Font;
            rows[i].Value.Foreground = on ? style.AccentBrush : style.DimBrush;
            style.Mark.Apply(rows[i].Row, null, on, true, HorizontalAlignment.Left, 14, style.Def.RowRadius);
        }
        if (selected < rows.Count && rows[selected].Row.IsLoaded) SmoothScroll.Reveal(scroll, rows[selected].Row, list);
    }

    private void Activate()
    {
        if (selected >= visible.Count) return;
        MiniSetting setting = visible[selected];
        if (setting.Activate != null) setting.Activate();
        else setting.Change?.Invoke(1);
        Refresh();
    }

    public override bool HandleAction(InputAction action)
    {
        if (visible.Count == 0) return false;

        switch (action)
        {
            case InputAction.PrevTrack:
                SelectTab(tabIndex - 1);
                return true;
            case InputAction.NextTrack:
                SelectTab(tabIndex + 1);
                return true;
            case InputAction.Up:
                selected = (selected - 1 + visible.Count) % visible.Count;
                Refresh();
                return true;
            case InputAction.Down:
                selected = (selected + 1) % visible.Count;
                Refresh();
                return true;
            case InputAction.Left:
                visible[selected].Change?.Invoke(-1);
                Refresh();
                return true;
            case InputAction.Right:
                visible[selected].Change?.Invoke(1);
                Refresh();
                return true;
            case InputAction.Accept:
                Activate();
                return true;
            case InputAction.Back:
                Shell.GoBackOrHome();
                return true;
        }
        return false;
    }
}
