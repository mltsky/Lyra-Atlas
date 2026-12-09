using System.Text.Json;
using System.Windows;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// Albums taken out of the library (moved out, deleted after 7 days, or hidden), and put back: the same choices in the
// TV mode (an album's Tags menu), the desktop mode (an album's menu) and the phone; the list of what was removed is in
// Settings › Tags and files and the desktop's Tools menu, each one undoable.
public partial class MainWindow
{
    /// <summary>The three ways out, with what each one means.</summary>
    private List<(string How, string Label, string Detail)> RemoveWays() => new()
    {
        ("hide", loc["remove.hide"], loc["remove.hide_detail"]),
        ("move", loc["remove.move"], loc.Format("remove.move_detail", RemovedFolderShown())),
        ("delete", loc["remove.delete"], loc["remove.delete_detail"]),
    };

    private string RemovedFolderShown()
    {
        if (!string.IsNullOrWhiteSpace(config.RemovedFolder)) return config.RemovedFolder;
        string first = config.MusicFolders.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)) ?? "";
        return first.Length == 0 ? loc["remove.folder_default"] : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(first.TrimEnd('\\', '/')) ?? first, "Removed from library");
    }

    private void RemoveAlbums(IReadOnlyList<string> urls, string title, string how)
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        client.Send(new { cmd = "remove_albums", urls, how, title });
    }

    /// <summary>The TV mode's choices (a menu): Cancel first, so a quick A never removes anything.</summary>
    private void RemoveMenu(IReadOnlyList<string> urls, string title, Action? back)
    {
        List<PopupItem> items = new() { new PopupItem { Label = loc["tools.cancel"], Activate = () => back?.Invoke() } };
        foreach ((string how, string label, string detail) in RemoveWays())
        {
            string h = how;
            items.Add(new PopupItem { Label = label, Value = () => detail, Activate = () => RemoveAlbums(urls, title, h) });
        }
        menuPopup.Show(loc.Format("remove.title", title), items);
        RefreshHints();
    }

    // ---- the list of what was removed (newest first): picking one puts it back

    private bool wantRemovedList;

    private void RemovedListAsk()
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        wantRemovedList = true;
        client.Send(new { cmd = "removed_list" });
    }

    private void ShowRemovedList(JsonElement m)
    {
        if (!wantRemovedList) return;
        wantRemovedList = false;
        List<(string Label, string Detail, Action Run)> choices = new();
        bool anyDeleted = false;
        foreach (JsonElement r in m.Arr("items"))
        {
            string id = r.Str("id") ?? "", how = r.Str("how") ?? "";
            int left = (int)r.Num("days_left");
            anyDeleted |= how == "delete";
            string what = how switch
            {
                "move" => loc["remove.was_moved"],
                "delete" => loc.Format("remove.was_deleted", left),
                _ => loc["remove.was_hidden"],
            };
            choices.Add((loc.Format("remove.put_back", r.Str("title") ?? ""), what + " · " + loc.Format("remove.songs", (int)r.Num("songs")) + " · " + (r.Str("when") ?? ""),
                () => client.Send(new { cmd = "remove_undo", id })));
        }
        if (choices.Count == 0)
        {
            ShowToast(loc["remove.none"]);
            return;
        }
        if (anyDeleted)
            choices.Add((loc["remove.empty_now"], loc["remove.empty_now_detail"], () =>
            {
                client.Send(new { cmd = "removed_empty" });
                ShowToast(loc["remove.emptied"]);
            }));
        if (DesktopVisible)
        {
            desktopWindow!.AskMoveBack(loc["remove.list"], choices);
            return;
        }
        List<PopupItem> items = new() { new PopupItem { Label = loc["tools.cancel"], Activate = () => { } } };
        foreach (var c in choices) items.Add(new PopupItem { Label = c.Label, Value = () => c.Detail, Activate = c.Run });
        menuPopup.Show(loc["remove.list"], items);
        RefreshHints();
    }

    // ---- the desktop mode

    IReadOnlyList<(string How, string Label, string Detail)> Controls.Desktop.IDesktopHost.RemoveWays => RemoveWays();
    void Controls.Desktop.IDesktopHost.RemoveAlbums(IReadOnlyList<string> urls, string title, string how) => RemoveAlbums(urls, title, how);
    void Controls.Desktop.IDesktopHost.RemovedListAsk() => RemovedListAsk();
}
