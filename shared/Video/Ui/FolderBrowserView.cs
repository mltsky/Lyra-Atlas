using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace HtpcVideo.Ui;

/// <summary>
/// A file browser made for the controller (from Game Bar's file browser): places on the left (This PC, Videos, Desktop,
/// Downloads, the drives...), the folder's contents on the right. Used to choose a folder for the library, or a video,
/// disc image or subtitle file to open.
/// </summary>
public sealed class FolderBrowserView : Grid
{
    private const int MaxEntries = 3000;

    private sealed record Entry(string Path, string Name, bool IsFolder, bool IsDrive, long Size, DateTime Date, bool IsUseHere = false);

    private readonly TextBlock heading = new() { FontSize = 34 };
    private readonly TextBlock pathText = new() { FontSize = 15, Margin = new Thickness(0, 6, 0, 18), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel placesPanel = new();
    private readonly StackPanel listPanel = new();
    private readonly ScrollViewer listScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly ScrollViewer placesScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
    private readonly TextBlock guide = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 12, 0, 0) };

    private readonly List<Entry> places = new();
    private readonly List<Border> placeRows = new();
    private readonly List<Entry> entries = new();
    private readonly List<Border> entryRows = new();
    private readonly Dictionary<string, int> remembered = new(StringComparer.OrdinalIgnoreCase);
    private VideoStyle style = new();
    private string? folder;
    private int selected, placeSelected;
    private bool inPlaces;
    private int generation;
    private bool pickFiles;
    private string[] extensions = Array.Empty<string>();
    private Action<string>? chosen;

    /// <summary>The browser wants to close (chose something, or B on the drives list).</summary>
    public event Action? Finished;

    /// <summary>The last folder that was open (kept by the app between uses).</summary>
    public static string? LastFolder { get; set; }

    public FolderBrowserView()
    {
        Grid columns = new();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        placesScroll.Content = placesPanel;
        placesScroll.Margin = new Thickness(0, 0, 24, 0);
        listScroll.Content = listPanel;
        Grid.SetColumn(listScroll, 1);
        columns.Children.Add(placesScroll);
        columns.Children.Add(listScroll);

        DockPanel content = new() { LastChildFill = true };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(pathText, Dock.Top);
        DockPanel.SetDock(guide, Dock.Bottom);
        content.Children.Add(heading);
        content.Children.Add(pathText);
        content.Children.Add(guide);
        content.Children.Add(columns);
        Children.Add(content);
    }

    public void SetStyle(VideoStyle s)
    {
        style = s;
        heading.FontFamily = s.TitleFont;
        heading.Foreground = s.Text;
        heading.FontSize = s.TitleSize;
        pathText.Foreground = s.Secondary;
        guide.Foreground = s.Dim;
        TextElement.SetFontFamily(this, s.Font);
        BuildPlaces();
        Highlight();
    }

    /// <summary>Starts a new choice. files = files can be chosen (with these extensions; empty = any); otherwise folders.</summary>
    public void Start(string title, bool files, string[]? fileExtensions, Action<string> onChosen, string? startFolder = null, string? selectName = null)
    {
        heading.Text = title;
        pickFiles = files;
        extensions = fileExtensions ?? Array.Empty<string>();
        chosen = onChosen;
        inPlaces = false;
        BuildPlaces();
        string? first = startFolder;
        if (string.IsNullOrWhiteSpace(first) || !Directory.Exists(first)) first = LastFolder;
        if (string.IsNullOrWhiteSpace(first) || !Directory.Exists(first)) first = null;
        Open(first, first != null && first == startFolder ? selectName : null);
    }

    private void BuildPlaces()
    {
        places.Clear();
        void Add(string name, string? dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            places.Add(new Entry(dir, name, true, false, 0, DateTime.MinValue));
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        places.Add(new Entry("", VideoText.T("vid.this_pc", "This PC"), true, true, 0, DateTime.MinValue));
        Add(VideoText.T("vid.place_videos", "Videos"), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Add(VideoText.T("vid.place_desktop", "Desktop"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(VideoText.T("vid.place_downloads", "Downloads"), Path.Combine(home, "Downloads"));
        Add(VideoText.T("vid.place_documents", "Documents"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    string letter = drive.Name.TrimEnd('\\');
                    places.Add(new Entry(drive.Name, drive.VolumeLabel.Length > 0 ? drive.VolumeLabel + " (" + letter + ")" : letter, true, true, 0, DateTime.MinValue));
                }
                catch
                {
                    // an empty card reader
                }
            }
        }
        catch
        {
            // ignore
        }

        placesPanel.Children.Clear();
        placeRows.Clear();
        for (int i = 0; i < places.Count; i++)
        {
            Border row = MakeRow(places[i], showDetail: false);
            int index = i;
            row.MouseLeftButtonUp += (_, _) =>
            {
                inPlaces = true;
                placeSelected = index;
                Highlight();
                ActivatePlace();
            };
            placeRows.Add(row);
            placesPanel.Children.Add(row);
        }
        placeSelected = Math.Clamp(placeSelected, 0, Math.Max(0, places.Count - 1));
    }

    private void Open(string? dir, string? selectName = null)
    {
        if (folder != null) remembered[folder] = selected;
        folder = dir;
        if (dir != null) LastFolder = dir;
        int mine = ++generation;
        entries.Clear();
        entryRows.Clear();
        listPanel.Children.Clear();
        pathText.Text = dir ?? VideoText.T("vid.this_pc", "This PC");
        listPanel.Children.Add(new TextBlock { Text = VideoText.T("vid.reading", "Reading..."), FontSize = 16, Foreground = style.Secondary, Margin = new Thickness(12) });

        bool files = pickFiles;
        string[] filter = extensions;
        _ = Task.Run(() =>
        {
            List<Entry> found = new();
            string? problem = null;
            try
            {
                if (dir == null)
                {
                    foreach (DriveInfo drive in DriveInfo.GetDrives())
                    {
                        try
                        {
                            if (!drive.IsReady) continue;
                            string letter = drive.Name.TrimEnd('\\');
                            string label = drive.VolumeLabel.Length > 0 ? drive.VolumeLabel + " (" + letter + ")" : letter;
                            found.Add(new Entry(drive.Name, label, true, true, drive.TotalFreeSpace, DateTime.MinValue));
                        }
                        catch
                        {
                            // skip
                        }
                    }
                }
                else
                {
                    // hidden things stay out; folders marked System / Read-only (a customized folder icon) are shown
                    EnumerationOptions options = new() { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden };
                    DirectoryInfo info = new(dir);
                    foreach (DirectoryInfo d in info.EnumerateDirectories("*", options).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                        found.Add(new Entry(d.FullName, d.Name, true, false, 0, d.LastWriteTime));
                    foreach (FileInfo f in info.EnumerateFiles("*", options).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        bool wanted = filter.Length == 0 || filter.Contains(f.Extension.ToLowerInvariant());
                        if (!wanted) continue;
                        found.Add(new Entry(f.FullName, f.Name, false, false, f.Length, f.LastWriteTime));
                    }
                }
            }
            catch (Exception ex)
            {
                problem = ex is UnauthorizedAccessException ? VideoText.T("vid.no_access", "Windows does not allow opening this folder") : ex.Message;
            }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (mine != generation) return;
                Show(found, problem, selectName);
            }));
        });
    }

    private void Show(List<Entry> list, string? problem, string? selectName)
    {
        listPanel.Children.Clear();
        entries.Clear();
        entryRows.Clear();

        // choosing a folder: the first row chooses the open folder (a DVD folder can also be chosen as a "file")
        if (folder != null && (!pickFiles || VideoLibrary.DiscFolderKind(folder) != null))
            list.Insert(0, new Entry(folder, pickFiles ? VideoText.T("vid.play_this_disc", "Play this disc folder") : VideoText.T("vid.use_folder", "Use this folder"), true, false, 0, DateTime.MinValue, IsUseHere: true));

        if (problem != null || list.Count == 0)
            listPanel.Children.Add(new TextBlock { Text = problem ?? VideoText.T("vid.folder_empty", "This folder is empty"), FontSize = 16, Foreground = style.Secondary, Margin = new Thickness(12) });

        foreach (Entry e in list.Take(MaxEntries))
        {
            entries.Add(e);
            Border row = MakeRow(e, showDetail: true);
            int index = entries.Count - 1;
            row.MouseLeftButtonUp += (_, _) =>
            {
                inPlaces = false;
                selected = index;
                Highlight();
                ActivateEntry();
            };
            entryRows.Add(row);
            listPanel.Children.Add(row);
        }

        selected = 0;
        if (selectName != null)
        {
            int at = entries.FindIndex(e => e.Name.Equals(selectName, StringComparison.OrdinalIgnoreCase) && !e.IsUseHere);
            if (at >= 0) selected = at;
        }
        else if (folder != null && remembered.TryGetValue(folder, out int was))
        {
            selected = Math.Clamp(was, 0, Math.Max(0, entries.Count - 1));
        }
        Highlight();
    }

    private Border MakeRow(Entry e, bool showDetail)
    {
        string icon = e.IsUseHere ? "✔" : e.IsDrive ? "🖴" : e.IsFolder ? (VideoLibrary.DiscFolderKind(e.Path) != null && showDetail ? "💿" : "📁")
            : VideoLibrary.ImageExtensions.Contains(Path.GetExtension(e.Path).ToLowerInvariant()) ? "💿" : "🎞";
        Grid g = new();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = icon, FontSize = 18, FontFamily = new FontFamily("Segoe UI Emoji"), Foreground = e.IsUseHere ? style.AccentBrush : style.Secondary, VerticalAlignment = VerticalAlignment.Center });
        TextBlock name = new() { Text = e.Name, FontSize = 17, Foreground = e.IsUseHere ? style.AccentBrush : style.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        g.Children.Add(name);
        if (showDetail && !e.IsUseHere)
        {
            string detail = e.IsDrive ? (e.Size > 0 ? Size(e.Size) + " " + VideoText.T("vid.free", "free") : "")
                : e.IsFolder ? e.Date.ToString("g")
                : Size(e.Size) + "    " + e.Date.ToString("g");
            TextBlock right = new() { Text = detail, FontSize = 13, Foreground = style.Secondary, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            Grid.SetColumn(right, 2);
            g.Children.Add(right);
        }
        return new Border
        {
            Child = g,
            Padding = new Thickness(12, 8, 14, 8),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(3, 0, 0, 0),
            BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
    }

    private static string Size(long bytes)
    {
        if (bytes >= 1L << 30) return (bytes / 1073741824.0).ToString("0.0") + " GB";
        if (bytes >= 1L << 20) return (bytes / 1048576.0).ToString("0.0") + " MB";
        if (bytes >= 1L << 10) return (bytes / 1024.0).ToString("0") + " KB";
        return bytes + " bytes";
    }

    private void Highlight()
    {
        Brush hl = style.Highlight, accent = style.AccentBrush;
        for (int i = 0; i < entryRows.Count; i++)
        {
            bool on = !inPlaces && i == selected;
            entryRows[i].Background = on ? hl : Brushes.Transparent;
            entryRows[i].BorderBrush = on ? accent : Brushes.Transparent;
        }
        for (int i = 0; i < placeRows.Count; i++)
        {
            bool on = i == placeSelected;
            placeRows[i].Background = on && inPlaces ? hl : Brushes.Transparent;
            placeRows[i].BorderBrush = on && inPlaces ? accent : Brushes.Transparent;
            placeRows[i].Opacity = inPlaces || on ? 1 : 0.7;
        }
        if (!inPlaces && selected < entryRows.Count) entryRows[selected].BringIntoView();
        if (inPlaces && placeSelected < placeRows.Count) placeRows[placeSelected].BringIntoView();

        string pick = pickFiles ? VideoText.T("vid.guide_choose", "choose") : VideoText.T("vid.guide_open", "open");
        guide.Text = inPlaces
            ? VideoText.T("vid.guide_places", "A  open      →  folder contents      B  close")
            : string.Format(VideoText.T("vid.guide_files", "A  {0}      ←  places      LB/RB  page      B  up a folder"), pick);
    }

    private void ActivatePlace()
    {
        if (placeSelected >= places.Count) return;
        Entry p = places[placeSelected];
        inPlaces = false;
        Open(p.Path.Length == 0 ? null : p.Path);
    }

    private void ActivateEntry()
    {
        if (selected >= entries.Count) return;
        Entry e = entries[selected];
        if (e.IsUseHere)
        {
            Choose(e.Path);
            return;
        }
        if (e.IsFolder)
        {
            Open(e.Path);
            return;
        }
        if (pickFiles) Choose(e.Path);
    }

    private void Choose(string path)
    {
        Action<string>? done = chosen;
        chosen = null;
        Finished?.Invoke();
        done?.Invoke(path);
    }

    private void Up()
    {
        if (folder == null) return;
        DirectoryInfo? parent = Directory.GetParent(folder.TrimEnd('\\'));
        string leaving = Path.GetFileName(folder.TrimEnd('\\'));
        if (parent == null)
        {
            Open(null, folder);
            return;
        }
        Open(parent.FullName, leaving);
    }

    public bool Handle(VCmd cmd)
    {
        switch (cmd)
        {
            case VCmd.Up:
                if (inPlaces) placeSelected = Math.Max(0, placeSelected - 1);
                else selected = Math.Max(0, selected - 1);
                break;
            case VCmd.Down:
                if (inPlaces) placeSelected = Math.Min(places.Count - 1, placeSelected + 1);
                else selected = Math.Min(Math.Max(0, entries.Count - 1), selected + 1);
                break;
            case VCmd.Left:
                inPlaces = true;
                break;
            case VCmd.Right:
                inPlaces = false;
                break;
            case VCmd.PageUp:
            case VCmd.Prev:
                if (!inPlaces) selected = Math.Max(0, selected - 12);
                break;
            case VCmd.PageDown:
            case VCmd.Next:
                if (!inPlaces) selected = Math.Min(Math.Max(0, entries.Count - 1), selected + 12);
                break;
            case VCmd.Accept:
                if (inPlaces) ActivatePlace();
                else ActivateEntry();
                break;
            case VCmd.Back:
                if (inPlaces || folder == null)
                {
                    chosen = null;
                    Finished?.Invoke();
                    return true;
                }
                Up();
                break;
            default:
                return false;
        }
        Highlight();
        return true;
    }
}
