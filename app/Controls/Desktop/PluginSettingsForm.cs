using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// A plugin's settings as a form (from its plugin.json): a line each, with its name and help on the left and its
/// control on the right — a text box, a password box, a switch, a number, or round buttons for a choice. Nothing is
/// kept until <see cref="Values"/> is read and saved.
/// </summary>
public sealed class PluginSettingsForm
{
    private readonly Dictionary<string, Func<string>> edits = new(StringComparer.OrdinalIgnoreCase);
    public StackPanel View { get; } = new();

    public PluginSettingsForm(PluginInfo plugin, DesktopLook look, Localizer loc)
    {
        foreach (PluginSetting setting in plugin.Manifest.Settings)
        {
            DockPanel row = new() { Margin = new Thickness(0, 4, 0, 12) };
            StackPanel words = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
            words.Children.Add(new TextBlock { Text = PluginService.Localized(setting.Title, loc.Language, setting.Id), FontSize = 14, FontFamily = look.Font, Foreground = look.TextBrush });
            string help = PluginService.Localized(setting.Help, loc.Language, "");
            if (help.Length > 0)
                words.Children.Add(new TextBlock { Text = help, FontSize = 12, FontFamily = look.Font, Foreground = look.DimBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            FrameworkElement control = Control(plugin, setting, look, loc);
            control.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
            row.Children.Add(words);
            View.Children.Add(row);
        }
    }

    /// <summary>The values as they are now in the form.</summary>
    public IEnumerable<(string Id, string Value)> Values => edits.Select(kv => (kv.Key, kv.Value()));

    private FrameworkElement Control(PluginInfo plugin, PluginSetting setting, DesktopLook look, Localizer loc)
    {
        string id = setting.Id;
        switch (setting.Type)
        {
            case "toggle":
            {
                bool on = PluginSettings.GetBool(plugin, id);
                edits[id] = () => on ? "true" : "false";
                Border track = new() { Width = 42, Height = 24, CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand };
                Border knob = new() { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                track.Child = knob;
                void Paint()
                {
                    track.Background = on ? look.AccentBrush : look.DividerBrush;
                    knob.Background = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.SecondaryBrush;
                    knob.Margin = new Thickness(on ? 21 : 3, 0, 0, 0);
                }
                track.MouseLeftButtonUp += (_, e) => { e.Handled = true; on = !on; Paint(); };
                Paint();
                return track;
            }
            case "choice":
            {
                string chosen = PluginSettings.Get(plugin, id);
                edits[id] = () => chosen;
                WrapPanel buttons = new();
                Border frame = new() { CornerRadius = new CornerRadius(16), Background = look.HoverBrush, Padding = new Thickness(3), Child = buttons, MaxWidth = 420 };
                void Paint()
                {
                    buttons.Children.Clear();
                    foreach (PluginOption option in setting.Options)
                    {
                        bool on = option.Value.Equals(chosen, StringComparison.OrdinalIgnoreCase);
                        Border b = new()
                        {
                            CornerRadius = new CornerRadius(13), Padding = new Thickness(12, 4, 12, 5), Cursor = Cursors.Hand,
                            Background = on ? look.AccentBrush : Brushes.Transparent,
                            Child = new TextBlock
                            {
                                Text = PluginService.Localized(option.Title, loc.Language, option.Value), FontSize = 12.5, FontFamily = look.Font,
                                Foreground = on ? (look.Light ? Brushes.White : look.BackgroundBrush) : look.TextBrush,
                            },
                        };
                        string value = option.Value;
                        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; chosen = value; Paint(); };
                        buttons.Children.Add(b);
                    }
                }
                Paint();
                return frame;
            }
            case "password":
            {
                PasswordBox box = new()
                {
                    Width = 240, FontSize = 13.5, Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0), Padding = new Thickness(8, 5, 8, 5), Password = PluginSettings.Get(plugin, id),
                };
                edits[id] = () => box.Password;
                return new Border { CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, Background = look.HoverBrush };
            }
            default:
            {
                TextBox box = new()
                {
                    Text = PluginSettings.Get(plugin, id), MinWidth = setting.Type == "number" ? 110 : 240, FontSize = 13.5, FontFamily = look.Font,
                    Foreground = look.TextBrush, CaretBrush = look.TextBrush, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Padding = new Thickness(8, 5, 8, 5),
                };
                edits[id] = () => box.Text.Trim();
                Border field = new() { CornerRadius = new CornerRadius(DesktopLook.R(6)), Child = box, ClipToBounds = true, Background = look.HoverBrush };
                if (setting.Type != "folder") return field;
                // a folder: typed, or chosen with Windows' folder picker
                box.MinWidth = 300;
                Border browse = new()
                {
                    CornerRadius = new CornerRadius(DesktopLook.R(6)), Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(6, 0, 0, 0),
                    Background = look.HoverBrush, Cursor = System.Windows.Input.Cursors.Hand,
                    Child = new TextBlock { Text = "…", FontSize = 13.5, FontFamily = look.Font, Foreground = look.TextBrush },
                };
                browse.MouseLeftButtonUp += (_, _) =>
                {
                    Microsoft.Win32.OpenFolderDialog pick = new();
                    if (System.IO.Directory.Exists(box.Text.Trim())) pick.InitialDirectory = box.Text.Trim();
                    if (pick.ShowDialog() == true) box.Text = pick.FolderName;
                };
                StackPanel both = new() { Orientation = Orientation.Horizontal };
                both.Children.Add(field);
                both.Children.Add(browse);
                return both;
            }
        }
    }
}
