using System.Text.Json;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// "Find the right game (movie, show, anime, franchise)…": like the Media Center's "Fix the match". The name is searched on
// every site of its kind that is set up; the results are listed (title, year, site; a line about each under the list), and
// the one chosen gives the details and pictures, kept as chosen by hand.
public partial class MainWindow
{
    private int findId;
    private (int Id, SoundtrackFindRequest Request, string Group, string Query)? findPending;

    private static readonly string[] FindGroups = { "games", "movies", "shows", "anime" };

    private static string GroupOfKind(string kind) => kind switch { "Movie" => "movies", "TV" => "shows", "Anime" => "anime", _ => "games" };

    void IScreenHost.FindSoundtrack(SoundtrackFindRequest request) => FindMenu(request, request.Franchise.Length > 0 ? "franchises" : GroupOfKind(request.Kind));

    private void FindMenu(SoundtrackFindRequest r, string group, int selected = 0)
    {
        if (!client.IsLocal) { ShowToast(loc["st.art_local_only"]); return; }
        bool franchise = r.Franchise.Length > 0;
        List<PopupItem> items = new();
        List<string> names = new() { r.Name.Trim() };
        if (r.AlbumGuess.Trim().Length > 0 && !names.Contains(r.AlbumGuess.Trim(), StringComparer.OrdinalIgnoreCase)) names.Add(r.AlbumGuess.Trim());
        foreach (string name in names.Where(n => n.Length > 0))
            items.Add(new PopupItem { Label = loc.Format("st.find_search", name), Activate = () => RunFind(r, group, name) });
        items.Add(new PopupItem
        {
            Label = loc["st.find_other"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["st.find_search_for"], names[0], text =>
            {
                if (text.Trim().Length > 0) RunFind(r, group, text.Trim());
                else FindMenu(r, group, items.Count - 1);
            }, null, () => FindMenu(r, group)),
        });
        if (!franchise)
        {
            int at = items.Count;
            items.Add(new PopupItem
            {
                Label = loc["st.find_among"],
                Value = () => loc["st.among_" + group],
                KeepOpen = true,
                Change = d =>
                {
                    int i = Array.IndexOf(FindGroups, group);
                    FindMenu(r, FindGroups[((i < 0 ? 0 : i) + d + FindGroups.Length) % FindGroups.Length], at);
                },
                Activate = () =>
                {
                    int i = Array.IndexOf(FindGroups, group);
                    FindMenu(r, FindGroups[((i < 0 ? 0 : i) + 1) % FindGroups.Length], at);
                },
            });
            // the old way: the best match found by itself
            items.Add(new PopupItem
            {
                Label = loc["st.find_auto"],
                Activate = () =>
                {
                    var albums = r.Albums.Select(a => new { album = a.Album, query = names[0], force = true, genre = "", type = "", folder = a.Folder }).ToList();
                    client.Send(new { cmd = "soundtrack_info", albums, franchises = Array.Empty<string>() });
                    ShowToast(loc.Format("st.searching", names[0]));
                },
            });
        }
        if (r.Back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = r.Back });
        menuPopup.Show(loc.Format(franchise ? "st.find_title_franchise" : "st.find_title", r.Heading), items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    private void RunFind(SoundtrackFindRequest r, string group, string query)
    {
        int id = ++findId;
        findPending = (id, r, group, query);
        ShowToast(loc.Format("st.find_searching", query));
        client.Send(new { cmd = "soundtrack_candidates", id, query, group, franchise = r.Franchise.Length > 0 });
    }

    /// <summary>The engine's results (soundtrack_candidates) and what came of the choice (soundtrack_chosen).</summary>
    private bool OnFindMessage(string type, JsonElement m)
    {
        switch (type)
        {
            case "soundtrack_candidates":
                {
                    if (findPending is not { } pending || (int)m.Num("id") != pending.Id) return true;   // an older search
                    SoundtrackFindRequest r = pending.Request;
                    bool franchise = r.Franchise.Length > 0;
                    List<PopupItem> items = new();
                    foreach (JsonElement item in m.Arr("items"))
                    {
                        int index = (int)item.Num("index");
                        string title = item.Str("title") ?? "", year = item.Str("year") ?? "", source = item.Str("source") ?? "", kind = item.Str("kind") ?? "";
                        string about = item.Str("about") ?? "";
                        string kindName = kind.Length > 0 ? loc["st.kind_" + kind.ToLowerInvariant()] : "";
                        items.Add(new PopupItem
                        {
                            Label = year.Length > 0 ? $"{title} ({year})" : title,
                            Value = () => source,
                            Detail = string.Join("  ·  ", new[] { franchise ? "" : kindName, about }.Where(x => x.Length > 0)),
                            Activate = () =>
                            {
                                ShowToast(loc.Format("st.find_getting", title));
                                client.Send(new
                                {
                                    cmd = "soundtrack_choose", id = pending.Id, index, franchise, name = r.Franchise,
                                    albums = r.Albums.Select(a => new { album = a.Album, folder = a.Folder }).ToList(),
                                });
                            },
                        });
                    }
                    if (items.Count == 0)
                    {
                        ShowToast(loc.Format(franchise ? "st.find_none_franchise" : "st.find_none", pending.Query));
                        FindMenu(r, pending.Group);
                        return true;
                    }
                    items.Add(new PopupItem { Label = loc["st.find_other"], Activate = () => FindMenu(r, pending.Group) });
                    items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => FindMenu(r, pending.Group) });
                    menuPopup.Show(loc.Format("st.find_which", pending.Query), items);
                    RefreshHints();
                    return true;
                }
            case "soundtrack_chosen":
                if (m.Bool("ok")) ShowToast(loc.Format("st.find_done", m.Str("title") ?? "", m.Str("source") ?? ""));
                else ShowToast(loc.Format("st.find_failed", m.Str("title") ?? ""));
                return true;
        }
        return false;
    }
}
