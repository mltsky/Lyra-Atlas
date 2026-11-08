using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;
using HtpcPlayer.Theming;

namespace HtpcPlayer;

// Configurações em tela cheia: categorias à esquerda, opções da categoria à direita (com títulos de seção dentro das
// categorias longas). As duas colunas rolam, então cabe qualquer quantidade de opções.
public partial class MainWindow
{
    private sealed class SettingRow
    {
        public required string LabelKey { get; init; }
        public required Func<string> Value { get; init; }
        public Action<int>? Change { get; init; }
        public Action? Activate { get; init; }
        public bool IsHeader { get; init; }
        public bool IsSub { get; init; }
        public Border Host { get; } = new();
        public TextBlock Label { get; } = new();
        public TextBlock ValueText { get; } = new();
    }

    private sealed class SettingCategory
    {
        public required string TitleKey { get; init; }
        public SettingCategory? Parent { get; init; }   // sub menu: pertence a uma categoria (ex.: Aparência › Listas)
        public List<SettingRow> Rows { get; } = new();
        public int Selected { get; set; }
        public Border Host { get; } = new();
        public TextBlock Label { get; } = new();
    }

    private readonly List<SettingCategory> categories = new();
    private SettingCategory? building;
    private int categoryIndex;
    private bool inOptions;
    private SettingCategory? subCategory;   // sub menu aberto na coluna da direita (null = as linhas da categoria)

    private static int Wrap(int index, int count, int delta) => ((index + delta) % count + count) % count;

    private string OnOff(bool value) => loc[value ? "value.on" : "value.off"];

    private void BeginCategory(string titleKey)
    {
        SettingCategory category = new() { TitleKey = titleKey };
        int index = categories.Count;

        category.Label.FontSize = 26;
        category.Host.Child = category.Label;
        category.Host.Padding = new Thickness(18, 8, 14, 8);
        category.Host.Margin = new Thickness(0, 0, 0, 3);
        category.Host.BorderThickness = new Thickness(4, 0, 0, 0);
        category.Host.Cursor = Cursors.Hand;
        category.Host.Background = new SolidColorBrush(Colors.Transparent);
        category.Host.BorderBrush = new SolidColorBrush(Colors.Transparent);
        category.Host.MouseLeftButtonUp += (_, _) =>
        {
            categoryIndex = index;
            inOptions = false;
            RenderCategory();
            RefreshSettings();
        };

        categories.Add(category);
        CategoryList.Children.Add(category.Host);
        building = category;
    }

    /// <summary>
    /// Começa um sub menu da última categoria (ex.: Aparência › Listas e seleção). A categoria ganha uma linha que o abre;
    /// as linhas adicionadas depois pertencem ao sub menu.
    /// </summary>
    private void BeginSub(string titleKey)
    {
        SettingCategory parent = categories[^1];
        SettingCategory child = new() { TitleKey = titleKey, Parent = parent };

        SettingRow entry = new() { LabelKey = titleKey, Value = () => config.SettingsGroupMarker ? "" : "›", Activate = () => OpenSub(child), IsSub = true };
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        entry.Label.FontSize = 20;
        entry.ValueText.FontSize = 20;
        entry.ValueText.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(entry.ValueText, 1);
        grid.Children.Add(entry.Label);
        grid.Children.Add(entry.ValueText);
        entry.Host.Child = grid;
        entry.Host.Padding = new Thickness(16, 8, 16, 8);
        entry.Host.BorderThickness = new Thickness(3, 0, 0, 0);
        entry.Host.Cursor = Cursors.Hand;
        entry.Host.Background = new SolidColorBrush(Colors.Transparent);
        entry.Host.BorderBrush = new SolidColorBrush(Colors.Transparent);

        int rowIdx = parent.Rows.Count;
        entry.Host.MouseLeftButtonUp += (_, _) =>
        {
            categoryIndex = categories.IndexOf(parent);
            subCategory = null;
            parent.Selected = rowIdx;
            inOptions = true;
            OpenSub(child);
            RefreshSettings();
        };
        entry.Host.MouseMove += (_, e) =>
        {
            if ((inOptions && parent.Selected == rowIdx) || !MouseNav.Hover(e)) return;
            parent.Selected = rowIdx;
            inOptions = true;
            RefreshSettings();
        };
        parent.Rows.Add(entry);
        building = child;
    }

    /// <summary>Reconstrói as configurações (ex.: ao mostrar/ocultar opções de desenvolvimento) mantendo a posição.</summary>
    private void RebuildSettingsKeepingPlace()
    {
        int ci = categoryIndex;
        int sel = categories[ci].Selected;
        BuildSettings();
        categoryIndex = Math.Min(ci, categories.Count - 1);
        inOptions = true;
        SettingCategory cat = categories[categoryIndex];
        cat.Selected = Math.Clamp(sel, 0, Math.Max(0, cat.Rows.Count - 1));
        RenderCategory();
        RefreshSettings();
    }

    private void OpenSub(SettingCategory child)
    {
        subCategory = child;
        RenderCategory();
    }

    /// <summary>Título de uma seção dentro da categoria (não selecionável).</summary>
    private void AddHeader(string labelKey)
    {
        SettingRow row = new() { LabelKey = labelKey, Value = () => "", IsHeader = true };
        row.Label.FontSize = 15;
        row.Label.FontWeight = FontWeights.SemiBold;
        row.Host.Child = row.Label;
        row.Host.Padding = new Thickness(16, 16, 16, 4);
        building!.Rows.Add(row);
    }

    private void AddRow(string labelKey, Func<string> value, Action<int>? change, Action? activate = null)
    {
        SettingCategory category = building!;
        SettingRow row = new() { LabelKey = labelKey, Value = value, Change = change, Activate = activate };

        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Label.FontSize = 20;
        row.ValueText.FontSize = 20;
        row.ValueText.HorizontalAlignment = HorizontalAlignment.Right;
        row.ValueText.Margin = new Thickness(24, 0, 0, 0);
        Grid.SetColumn(row.ValueText, 1);
        grid.Children.Add(row.Label);
        grid.Children.Add(row.ValueText);

        row.Host.Child = grid;
        row.Host.Padding = new Thickness(16, 6, 16, 6);
        row.Host.BorderThickness = new Thickness(3, 0, 0, 0);
        row.Host.Cursor = Cursors.Hand;
        row.Host.Background = new SolidColorBrush(Colors.Transparent);
        row.Host.BorderBrush = new SolidColorBrush(Colors.Transparent);

        int rowIdx = category.Rows.Count;
        row.Host.MouseLeftButtonUp += (_, _) =>
        {
            SettingCategory top = category.Parent ?? category;
            categoryIndex = categories.IndexOf(top);
            subCategory = category.Parent != null ? category : null;
            category.Selected = rowIdx;
            inOptions = true;
            if (row.Activate != null) row.Activate();
            else row.Change?.Invoke(1);
            RefreshSettings();
        };
        row.Host.MouseMove += (_, e) =>
        {
            if (row.IsHeader || (inOptions && category.Selected == rowIdx) || !MouseNav.Hover(e)) return;
            category.Selected = rowIdx;
            inOptions = true;
            RefreshSettings();
        };

        category.Rows.Add(row);
    }

    private void RenderCategory()
    {
        SettingsList.Children.Clear();
        if (categories.Count == 0) return;

        SettingCategory category = subCategory ?? categories[categoryIndex];
        foreach (SettingRow row in category.Rows) SettingsList.Children.Add(row.Host);

        // Começa numa opção (não num título) e no topo da lista
        if (category.Rows.Count > 0 && category.Rows[category.Selected].IsHeader) category.Selected = NextSelectable(category, category.Selected, 1);
        SmoothScroll.Reset(SettingsScroll);
    }

    /// <summary>A próxima linha que não é título, andando na direção dada (circular).</summary>
    private static int NextSelectable(SettingCategory category, int from, int direction)
    {
        int count = category.Rows.Count;
        int at = from;
        for (int i = 0; i < count; i++)
        {
            at = Wrap(at, count, direction);
            if (!category.Rows[at].IsHeader) return at;
        }
        return from;
    }

    // ---------------------------------------------------------------- auxiliares dos ajustes que têm "padrão do tema"

    private string ChoiceLabel(string prefix, string? value) => value == null ? loc["value.theme_default"] : loc[prefix + value];

    private static string? CycleChoice(string?[] options, string? current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[Wrap(at, options.Length, delta)];
    }

    private static string CycleOption(string[] options, string current, int delta)
    {
        int at = Math.Max(0, Array.IndexOf(options, current));
        return options[Wrap(at, options.Length, delta)];
    }

    private string BoolLabel(bool? value) => value == null ? loc["value.theme_default"] : OnOff(value.Value);

    private static bool? CycleBool(bool? current, int delta)
    {
        bool?[] options = { null, true, false };
        return options[Wrap(Math.Max(0, Array.IndexOf(options, current)), options.Length, delta)];
    }

    private static readonly string[] SplashDarkColors = { "#0A0A0E", "#000000", "#14141C", "#1A1030", "#0E1A14", "#1C0F0F", "#10202C", "#FFFFFF" };
    private static readonly string[] SplashTextColors = { "", "#FFFFFF", "#FFD27A", "#C9B8FF", "#9DE0C2", "#FF9DB5", "#111111" };
    private static readonly string[] SplashLineColors = { "", "#FFFFFF", "#FFD27A", "#C9B8FF", "#9DE0C2", "#FF9DB5", "#6FB6FF" };

    private string ScaleLabel(int? value, int themeDefault) =>
        value == null ? $"{themeDefault}% ({loc["value.theme_default"]})" : $"{value}%";

    private static int? StepScale(int? current, int themeDefault, int delta) =>
        Math.Clamp((current ?? themeDefault) + delta * 10, 50, 200);

    private string LanguageLabel()
    {
        if (config.Language == "auto") return loc["value.auto"] + " (" + Localizer.NativeName(loc.Language) + ")";
        return Localizer.NativeName(config.Language);
    }

    private string FontLabel(string value) => string.IsNullOrWhiteSpace(value) ? loc["value.theme_default"] : FontCatalog.DisplayName(value);

    private void CycleFont(int delta, string current, Action<string> assign)
    {
        List<string> options = FontCatalog.Available();
        int index = Math.Max(0, options.FindIndex(o => o.Equals(current, StringComparison.OrdinalIgnoreCase)));
        assign(options[Wrap(index, options.Count, delta)]);
    }

    // Cores escolhíveis para a linha atual da letra: "text" (do tema), "accent" (da capa) ou um hexadecimal
    private static readonly string[] HighlightChoices = { "text", "accent", "#FFD54F", "#FF6B8B", "#4FC3F7", "#81C784", "#FFB74D", "#B388FF" };

    private string HighlightLabel(string value) => value switch
    {
        "text" => loc["value.hl_text"],
        "accent" => loc["value.hl_accent"],
        "#FFD54F" => loc["value.hl_yellow"],
        "#FF6B8B" => loc["value.hl_pink"],
        "#4FC3F7" => loc["value.hl_cyan"],
        "#81C784" => loc["value.hl_green"],
        "#FFB74D" => loc["value.hl_orange"],
        "#B388FF" => loc["value.hl_purple"],
        _ => value,
    };

    /// <summary>A aparência da biblioteca mudou: recalcula o que as telas leem.</summary>
    private void RefreshLook()
    {
        screenTheme = MakeScreenTheme();
    }

    /// <summary>Tamanhos de fonte, margens e marcação de seleção vindos do tema (ou das configurações).</summary>
    private void ApplyScreensLook()
    {
        ScreensDef def = screenTheme.Def;
        SettingsTitle.FontSize = def.SettingsTitleSize;
        ControlsTitle.FontSize = def.SettingsTitleSize;

        RefreshSettings();
        RefreshControlsPage();
        CurrentPage()?.Restyle();
    }

    // ================================================================ montagem

    private void BuildSettings()
    {
        categories.Clear();
        CategoryList.Children.Clear();
        SettingsList.Children.Clear();
        categoryIndex = 0;
        inOptions = false;
        subCategory = null;

        BeginCategory("settings.cat.general");
        AddRow("settings.language", LanguageLabel, CycleLanguage);
        AddRow("settings.ui_capitalize", () => loc["value.cap_" + config.UiCapitalize], d =>
        {
            config.UiCapitalize = CycleOption(new[] { "off", "words", "second" }, config.UiCapitalize, d);
            Localizer.Capitalize = config.UiCapitalize;
            RefreshAll();
        });
        AddRow("settings.show_toasts", () => OnOff(config.ShowToasts), d => config.ShowToasts = !config.ShowToasts);
        AddRow("settings.favorite_hold_bans", () => OnOff(config.FavoriteHoldBans), d => config.FavoriteHoldBans = !config.FavoriteHoldBans);
        AddRow("settings.group_marker", () => OnOff(config.SettingsGroupMarker), d => config.SettingsGroupMarker = !config.SettingsGroupMarker);
        AddRow("settings.start_screen", () => loc["value.start_" + config.StartScreen], d =>
            config.StartScreen = config.StartScreen == "menu" ? "nowplaying" : "menu");
        AddRow("settings.window_mode",
            () => loc[isFullscreen ? "value.window_fullscreen" : "value.window_bordered"],
            d => SetFullscreen(!isFullscreen));
        AddRow("settings.remember_window", () => OnOff(config.RememberWindow), d => config.RememberWindow = !config.RememberWindow);
        AddRow("settings.minimize_tray", () => OnOff(config.MinimizeToTray), d =>
        {
            config.MinimizeToTray = !config.MinimizeToTray;
            if (config.MinimizeToTray) EnsureTray();
            else RemoveTrayIfUnneeded();
        });
        BeginSub("settings.sec.splash");
        AddRow("settings.show_splash", () => OnOff(config.ShowSplash), d => config.ShowSplash = !config.ShowSplash);
        AddRow("settings.exit_splash", () => OnOff(config.ExitSplash), d => config.ExitSplash = !config.ExitSplash);
        AddRow("settings.splash_title", () => string.IsNullOrWhiteSpace(config.SplashTitle) ? loc["value.theme_default"] : config.SplashTitle, null,
            () => ((IScreenHost)this).ShowTextEntry(loc["settings.splash_title"], config.SplashTitle, text => { config.SplashTitle = text.Trim(); RefreshSettings(); }));
        AddRow("settings.splash_goodbye", () => string.IsNullOrWhiteSpace(config.SplashGoodbye) ? loc["value.theme_default"] : config.SplashGoodbye, null,
            () => ((IScreenHost)this).ShowTextEntry(loc["settings.splash_goodbye"], config.SplashGoodbye, text => { config.SplashGoodbye = text.Trim(); RefreshSettings(); }));
        AddRow("settings.splash_background", () => loc["value.splashbg_" + config.SplashBackground], d =>
            config.SplashBackground = CycleOption(new[] { "color", "cover", "artist", "collage" }, config.SplashBackground, d));
        AddRow("settings.splash_dim", () => $"{(int)Math.Round(config.SplashImageDim * 100)}%", d =>
            config.SplashImageDim = Math.Round(Math.Clamp(config.SplashImageDim + d * 0.05, 0, 0.95), 2));
        AddRow("settings.splash_color", () => config.SplashColor, d =>
            config.SplashColor = CycleOption(SplashDarkColors, config.SplashColor, d),
            () => ((IScreenHost)this).ShowTextEntry(loc["settings.splash_color"], config.SplashColor, text =>
            {
                if (ParseColor(text) != null) config.SplashColor = text.Trim();
                RefreshSettings();
            }));
        AddRow("settings.splash_text_color", () => string.IsNullOrWhiteSpace(config.SplashTextColor) ? loc["value.theme_default"] : config.SplashTextColor, d =>
            config.SplashTextColor = CycleOption(SplashTextColors, config.SplashTextColor, d),
            () => ((IScreenHost)this).ShowTextEntry(loc["settings.splash_text_color"], config.SplashTextColor, text =>
            {
                if (text.Trim().Length == 0 || ParseColor(text) != null) config.SplashTextColor = text.Trim();
                RefreshSettings();
            }));
        AddRow("settings.splash_line_color", () => string.IsNullOrWhiteSpace(config.SplashLineColor) ? loc["value.theme_default"] : config.SplashLineColor, d =>
            config.SplashLineColor = CycleOption(SplashLineColors, config.SplashLineColor, d),
            () => ((IScreenHost)this).ShowTextEntry(loc["settings.splash_line_color"], config.SplashLineColor, text =>
            {
                if (text.Trim().Length == 0 || ParseColor(text) != null) config.SplashLineColor = text.Trim();
                RefreshSettings();
            }));
        AddRow("settings.splash_preview", () => "…", null, PreviewSplash);

        BeginCategory("settings.cat.appearance");

        BeginSub("settings.cat.theme");
        AddRow("settings.accent_album", () => OnOff(config.AccentFromAlbum), d =>
        {
            config.AccentFromAlbum = !config.AccentFromAlbum;
            UpdateAccent();
        });
        AddRow("settings.theme", () => T.Name, CycleTheme);
        AddRow("settings.icons",
            () => string.IsNullOrEmpty(config.IconPack) ? loc["value.theme_default"] : config.IconPack,
            CycleIcons);
        AddHeader("settings.sec.fonts");
        AddRow("settings.menu_font", () => FontLabel(config.MenuFont), d =>
        {
            CycleFont(d, config.MenuFont, value => config.MenuFont = value);
            ApplyFonts();
            RefreshAll();
        });
        AddRow("settings.lyrics_font", () => FontLabel(config.LyricsFont), d =>
        {
            CycleFont(d, config.LyricsFont, value => config.LyricsFont = value);
            ConfigureLyrics();
        });
        AddHeader("settings.sec.text");
        AddRow("settings.uppercase_menus", () => OnOff(config.UppercaseMenus), d =>
        {
            config.UppercaseMenus = !config.UppercaseMenus;
            CurrentPage()?.Restyle();
        });
        AddRow("settings.uppercase_tabs", () => OnOff(config.UppercaseTabs), d =>
        {
            config.UppercaseTabs = !config.UppercaseTabs;
            CurrentPage()?.Restyle();
        });

        BeginSub("settings.cat.background");
        AddRow("settings.background",
            () => config.BackgroundMode == null ? loc["value.theme_default"] : loc["bg." + config.BackgroundMode],
            CycleBackground);
        AddRow("settings.blur", () => (config.BlurRadius ?? T.Background.BlurRadius).ToString(), d =>
        {
            config.BlurRadius = Math.Clamp((config.BlurRadius ?? T.Background.BlurRadius) + d * 10, 0, 120);
            ApplyBackground();
        });
        AddRow("settings.dim", () => (config.DimBoost >= 0 ? "+" : "") + config.DimBoost.ToString("0.00", CultureInfo.InvariantCulture), d =>
        {
            config.DimBoost = Math.Round(Math.Clamp(config.DimBoost + d * 0.05, -0.4, 0.4), 2);
            ApplyBackground();
        });
        AddRow("settings.artist_rotate", () => config.ArtistRotateSeconds + " s", d =>
        {
            config.ArtistRotateSeconds = Math.Clamp(config.ArtistRotateSeconds + d * 5, 5, 120);
            artistTimer.Interval = TimeSpan.FromSeconds(config.ArtistRotateSeconds);
        });
        AddRow("settings.screen_dim", () => $"{(int)Math.Round(EffectiveScreenDim * 100)}%" + (config.ScreenDim == null ? " (" + loc["value.theme_default"] + ")" : ""), d =>
        {
            config.ScreenDim = Math.Round(Math.Clamp(EffectiveScreenDim + d * 0.05, 0, 0.95), 2);
            if (page != ScreenId.NowPlaying)
                ScreenDim.BeginAnimation(OpacityProperty, new DoubleAnimation(EffectiveScreenDim, TimeSpan.FromMilliseconds(180)));
        });

        BeginSub("settings.sub.lists");
        AddRow("settings.highlight_style", () => loc["value.hl_" + (config.HighlightStyle ?? "theme")], d =>
        {
            string?[] styles = new string?[] { null }.Concat(SelectionMark.Names).ToArray();   // null = o do tema
            config.HighlightStyle = CycleChoice(styles, config.HighlightStyle, d);
            ((IScreenHost)this).RefreshStyle();
        });
        AddRow("settings.tab_style", () => ChoiceLabel("value.tab_", config.TabStyle), d =>
        {
            config.TabStyle = CycleChoice(new string?[] { null, "underline", "pill", "plain" }, config.TabStyle, d);
            CurrentPage()?.Restyle();
        });
        AddRow("settings.edge_fade", () => OnOff(config.EdgeFade ?? T.Ui.EdgeFade) + (config.EdgeFade == null ? " (" + loc["value.theme_default"] + ")" : ""), d =>
        {
            config.EdgeFade = !(config.EdgeFade ?? T.Ui.EdgeFade);
            ApplyEdgeFade();
        });
        AddRow("settings.edge_fade_size", () => $"{config.EdgeFadeSize ?? T.Ui.EdgeFadeSize} px", d =>
        {
            config.EdgeFadeSize = Math.Clamp((config.EdgeFadeSize ?? T.Ui.EdgeFadeSize) + d * 10, 10, 160);
            ApplyEdgeFade();
        });

        BeginSub("settings.sub.effects");
        AddRow("settings.sparkles", () => loc["value.sparkle_" + (config.Sparkles == null ? "theme" : config.Sparkles == true ? "on" : "off")], d =>
        {
            config.Sparkles = config.Sparkles == null ? true : config.Sparkles == true ? false : null;
            ApplyEffects();
        });
        AddRow("settings.sparkle_style", () => config.SparkleStyle == null ? loc["value.theme_default"] : loc["value.sparkle_style_" + config.SparkleStyle], d =>
        {
            config.SparkleStyle = CycleChoice(new string?[] { null, "sparkle", "bokeh", "stars", "dust" }, config.SparkleStyle, d);
            ApplyEffects();
        });
        AddRow("settings.transition", () => ChoiceLabel("value.transition_", config.Transition), d =>
            config.Transition = CycleChoice(new string?[] { null, "slide", "rise", "fade", "none" }, config.Transition, d));
        AddRow("settings.transition_ms",
            () => $"{config.TransitionMs ?? T.Ui.TransitionMs} ms" + (config.TransitionMs == null ? " (" + loc["value.theme_default"] + ")" : ""),
            d => config.TransitionMs = Math.Clamp((config.TransitionMs ?? T.Ui.TransitionMs) + d * 40, 0, 1000));

        BeginSub("settings.cat.nowplaying");
        AddRow("settings.cover_radius",
            () => config.CoverRadius?.ToString() ?? loc["value.theme_default"],
            d =>
            {
                int current = config.CoverRadius ?? (int)T.Glass.CornerRadius;
                config.CoverRadius = Math.Clamp(current + d * 4, 0, 60);
                ApplyCover();
            });
        AddRow("settings.round_bars",
            () => config.RoundBars == null ? loc["value.theme_default"] : OnOff(config.RoundBars.Value),
            d =>
            {
                bool?[] options = { null, true, false };
                int current = Array.IndexOf(options, config.RoundBars);
                config.RoundBars = options[Wrap(Math.Max(current, 0), options.Length, d)];
                ApplyBars();
            });
        AddRow("settings.rating_mode",
            () => loc[config.RatingMode == "popup" ? "value.rating_popup" : "value.rating_inline"],
            d =>
            {
                config.RatingMode = config.RatingMode == "popup" ? "inline" : "popup";
                UpdateLyricsVisibility();
            });
        AddRow("settings.volume", () => OnOff(config.ShowVolume), d =>
        {
            config.ShowVolume = !config.ShowVolume;
            UpdateLyricsVisibility();
        });
        AddRow("settings.volume_smooth", () => OnOff(config.VolumeSmooth), d => config.VolumeSmooth = !config.VolumeSmooth);
        AddRow("settings.open_np_on_play", () => OnOff(config.OpenNowPlayingOnPlay), d =>
            config.OpenNowPlayingOnPlay = !config.OpenNowPlayingOnPlay);

        BeginSub("settings.cat.mainmenu");
        AddRow("settings.menu_align", () => ChoiceLabel("library.align.", config.MenuAlign), d =>
        {
            config.MenuAlign = CycleChoice(new string?[] { null, "left", "center", "right" }, config.MenuAlign, d);
            CurrentPage()?.Restyle();
        });
        AddRow("settings.menu_title", () => loc["value.title_" + config.MenuTitle], d =>
        {
            config.MenuTitle = CycleOption(new[] { "htpc", "music", "musicbee", "hidden" }, config.MenuTitle, d);
            CurrentPage()?.Restyle();
        });
        AddRow("settings.menu_show_search", () => OnOff(config.MenuShowSearch), d =>
        {
            config.MenuShowSearch = !config.MenuShowSearch;
            CurrentPage()?.Restyle();
        });
        AddRow("settings.menu_show_queue", () => OnOff(config.MenuShowQueue), d =>
        {
            config.MenuShowQueue = !config.MenuShowQueue;
            CurrentPage()?.Restyle();
        });
        AddRow("settings.menu_hold_mini", () => OnOff(config.MenuHoldForMini), d => config.MenuHoldForMini = !config.MenuHoldForMini);
        AddRow("settings.menu_background", () => loc["value.menubg_" + config.MenuBackground], d =>
            config.MenuBackground = CycleOption(new[] { "default", "artists", "collage" }, config.MenuBackground, d));

        BeginSub("settings.cat.library");
        AddHeader("settings.sec.lists");
        AddRow("settings.lib_artists_view", () => ChoiceLabel("library.mode.", config.ArtistsView), d =>
        {
            config.ArtistsView = CycleChoice(new string?[] { null, "grid", "list" }, config.ArtistsView, d);
            RefreshLook();
        });
        AddRow("settings.lib_artists_size", () => ScaleLabel(config.ArtistsScale, T.Screens.Library.ArtistsScale), d =>
        {
            config.ArtistsScale = StepScale(config.ArtistsScale, T.Screens.Library.ArtistsScale, d);
            RefreshLook();
        });
        AddRow("settings.lib_albums_view", () => ChoiceLabel("library.mode.", config.AlbumsView), d =>
        {
            config.AlbumsView = CycleChoice(new string?[] { null, "grid", "list" }, config.AlbumsView, d);
            RefreshLook();
        });
        AddRow("settings.lib_albums_size", () => ScaleLabel(config.AlbumsScale, T.Screens.Library.AlbumsScale), d =>
        {
            config.AlbumsScale = StepScale(config.AlbumsScale, T.Screens.Library.AlbumsScale, d);
            RefreshLook();
        });
        AddRow("settings.lib_favorites_tab", () => OnOff(config.FavoritesTab), d =>
        {
            config.FavoritesTab = !config.FavoritesTab;
            RefreshLook();
        });
        AddRow("settings.heart_color", () => loc["value.heart_" + config.HeartColor], d =>
            config.HeartColor = CycleOption(new[] { "theme", "album", "white" }, config.HeartColor, d));
        AddRow("settings.lib_album_filter", () => loc["value.albumfilter_" + config.AlbumFilter], d =>
            config.AlbumFilter = CycleOption(new[] { "all", "favorites", "rated" }, config.AlbumFilter, d));
        AddRow("settings.lib_tracks_view", () => ChoiceLabel("library.mode.", config.TracksView), d =>
        {
            config.TracksView = CycleChoice(new string?[] { null, "list", "compact" }, config.TracksView, d);
            RefreshLook();
        });
        AddRow("settings.lib_tracks_size", () => ScaleLabel(config.TracksScale, T.Screens.Library.TracksScale), d =>
        {
            config.TracksScale = StepScale(config.TracksScale, T.Screens.Library.TracksScale, d);
            RefreshLook();
        });
        AddRow("settings.lib_tracks_covers", () => BoolLabel(config.TracksCovers), d =>
        {
            config.TracksCovers = CycleBool(config.TracksCovers, d);
            RefreshLook();
        });
        AddRow("settings.lib_album_tracks_size", () => ScaleLabel(config.AlbumTracksScale, T.Screens.Library.AlbumTracksScale), d =>
        {
            config.AlbumTracksScale = StepScale(config.AlbumTracksScale, T.Screens.Library.AlbumTracksScale, d);
            RefreshLook();
        });
        AddHeader("settings.sec.album_info");
        AddRow("settings.album_caption", () => ChoiceLabel("library.caption.", config.AlbumCaption), d =>
        {
            config.AlbumCaption = CycleChoice(new string?[] { null, "below", "overlay" }, config.AlbumCaption, d);
            RefreshLook();
        });
        AddRow("settings.album_caption_bg", () => ChoiceLabel("library.captionbg.", config.AlbumCaptionBackground), d =>
        {
            config.AlbumCaptionBackground = CycleChoice(new string?[] { null, "color", "dark", "none" }, config.AlbumCaptionBackground, d);
            RefreshLook();
        });
        AddRow("settings.album_caption_align", () => ChoiceLabel("library.align.", config.AlbumCaptionAlign), d =>
        {
            config.AlbumCaptionAlign = CycleChoice(new string?[] { null, "left", "center" }, config.AlbumCaptionAlign, d);
            RefreshLook();
        });
        AddRow("settings.album_show_artist", () => BoolLabel(config.AlbumShowArtist), d =>
        {
            config.AlbumShowArtist = CycleBool(config.AlbumShowArtist, d);
            RefreshLook();
        });
        AddRow("settings.album_show_meta", () => BoolLabel(config.AlbumShowMeta), d =>
        {
            config.AlbumShowMeta = CycleBool(config.AlbumShowMeta, d);
            RefreshLook();
        });
        AddHeader("settings.sec.look");
        AddRow("settings.library_radius", () => config.LibraryCoverRadius?.ToString() ?? $"{T.Screens.Library.CoverRadius} ({loc["value.theme_default"]})", d =>
        {
            int current = config.LibraryCoverRadius ?? T.Screens.Library.CoverRadius;
            config.LibraryCoverRadius = Math.Clamp(current + d * 2, 0, 40);
            RefreshLook();
        });
        AddRow("settings.album_track_covers", () => BoolLabel(config.AlbumTrackCovers), d =>
        {
            config.AlbumTrackCovers = CycleBool(config.AlbumTrackCovers, d);
            RefreshLook();
        });
        AddHeader("settings.sec.pages");
        AddRow("settings.artist_page_bg", () => loc["value.artistbg_" + config.ArtistPageBackground], d =>
            config.ArtistPageBackground = CycleOption(new[] { "photo", "off" }, config.ArtistPageBackground, d));
        AddRow("settings.album_page_bg", () => loc["value.albumbg_" + config.AlbumPageBackground], d =>
            config.AlbumPageBackground = CycleOption(new[] { "cover", "colors", "off" }, config.AlbumPageBackground, d));
        AddRow("settings.remember_tabs", () => OnOff(config.RememberTabSelection), d =>
            config.RememberTabSelection = !config.RememberTabSelection);

        BeginSub("settings.cat.artist");
        AddRow("settings.artist_shape", () => loc["value.shape_" + config.ArtistShape], d =>
        {
            string[] shapes = { "circle", "squircle", "rounded" };
            config.ArtistShape = shapes[Wrap(Math.Max(Array.IndexOf(shapes, config.ArtistShape), 0), shapes.Length, d)];
            screenTheme = MakeScreenTheme();
            CurrentPage()?.Restyle();
            bioPicture?.SetShape(screenTheme.ArtistShape);
        });
        AddRow("settings.bio_background", () => $"{(int)Math.Round(config.BioBackground * 100)}%", d =>
        {
            config.BioBackground = Math.Round(Math.Clamp(config.BioBackground + d * 0.1, 0, 0.95), 2);
            ApplyBioPanel();
        });
        AddRow("settings.show_bio_source", () => OnOff(config.ShowBioSource), d => config.ShowBioSource = !config.ShowBioSource);

        BeginSub("settings.cat.lyrics");
        AddHeader("settings.sec.style");
        AddRow("settings.lyrics_style", () => loc["lyrics." + config.LyricsStyle], d =>
        {
            config.LyricsStyle = config.LyricsStyle == "scroll" ? "focus" : "scroll";
            ConfigureLyrics();
        });
        AddRow("settings.lyrics_size", () => config.LyricsScale.ToString("0.00", CultureInfo.InvariantCulture) + "x", d =>
        {
            config.LyricsScale = Math.Round(Math.Clamp(config.LyricsScale + d * 0.05, 0.4, 1.8), 2);
            ConfigureLyrics();
        });
        AddRow("settings.lyrics_align", () => loc["value.align_" + config.LyricsAlign], d =>
        {
            config.LyricsAlign = CycleOption(new[] { "theme", "left", "center", "right" }, config.LyricsAlign, d);
            ConfigureLyrics();
        });
        AddRow("settings.lyrics_italic", () => OnOff(config.LyricsItalic), d =>
        {
            config.LyricsItalic = !config.LyricsItalic;
            ConfigureLyrics();
        });
        AddRow("settings.lyrics_bold", () => OnOff(config.LyricsBoldCurrent), d =>
        {
            config.LyricsBoldCurrent = !config.LyricsBoldCurrent;
            ConfigureLyrics();
        });
        AddHeader("settings.sec.colors");
        AddRow("settings.lyrics_highlight", () => HighlightLabel(config.LyricsHighlight), d =>
        {
            config.LyricsHighlight = CycleOption(HighlightChoices, config.LyricsHighlight, d);
            ConfigureLyrics();
        });
        AddRow("settings.lyrics_unfocused", () => $"{(int)Math.Round(config.LyricsUnfocusedOpacity * 100)}%", d =>
        {
            config.LyricsUnfocusedOpacity = Math.Round(Math.Clamp(config.LyricsUnfocusedOpacity + d * 0.05, 0.1, 1.0), 2);
            ConfigureLyrics();
        });
        AddHeader("settings.sec.timing");
        AddRow("settings.lyrics_offset", () => config.LyricsOffsetMs + " ms", d =>
        {
            config.LyricsOffsetMs = Math.Clamp(config.LyricsOffsetMs + d * 100, -5000, 5000);
        });
        AddRow("settings.lyrics_extras", () => OnOff(config.LyricsHidesExtras), d =>
        {
            config.LyricsHidesExtras = !config.LyricsHidesExtras;
            UpdateLyricsVisibility();
        });

        AddHeader("settings.sec.sync");
        AddRow("settings.sync_offset", () => $"{config.LyricsSyncOffsetMs} ms", d =>
            config.LyricsSyncOffsetMs = Math.Clamp(config.LyricsSyncOffsetMs + d * 20, 0, 1000));
        AddRow("settings.sync_now", () => "…", null, () => ((IScreenHost)this).SyncLyrics());
        AddRow("settings.edit_synced", () => "…", null, () => ((IScreenHost)this).EditSyncedLyrics());
        AddRow("settings.resync_now", () => "…", null, () => ((IScreenHost)this).ResyncLyrics());

        BeginSub("settings.sub.romanize");
        AddRow("settings.romanize_enabled", () => OnOff(config.RomanizeEnabled), d =>
        {
            config.RomanizeEnabled = !config.RomanizeEnabled;
            ApplyRomanization();
        });
        AddRow("settings.romanize_online", () => OnOff(config.RomanizeOnline), d =>
        {
            config.RomanizeOnline = !config.RomanizeOnline;
            ApplyRomanization();
        });
        AddRow("settings.romanize_style", () => loc["value.rom_" + config.RomanizeStyle], d =>
        {
            config.RomanizeStyle = config.RomanizeStyle == "dot" ? "paren" : "dot";
            ApplyRomanization();
        });
        AddHeader("settings.sec.romanize_where");
        AddRow("settings.romanize_nowplaying", () => OnOff(config.RomanizeNowPlaying), d =>
        {
            config.RomanizeNowPlaying = !config.RomanizeNowPlaying;
            ApplyRomanization();
        });
        AddRow("settings.romanize_artists", () => OnOff(config.RomanizeArtists), d =>
        {
            config.RomanizeArtists = !config.RomanizeArtists;
            ApplyRomanization();
        });
        AddRow("settings.romanize_albums", () => OnOff(config.RomanizeAlbums), d =>
        {
            config.RomanizeAlbums = !config.RomanizeAlbums;
            ApplyRomanization();
        });
        AddRow("settings.romanize_tracks", () => OnOff(config.RomanizeTracks), d =>
        {
            config.RomanizeTracks = !config.RomanizeTracks;
            ApplyRomanization();
        });
        AddRow("settings.romanize_queue", () => OnOff(config.RomanizeQueue), d =>
        {
            config.RomanizeQueue = !config.RomanizeQueue;
            ApplyRomanization();
        });
        AddRow("settings.romanize_edits", () => romanizer.CustomCount.ToString(), null, () =>
        {
            if (romanizer.CustomCount == 0)
            {
                ShowToast(loc["roman.no_edits"]);
                return;
            }
            romanizer.ClearCustom();
            ShowToast(loc["roman.edits_cleared"]);
        });
        AddRow("settings.romanize_clear", () => "…", null, () =>
        {
            romanizer.ClearCache();
            ShowToast(loc["toast.romanize_cleared"]);
        });
        BeginSub("settings.cat.visualizer");
        AddRow("settings.spectrum_placement", () => loc["value.spec_" + config.SpectrumPlacement], d =>
        {
            config.SpectrumPlacement = CycleOption(new[] { "off", "bottom", "middle", "top", "background" }, config.SpectrumPlacement, d);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_style", () => loc["value.spec_style_" + config.SpectrumStyle], d =>
        {
            config.SpectrumStyle = CycleOption(new[] { "bars", "mirror", "circle", "line", "thinline", "dots", "blocks" }, config.SpectrumStyle, d);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_colors", () => loc["value.spec_color_" + config.SpectrumColors], d =>
        {
            config.SpectrumColors = CycleOption(new[] { "accent", "gradient", "white", "rainbow" }, config.SpectrumColors, d);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_opacity", () => $"{(int)Math.Round(config.SpectrumOpacity * 100)}%", d =>
        {
            config.SpectrumOpacity = Math.Round(Math.Clamp(config.SpectrumOpacity + d * 0.05, 0.1, 1.0), 2);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_bands", () => config.SpectrumBands.ToString(), d =>
        {
            config.SpectrumBands = Math.Clamp(config.SpectrumBands + d * (config.SpectrumBands >= 96 ? 16 : 8), 16, 256);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_height", () => config.SpectrumHeight + " px", d =>
        {
            config.SpectrumHeight = Math.Clamp(config.SpectrumHeight + d * 20, 80, 700);
            ApplySpectrum();
        });
        AddRow("settings.spectrum_menu", () => OnOff(config.SpectrumOnMenu), d =>
        {
            config.SpectrumOnMenu = !config.SpectrumOnMenu;
            ApplySpectrum();
        });

        BeginSub("settings.sub.buttons");
        AddRow("settings.show_hints", () => OnOff(config.ShowHints), d =>
        {
            config.ShowHints = !config.ShowHints;
            RefreshHints();
        });
        AddRow("settings.button_style",
            () => loc[config.ButtonStyle == "playstation" ? "value.style_playstation" : "value.style_xbox"],
            d =>
            {
                config.ButtonStyle = config.ButtonStyle == "xbox" ? "playstation" : "xbox";
                RefreshHints();
                RefreshControlsPage();
                CurrentPage()?.Restyle();
            });
        AddRow("settings.button_colors",
            () => loc[config.ButtonColors == "mono" ? "value.glyph_mono" : "value.glyph_color"],
            d =>
            {
                config.ButtonColors = config.ButtonColors == "mono" ? "color" : "mono";
                ButtonGlyph.Monochrome = config.ButtonColors == "mono";
                RefreshHints();
                RefreshControlsPage();
                CurrentPage()?.Restyle();
            });
        AddRow("settings.glyph_size", () => $"{(int)Math.Round(config.GlyphScale * 100)}%", d =>
        {
            config.GlyphScale = Math.Round(Math.Clamp(config.GlyphScale + d * 0.05, 0.6, 1.4), 2);
            RefreshHints();
            RefreshControlsPage();
            CurrentPage()?.Restyle();
        });
        AddRow("settings.hint_position", () => ChoiceLabel("library.align.", config.HintPosition), d =>
        {
            config.HintPosition = CycleChoice(new string?[] { null, "left", "center", "right" }, config.HintPosition, d);
            ApplyHintBar();
        });

        BeginCategory("settings.cat.sound");
        AddRow("settings.sound_enabled", () => OnOff(config.SoundEnabled), d =>
        {
            config.SoundEnabled = !config.SoundEnabled;
            ApplySoundConfig();
            sound.Play(UiSound.Toggle);
        });
        AddRow("settings.sound_volume", () => $"{(int)Math.Round(config.SoundVolume * 100)}%", d =>
        {
            config.SoundVolume = Math.Round(Math.Clamp(config.SoundVolume + d * 0.05, 0, 1), 2);
            ApplySoundConfig();
            sound.Play(UiSound.Select);
        });
        AddRow("settings.sound_pack", () => config.SoundPack ?? loc["value.theme_default"] + " (" + T.Ui.SoundPack + ")", d =>
        {
            string?[] packs = new string?[] { null }.Concat(SoundService.PackNames()).ToArray();
            config.SoundPack = CycleChoice(packs, config.SoundPack, d);
            ApplySoundConfig();
            sound.Play(UiSound.Select);
        });
        AddRow("settings.sound_move", () => OnOff(config.SoundMove), d =>
        {
            config.SoundMove = !config.SoundMove;
            ApplySoundConfig();
        });
        AddRow("settings.sound_startup", () => OnOff(config.SoundStartup), d => config.SoundStartup = !config.SoundStartup);
        AddRow("settings.sound_test", () => "…", null, () =>
        {
            foreach ((UiSound item, int delay) in new[] { (UiSound.Open, 0), (UiSound.Select, 450), (UiSound.Success, 900), (UiSound.Error, 1500) })
            {
                DispatcherTimer once = new() { Interval = TimeSpan.FromMilliseconds(Math.Max(1, delay)) };
                once.Tick += (_, _) => { once.Stop(); sound.Play(item); };
                once.Start();
            }
        });
        AddRow("settings.sound_folder", () => "…", null, () =>
        {
            Directory.CreateDirectory(SoundService.UserDir);
            OpenFolder(SoundService.UserDir);
        });

        BeginCategory("settings.cat.libsearch");
        BeginSub("settings.sec.navigation");
        AddRow("settings.back_to_library", () => OnOff(config.BackToLibrary), d => config.BackToLibrary = !config.BackToLibrary);
        AddRow("settings.rate_popup_mode", () => loc["value.ratemode_" + config.RatePopupMode], d =>
            config.RatePopupMode = CycleOption(new[] { "track", "album", "both" }, config.RatePopupMode, d));
        AddRow("settings.rate_popup_favorite", () => OnOff(config.RatePopupFavorite), d => config.RatePopupFavorite = !config.RatePopupFavorite);
        AddRow("settings.search_live", () => OnOff(config.SearchLive), d => config.SearchLive = !config.SearchLive);
        BeginSub("settings.sub.np_controls");
        AddRow("settings.lyrics_default_on", () => OnOff(config.LyricsDefaultOn), d => config.LyricsDefaultOn = !config.LyricsDefaultOn);
        AddRow("settings.bio_favorite_button", () => OnOff(config.BioFavoriteButton), d => config.BioFavoriteButton = !config.BioFavoriteButton);
        AddRow("settings.bio_gallery", () => OnOff(config.BioGallery), d => config.BioGallery = !config.BioGallery);
        AddRow("settings.queue_tech_info", () => OnOff(config.QueueTechInfo), d => config.QueueTechInfo = !config.QueueTechInfo);
        BeginSub("settings.sec.menus");
        AddRow("settings.menu_opacity", () => $"{(int)Math.Round(config.MenuCardOpacity * 100)}%", d =>
            config.MenuCardOpacity = Math.Round(Math.Clamp(config.MenuCardOpacity + d * 0.05, 0.2, 1.0), 2));
        AddRow("settings.menu_blur", () => loc["value.blur_" + config.MenuBlur], d =>
            config.MenuBlur = CycleOption(new[] { "off", "screen", "card" }, config.MenuBlur, d));
        AddRow("settings.menu_flatten", () => OnOff(config.MenuFlattenSingle), d => config.MenuFlattenSingle = !config.MenuFlattenSingle);
        AddRow("settings.menu_header", () => loc["value.header_" + config.MenuHeader], d =>
            config.MenuHeader = CycleOption(new[] { "item", "kind", "off" }, config.MenuHeader, d));
        AddRow("settings.menu_header_options_word", () => OnOff(config.MenuHeaderOptionsWord), d => config.MenuHeaderOptionsWord = !config.MenuHeaderOptionsWord);
        AddRow("settings.menu_header_uppercase", () => OnOff(config.MenuHeaderUppercase), d => config.MenuHeaderUppercase = !config.MenuHeaderUppercase);
        AddRow("settings.menu_group_ratings", () => OnOff(config.MenuGroupRatings), d => config.MenuGroupRatings = !config.MenuGroupRatings);
        AddRow("settings.menu_scroll", () => OnOff(config.MenuScroll), d => config.MenuScroll = !config.MenuScroll);
        AddRow("settings.menu_max_rows", () => config.MenuMaxRows.ToString(), d =>
            config.MenuMaxRows = Math.Clamp(config.MenuMaxRows + d, 5, 16));
        BeginSub("settings.sec.keyboard");
        AddRow("settings.keyboard_layout", () => loc["value.kblayout_" + config.KeyboardLayout], d =>
            config.KeyboardLayout = CycleOption(new[] { "center", "bottom" }, config.KeyboardLayout, d));
        AddRow("settings.keyboard_height", () => config.KeyboardKeyHeight + " px", d =>
            config.KeyboardKeyHeight = Math.Clamp(config.KeyboardKeyHeight + d * 2, 28, 64));
        AddRow("settings.keyboard_key_bg", () => OnOff(config.KeyboardKeyBg), d => config.KeyboardKeyBg = !config.KeyboardKeyBg);
        AddRow("settings.keyboard_blur", () => loc["value.blur_" + config.KeyboardBlur], d =>
            config.KeyboardBlur = CycleOption(new[] { "off", "screen", "card" }, config.KeyboardBlur, d));
        AddRow("settings.keyboard_capitalize", () => loc["value.cap_" + config.KeyboardCapitalize], d =>
            config.KeyboardCapitalize = CycleOption(new[] { "off", "words", "second" }, config.KeyboardCapitalize, d));
        AddRow("settings.keyboard_top_fade", () => OnOff(config.KeyboardTopFade), d => config.KeyboardTopFade = !config.KeyboardTopFade);
        AddRow("settings.keyboard_opacity", () => $"{(int)Math.Round(config.KeyboardOpacity * 100)}%", d =>
            config.KeyboardOpacity = Math.Round(Math.Clamp(config.KeyboardOpacity + d * 0.05, 0.3, 1.0), 2));
        AddRow("settings.keyboard_dim", () => $"{(int)Math.Round(config.KeyboardDim * 100)}%", d =>
            config.KeyboardDim = Math.Round(Math.Clamp(config.KeyboardDim + d * 0.05, 0, 0.95), 2));
        BeginSub("settings.sec.queue");
        AddRow("settings.queue_add_mode", () => loc["value.queue_" + config.QueueAddMode], d =>
        {
            string[] modes = { "ask", "next", "last" };
            config.QueueAddMode = modes[Wrap(Math.Max(Array.IndexOf(modes, config.QueueAddMode), 0), modes.Length, d)];
        });
        AddRow("settings.queue_keep_previous", () => OnOff(config.QueueJumpKeepsPrevious), d => config.QueueJumpKeepsPrevious = !config.QueueJumpKeepsPrevious);
        AddRow("settings.track_play_mode", () => loc["value.playmode_" + config.TrackPlayMode], d =>
            config.TrackPlayMode = config.TrackPlayMode == "only_track" ? "from_here" : "only_track");

        AddRow("settings.confirm_tag_save", () => OnOff(config.ConfirmTagSave), d => config.ConfirmTagSave = !config.ConfirmTagSave);
        AddRow("settings.reload_library", () => "…", null, () =>
        {
            ((IScreenHost)this).ReloadLibrary();
            ShowToast(loc["toast.library_reloading"]);
        });


        BeginCategory("settings.cat.controls");
        AddRow("settings.controls", () => "…", null, () => Navigate(ScreenId.Controls));

        AddRow("settings.controller_mode", () => loc["value.ctl_" + config.ControllerMode], d =>
        {
            string[] modes = { "auto", "xinput", "directinput" };
            config.ControllerMode = modes[Wrap(Math.Max(0, Array.IndexOf(modes, config.ControllerMode)), modes.Length, d)];
            gamepad.Mode = config.ControllerMode;
        });

        AddHeader("settings.mouse_header");
        AddRow("settings.mouse_hover", () => OnOff(config.MouseHoverSelect), d => { config.MouseHoverSelect = !config.MouseHoverSelect; ApplyMouseOptions(); });
        AddRow("settings.mouse_nav_button", () => OnOff(config.MouseNavButton), d => { config.MouseNavButton = !config.MouseNavButton; ApplyMouseOptions(); });
        AddRow("settings.mouse_hide_idle", () => OnOff(config.MouseHideIdle), d => { config.MouseHideIdle = !config.MouseHideIdle; ApplyMouseOptions(); });

        BeginCategory("settings.cat.mini");
        AddRow("settings.mini_open", () => "…", null, () => ShowMini());
        string? miniGroup = null;
        foreach (MiniSetting setting in ((IScreenHost)this).MiniSettings)
        {
            if (setting.Group != miniGroup)
            {
                miniGroup = setting.Group;
                AddHeader("settings.mini_tab_" + miniGroup);
            }
            AddRow(setting.LabelKey, setting.Value, setting.Change, setting.Activate);
        }

        BeginCategory("settings.cat.musicbee");
        AddRow("settings.plugin_version", () =>
        {
            if (!connected) return loc["value.off"];
            if (pluginVersion == null) return loc["plugin.unknown"];
            return Version.TryParse(pluginVersion, out Version? v) && v >= MinPluginVersion ? pluginVersion : pluginVersion + "  ⚠ " + loc["plugin.update"];
        }, null);
        AddRow("settings.musicbee_launch", () => OnOff(config.LaunchMusicBee), d => config.LaunchMusicBee = !config.LaunchMusicBee);
        AddRow("settings.musicbee_mode", () => loc["value.launch_" + config.LaunchMode], d =>
        {
            string[] modes = { "minimized", "hidden", "normal" };
            config.LaunchMode = modes[Wrap(Math.Max(Array.IndexOf(modes, config.LaunchMode), 0), modes.Length, d)];
        });
        AddRow("settings.musicbee_path",
            () => string.IsNullOrWhiteSpace(config.MusicBeePath) ? loc["value.not_set"] : Path.GetFileName(Path.GetDirectoryName(config.MusicBeePath)) + "\\MusicBee.exe",
            null,
            () => BrowseForMusicBee(explain: false));
        AddRow("settings.keep_focus", () => OnOff(config.KeepFocusAfterLaunch), d => config.KeepFocusAfterLaunch = !config.KeepFocusAfterLaunch);
        AddRow("settings.close_musicbee", () => OnOff(config.CloseMusicBeeOnExit), d => config.CloseMusicBeeOnExit = !config.CloseMusicBeeOnExit);

        BeginCategory("settings.cat.addons");
        AddRow("settings.addons_themes", () => AddonCount(AddonKind.Theme).ToString(), null, () => OpenAddonList(AddonKind.Theme));
        AddRow("settings.addons_sounds", () => AddonCount(AddonKind.Sound).ToString(), null, () => OpenAddonList(AddonKind.Sound));
        AddRow("settings.addons_icons", () => AddonCount(AddonKind.Icons).ToString(), null, () => OpenAddonList(AddonKind.Icons));
        AddRow("settings.addons_plugins", () => AddonCount(AddonKind.Plugin).ToString(), null, () => OpenAddonList(AddonKind.Plugin));
        AddHeader("settings.addons_install");
        AddRow("settings.addons_install_file", () => "…", null, InstallFromFile);
        AddRow("settings.addons_install_folder", () => "…", null, InstallFromFolder);
        AddRow("settings.addons_open_folder", () => "…", null, OpenAddonsFolder);
        AddHeader("settings.video_header");
        AddRow("settings.video_button", () => OnOff(config.NowPlayingVideoButton), d =>
        {
            config.NowPlayingVideoButton = !config.NowPlayingVideoButton;
            ApplyTheme();
            RefreshAll();
        });
        AddRow("settings.video_short_titles", () => loc[config.PluginShortTitles ? "value.titles_short" : "value.titles_original"], d =>
        {
            config.PluginShortTitles = !config.PluginShortTitles;
            ApplyPluginOptions();
        });
        AddRow("settings.video_search",
            () => string.IsNullOrWhiteSpace(config.VideoSearchQuery) ? loc["value.theme_default"] + ": " + PluginService.DefaultVideoQuery : config.VideoSearchQuery!,
            null,
            () =>
            {
                ActiveEntry.Show(loc["settings.video_search_title"], config.VideoSearchQuery ?? PluginService.DefaultVideoQuery, text =>
                {
                    text = text.Trim();
                    config.VideoSearchQuery = text.Length == 0 || text == PluginService.DefaultVideoQuery ? null : text;
                    ApplyPluginOptions();
                    RefreshSettings();
                }, null, null);
                RefreshHints();
            });
        AddRow("settings.video_pause_music", () => OnOff(config.VideoPausesMusic), d => config.VideoPausesMusic = !config.VideoPausesMusic);
        AddRow("settings.addons_reload", () => "…", null, () => { PluginService.Reload(); ShowToast(loc.Format("addons.reloaded", PluginService.All.Count)); });

        BeginCategory("settings.cat.advanced");
        AddRow("settings.show_dev", () => OnOff(config.ShowDevSettings), d =>
        {
            config.ShowDevSettings = !config.ShowDevSettings;
            RebuildSettingsKeepingPlace();
        });
        AddRow("settings.open_themes", () => "…", null, () => OpenFolder(ThemeService.UserThemesDir));
        AddRow("settings.open_fonts", () => "…", null, () =>
        {
            OpenFolder(FontCatalog.UserFontsDir);
            FontCatalog.Refresh();
        });
        AddRow("settings.clear_cache", () => "…", null, () =>
        {
            covers.Clear();
            artists.ClearCache();
            artistBackgroundName = null; artistWithoutPhotos = null;
            ShowToast(loc["toast.cache_cleared"]);
        });

        if (config.ShowDevSettings)
        {
            AddRow("settings.show_build", () => OnOff(config.ShowBuildTag), d => config.ShowBuildTag = !config.ShowBuildTag);
            AddRow("settings.software_render", () => loc["value.render_" + (config.SoftwareRendering ? "software" : "auto")], d =>
            {
                config.SoftwareRendering = !config.SoftwareRendering;
                config.Save();   // vale na próxima vez que o programa abrir
                ShowToast(loc["toast.restart_needed"]);
            });
            AddRow("settings.open_data", () => "…", null, () => OpenFolder(AppConfig.DataDir));
            AddRow("settings.open_plugin_log", () => string.IsNullOrEmpty(config.PluginLogDir) ? loc["value.not_set"] : "…", null, () =>
            {
                if (string.IsNullOrEmpty(config.PluginLogDir)) ShowToast(loc["toast.log_unknown"]);
                else OpenFolder(config.PluginLogDir);
            });
        }

        RenderCategory();
        RefreshSettings();
    }

    // ================================================================ desenho e navegação

    private void RefreshSettings()
    {
        if (categories.Count == 0) return;

        string version = config.ShowBuildTag ? "   ·   " + BuildId : "";
        // O cabeçalho é sempre o mesmo ("Configurações"): não muda ao entrar em categorias nem em sub menus
        SettingsTitle.Text = MenuCase(loc["settings.title"]) + version;
        SettingsTitle.Foreground = Solid(T.Colors.Text);
        SettingsTitle.FontFamily = screenTheme.TitleFont;

        Brush text = Solid(T.Colors.Text);
        Brush secondary = Solid(T.Colors.TextSecondary);
        Brush dim = Solid(T.Colors.TextDim);

        ScreensDef def = screenTheme.Def;

        for (int i = 0; i < categories.Count; i++)
        {
            SettingCategory category = categories[i];
            bool selected = i == categoryIndex;
            bool focused = selected && !inOptions;

            category.Label.FontSize = def.SettingsCategorySize;
            category.Label.Text = MenuCase(loc[category.TitleKey]);
            category.Label.FontFamily = screenTheme.TitleFont;
            category.Label.Foreground = selected ? text : dim;
            screenTheme.Mark.Apply(category.Host, null, selected, focused, lead: 14, radius: def.RowRadius);   // mais suave quando o foco está nas opções
        }

        SettingCategory current = subCategory ?? categories[categoryIndex];
        for (int i = 0; i < current.Rows.Count; i++)
        {
            SettingRow row = current.Rows[i];

            if (row.IsHeader)
            {
                row.Label.Text = MenuCase(loc[row.LabelKey]);
                row.Label.Foreground = dim;
                continue;
            }

            bool selected = inOptions && i == current.Selected;
            row.Label.FontSize = def.SettingsRowSize;
            row.ValueText.FontSize = def.SettingsRowSize;
            row.Label.Text = loc[row.LabelKey];
            try { row.ValueText.Text = row.Value(); }
            catch (Exception ex)
            {
                CrashLog.Write("configurações: " + row.LabelKey, ex);
                row.ValueText.Text = "?";
            }
            row.Label.Foreground = selected ? text : secondary;
            row.ValueText.Foreground = selected ? accentBrush : secondary;
            if (row.IsSub)
            {
                // sem seta: o sub menu se destaca por cor, peso e recuo
                bool marker = config.SettingsGroupMarker;
                row.Label.FontWeight = marker ? FontWeights.SemiBold : FontWeights.Normal;
                row.Label.Margin = new Thickness(marker ? 14 : 0, 0, 0, 0);
                if (marker && !selected) row.Label.Foreground = accentBrush;
            }
            screenTheme.Mark.Apply(row.Host, null, selected, lead: 14, radius: def.RowRadius);
        }

        // Mantém o item atual à vista nas duas colunas (as listas rolam)
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                if (page != ScreenId.Settings) return;   // só rola quando a página está visível
                SmoothScroll.Reveal(CategoryScroll, categories[categoryIndex].Host, CategoryList);
                if (inOptions && current.Rows.Count > 0) SmoothScroll.Reveal(SettingsScroll, current.Rows[current.Selected].Host, SettingsList);
            }
            catch (Exception ex)
            {
                CrashLog.Write("configurações: rolagem", ex);
            }
        }));
    }

    private void HandleSettingsAction(InputAction action)
    {
        if (categories.Count == 0) return;
        SettingCategory category = categories[categoryIndex];

        if (!inOptions)
        {
            switch (action)
            {
                case InputAction.Up:
                    categoryIndex = Wrap(categoryIndex, categories.Count, -1);
                    subCategory = null;
                    RenderCategory();
                    break;
                case InputAction.Down:
                    categoryIndex = Wrap(categoryIndex, categories.Count, 1);
                    subCategory = null;
                    RenderCategory();
                    break;
                case InputAction.Right:
                case InputAction.Accept:
                    if (category.Rows.Count > 0) inOptions = true;
                    break;
                case InputAction.Back:
                    GoBack();
                    return;
            }
        }
        else
        {
            SettingCategory list = subCategory ?? category;
            if (list.Rows.Count == 0) { inOptions = false; RefreshSettings(); return; }
            SettingRow row = list.Rows[list.Selected];
            switch (action)
            {
                case InputAction.Up: list.Selected = NextSelectable(list, list.Selected, -1); break;
                case InputAction.Down: list.Selected = NextSelectable(list, list.Selected, 1); break;
                case InputAction.Left:
                    // Linhas que não têm valor para mudar (só abrem algo) voltam um nível
                    if (row.Change != null) row.Change(-1);
                    else LeaveOptions();
                    break;
                case InputAction.Right: row.Change?.Invoke(1); break;
                case InputAction.Accept:
                    if (row.Activate != null) row.Activate();
                    else row.Change?.Invoke(1);
                    break;
                case InputAction.Back:
                    LeaveOptions();
                    break;
            }
        }

        RefreshSettings();
    }

    /// <summary>Voltar dentro das opções: de um sub menu para a lista da categoria; dali para as categorias.</summary>
    private void LeaveOptions()
    {
        if (subCategory != null)
        {
            subCategory = null;
            RenderCategory();
        }
        else
        {
            inOptions = false;
        }
    }
}
