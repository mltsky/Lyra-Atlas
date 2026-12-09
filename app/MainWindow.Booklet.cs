using System.Windows.Controls;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The booklet viewer in the TV mode: an album's booklet (its booklet folder's pictures, its PDFs) over everything, turned
// with the controller or the remote. Opened from the album's options in the library. (The desktop mode has its own.)
public partial class MainWindow
{
    private BookletView? tvBooklet;

    bool IScreenHost.HasBooklet(AlbumInfo album) => Booklets.Has(album);

    void IScreenHost.OpenBooklet(AlbumInfo album)
    {
        List<string> files = Booklets.Files(album);
        if (files.Count == 0)
        {
            ShowToast(loc["booklet.none"]);
            return;
        }
        if (menuPopup.IsOpen) menuPopup.Close();
        if (tvBooklet == null)
        {
            tvBooklet = new BookletView();
            Panel.SetZIndex(tvBooklet, 900);
            WindowRoot.Children.Add(tvBooklet);
            tvBooklet.Closed += () => RefreshHints();
        }
        tvBooklet.Open(album.Title, files, k => loc[k], screenTheme.AccentBrush);
    }

    /// <summary>The booklet open in the TV mode takes the controller's and the remote's actions.</summary>
    private bool BookletTakes(InputAction action) => tvBooklet is { IsOpen: true } && tvBooklet.HandleAction(action);
}
