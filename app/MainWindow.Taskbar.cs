using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;

namespace HtpcPlayer;

// The taskbar's preview (hovering the app's button): previous, play / pause, next under the picture, in the TV mode's
// window and the desktop mode's.
public partial class MainWindow
{
    private ThumbButtonInfo? thumbPlay;
    private string shownCardKey = "";
    private readonly List<ThumbButtonInfo> thumbPlays = new();

    private static ImageSource Glyph(string pathData)
    {
        GeometryDrawing drawing = new(Brushes.White, null, Geometry.Parse(pathData));
        // (a fixed 16×16 box, so every glyph is the same size)
        DrawingGroup group = new();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        group.Children.Add(drawing);
        DrawingImage image = new(group);
        image.Freeze();
        return image;
    }

    private static readonly ImageSource PrevGlyph = Glyph("M3,3 H5 V13 H3 Z M14,3 V13 L6,8 Z");
    private static readonly ImageSource NextGlyph = Glyph("M11,3 H13 V13 H11 Z M2,3 V13 L10,8 Z");
    private static readonly ImageSource PlayGlyph = Glyph("M4,2 V14 L14,8 Z");
    private static readonly ImageSource PauseGlyph = Glyph("M3,2 H7 V14 H3 Z M9,2 H13 V14 H9 Z");

    private static readonly ImageSource StopGlyph = Glyph("M3,3 H13 V13 H3 Z");
    private static readonly ImageSource MenuGlyph = Glyph("M2,3 H14 V5 H2 Z M2,7 H14 V9 H2 Z M2,11 H14 V13 H2 Z");

    /// <summary>One window's buttons under its taskbar preview.</summary>
    private sealed class ThumbSet
    {
        public ThumbButtonInfo Prev = null!, Play = null!, Stop = null!, Next = null!, Menu = null!;
    }

    private readonly List<ThumbSet> thumbSets = new();

    /// <summary>The buttons act on the film or DVD playing when there is one (chapters for previous / next), else the music.</summary>
    private bool ThumbsOnVideo => moviePlayer?.IsOpen == true && moviePlayer.CurrentItem != null;

    /// <summary>The buttons under a window's taskbar preview: previous, play / pause, stop, next (and the disc's menu, for a DVD).</summary>
    private void AddTaskbarButtons(Window window)
    {
        try
        {
            TaskbarItemInfo info = window.TaskbarItemInfo ?? new TaskbarItemInfo();
            info.ThumbButtonInfos.Clear();
            ThumbSet set = new()
            {
                Prev = new() { ImageSource = PrevGlyph, Description = loc["taskbar.prev"] },
                Play = new() { ImageSource = PlayGlyph, Description = loc["taskbar.play"] },
                Stop = new() { ImageSource = StopGlyph, Description = loc["taskbar.stop"], Visibility = Visibility.Collapsed },
                Next = new() { ImageSource = NextGlyph, Description = loc["taskbar.next"] },
                Menu = new() { ImageSource = MenuGlyph, Description = loc["taskbar.disc_menu"], Visibility = Visibility.Collapsed },
            };
            set.Prev.Click += (_, _) =>
            {
                if (ThumbsOnVideo) moviePlayer.Chapter(-1);
                else if (connected) client.Send(new { cmd = "prev" });
            };
            set.Play.Click += (_, _) =>
            {
                if (ThumbsOnVideo) moviePlayer.PlayPause();
                else TogglePlayPause();
                RefreshTaskbarButtons();
            };
            set.Stop.Click += (_, _) =>
            {
                if (ThumbsOnVideo) moviePlayer.Close();
                else if (connected) client.Send(new { cmd = "stop" });
                RefreshTaskbarButtons();
            };
            set.Next.Click += (_, _) =>
            {
                if (ThumbsOnVideo) moviePlayer.Chapter(1);
                else if (connected) client.Send(new { cmd = "next" });
            };
            set.Menu.Click += (_, _) => { if (ThumbsOnVideo) moviePlayer.GoToDiscMenu(); };
            info.ThumbButtonInfos.Add(set.Prev);
            info.ThumbButtonInfos.Add(set.Play);
            info.ThumbButtonInfos.Add(set.Stop);
            info.ThumbButtonInfos.Add(set.Next);
            info.ThumbButtonInfos.Add(set.Menu);
            window.TaskbarItemInfo = info;
            thumbSets.Add(set);
            UseTaskbarCard(window);   // (the preview: the song's or the disc's card, when asked)
            RefreshTaskbarButtons();
        }
        catch (Exception ex)
        {
            Core.CrashLog.Mark("taskbar buttons: " + ex.Message);
        }
    }

    /// <summary>The buttons as things are now: play or pause, Stop only while something plays (or is paused), the disc's
    /// menu only for a DVD, and the descriptions for chapters on a video.</summary>
    private void RefreshTaskbarButtons()
    {
        if (thumbSets.Count == 0) return;
        bool video = ThumbsOnVideo;
        bool playing = video ? moviePlayer.IsPlaying : state.IsPlaying;
        bool something = video || (state.Track != null && state.PlayStateName != "stopped");
        bool disc = video && moviePlayer.PlayingDisc;
        string cardKey = (video ? "video|" + moviePlayer.CurrentItem!.Id : state.Track?.Url ?? "") + "|" + playing + "|" + something;
        if (cardKey != shownCardKey)
        {
            shownCardKey = cardKey;
            RefreshTaskbarCard();
        }
        foreach (ThumbSet b in thumbSets)
        {
            b.Play.ImageSource = playing ? PauseGlyph : PlayGlyph;
            b.Play.Description = loc[playing ? "taskbar.pause" : "taskbar.play"];
            b.Stop.Visibility = something ? Visibility.Visible : Visibility.Collapsed;
            b.Menu.Visibility = disc ? Visibility.Visible : Visibility.Collapsed;
            b.Prev.Description = loc[video ? "taskbar.prev_chapter" : "taskbar.prev"];
            b.Next.Description = loc[video ? "taskbar.next_chapter" : "taskbar.next"];
        }
    }
}
