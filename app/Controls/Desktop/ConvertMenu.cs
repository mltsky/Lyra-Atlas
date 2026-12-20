using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;

namespace HtpcPlayer.Controls.Desktop;

/// <summary>
/// "Convert audio": a panel beside the menu, like the others — the format (MP3, AAC, ALAC, Ogg, Opus, FLAC, WAV), its quality
/// for the lossy ones, then where the new files go: in place of the originals (which go to the Recycle Bin) or in a folder
/// picked. The app's own player does the work.
/// </summary>
public static class ConvertMenu
{
    // (the last choice stays for the next time)
    private static string format = "mp3";
    private static int kbps;

    /// <summary>The panel for the menu's side.</summary>
    public static FrameworkElement Panel(IDesktopHost host, DesktopLook look, IReadOnlyList<string> urls, Action close)
    {
        List<string> files = urls.ToList();
        StackPanel panel = new() { Width = 270 };
        panel.Children.Add(new TextBlock
        {
            Text = host.Loc["convert.menu"].TrimEnd('…', '.'), FontSize = 12.5, FontWeight = FontWeights.SemiBold, FontFamily = look.Font,
            Foreground = look.TextBrush, Margin = new Thickness(0, 0, 0, 8),
        });
        panel.Children.Add(Small(look, host.Loc["convert.format"]));
        WrapPanel formats = new() { Margin = new Thickness(0, 0, 0, 6) };
        panel.Children.Add(formats);
        TextBlock qualityLabel = Small(look, host.Loc["convert.quality"]);
        WrapPanel qualities = new() { Margin = new Thickness(0, 0, 0, 6) };
        panel.Children.Add(qualityLabel);
        panel.Children.Add(qualities);

        // (the chips are made once and only painted again: removing the one under the mouse closed the panel's menu)
        List<(Border Chip, TextBlock Text, string Key)> formatChips = new();
        List<(Border Chip, TextBlock Text, int Rate)> rateChips = new();
        Border Chip(string text, Action run, out TextBlock label)
        {
            label = new TextBlock { Text = text, FontSize = 12.5, FontFamily = look.Font };
            Border chip = new()
            {
                Child = label, Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(DesktopLook.R(7)), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.5), Background = Brushes.Transparent,
            };
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
            return chip;
        }
        void Style(Border chip, TextBlock label, bool on)
        {
            chip.BorderBrush = on ? look.AccentBrush : look.DividerBrush;
            label.Foreground = on ? look.TextBrush : look.DimBrush;
            label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        void Paint()
        {
            ConvertFormat current = AudioConverter.Find(format) ?? AudioConverter.Formats[0];
            if (current.Lossy && !current.Rates.Contains(kbps)) kbps = current.DefaultRate;
            foreach ((Border chip, TextBlock text, string key) in formatChips) Style(chip, text, key == current.Key);
            // (the quality: only for the formats that have one, the rates of that format)
            qualityLabel.Visibility = qualities.Visibility = current.Lossy ? Visibility.Visible : Visibility.Collapsed;
            foreach ((Border chip, TextBlock text, int rate) in rateChips)
            {
                chip.Visibility = current.Rates.Contains(rate) ? Visibility.Visible : Visibility.Collapsed;
                Style(chip, text, rate == kbps);
            }
        }
        foreach (ConvertFormat f in AudioConverter.Formats)
        {
            ConvertFormat chosen = f;
            Border chip = Chip(f.Label, () => { format = chosen.Key; Paint(); }, out TextBlock label);
            formatChips.Add((chip, label, f.Key));
            formats.Children.Add(chip);
        }
        foreach (int rate in AudioConverter.Formats.Where(f => f.Lossy).SelectMany(f => f.Rates).Distinct().OrderBy(r => r))
        {
            int r = rate;
            Border chip = Chip(rate + " kbps", () => { kbps = r; Paint(); }, out TextBlock label);
            rateChips.Add((chip, label, rate));
            qualities.Children.Add(chip);
        }
        Paint();

        Border Row(string text, Action run)
        {
            Border row = new()
            {
                Child = new TextBlock { Text = text, FontSize = 13, FontFamily = look.Font, Foreground = look.TextBrush, TextWrapping = TextWrapping.Wrap },
                Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(DesktopLook.R(5)), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            };
            row.MouseEnter += (_, _) => row.Background = look.HoverBrush;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { e.Handled = true; close(); run(); };
            return row;
        }
        panel.Children.Add(new Border { Height = 1, Background = look.DividerBrush, Margin = new Thickness(0, 4, 0, 6) });
        panel.Children.Add(Row(host.Loc["convert.replace"], () => host.Send(new { cmd = "convert_audio", urls = files, format, kbps, mode = "replace" })));
        panel.Children.Add(Row(host.Loc["convert.folder"], () =>
        {
            Microsoft.Win32.OpenFolderDialog pick = new() { Title = host.Loc["convert.folder_title"] };
            if (pick.ShowDialog(Application.Current.MainWindow) == true && pick.FolderName.Length > 0)
                host.Send(new { cmd = "convert_audio", urls = files, format, kbps, mode = "folder", folder = pick.FolderName });
        }));
        return panel;
    }

    private static TextBlock Small(DesktopLook look, string text) =>
        new() { Text = text, FontSize = 11.5, FontFamily = look.Font, Foreground = look.DimBrush, Margin = new Thickness(0, 0, 0, 3) };

    /// <summary>Tools › Convert audio: files picked with Windows' own dialog, then a menu whose side panel is the one above.</summary>
    public static void PickFiles(IDesktopHost host, DesktopLook look, UIElement at)
    {
        Microsoft.Win32.OpenFileDialog pick = new()
        {
            Title = host.Loc["convert.pick"], Multiselect = true,
            Filter = host.Loc["convert.filter"] + "|" + string.Join(";", TagIO.AudioExtensions.Select(e => "*" + e)),
        };
        if (pick.ShowDialog(Application.Current.MainWindow) != true || pick.FileNames.Length == 0) return;
        List<string> files = pick.FileNames.ToList();
        DeskMenu.Show(at, look, new List<DeskMenu.Item>
        {
            new(host.Loc.Format("convert.heading", files.Count, files.Count == 1 ? System.IO.Path.GetFileName(files[0]) : host.Loc["convert.files"]), null),
            DeskMenu.Item.Line,
            new(host.Loc["convert.menu"], null, "queue_add", Side: close => Panel(host, look, files, close)),
        });
    }
}
