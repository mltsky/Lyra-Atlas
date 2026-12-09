using System.Text.Json;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Soundtracks: the gallery of covers and backgrounds for a game, movie, show or franchise; the lists of sources (order, on or
// off); the LaunchBox database download.
public partial class MainWindow
{
    void IScreenHost.ChooseSoundtrackPicture(SoundtrackPictureRequest request) => _ = ChooseSoundtrackPictureAsync(request);

    void IScreenHost.SoundtrackSourcesMenu(string group, Action? back, int selected) => SoundtrackSourcesMenu(group, back, selected);

    /// <summary>
    /// Every cover (or background) the sources of its kind have, in their order, to choose from; the one chosen is downloaded
    /// by the engine and kept where the details are (soundtrack.json too). The options button searches other words or opens
    /// the list of sources.
    /// </summary>
    private async Task ChooseSoundtrackPictureAsync(SoundtrackPictureRequest r)
    {
        if (!client.IsLocal) { ShowToast(loc["st.art_local_only"]); return; }
        ShowToast(loc.Format("st.art_searching", r.Query));
        SoundtrackInfoLookup.Options options = LocalBridge.SoundtrackOptionsFor(config);
        List<HtpcVideo.CoverResult> results;
        try
        {
            results = r.Franchise.Length > 0
                ? await SoundtrackInfoLookup.SearchFranchiseArtAsync(r.Query, r.Wide, options)
                : await SoundtrackInfoLookup.SearchArtAsync(r.Query, r.Kind, r.Wide, options);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("soundtrack pictures: " + ex.Message);
            results = new();
        }
        results = results.Take(60).ToList();

        // the small pictures first (quick to show); the full one is downloaded once chosen
        byte[]?[] thumbs = await Task.WhenAll(results.Select(x => HtpcVideo.MetadataService.GetBytesAsync(x.ThumbUrl)));
        List<PickerItem> items = new();
        List<HtpcVideo.CoverResult> usable = new();
        for (int i = 0; i < results.Count; i++)
        {
            if (thumbs[i] is not byte[] bytes || bytes.Length < 200) continue;
            try
            {
                items.Add(new PickerItem(results[i].Source + " · " + results[i].Label, ImageTools.DecodeUntrusted(bytes, r.Wide ? 640 : 360)));
                usable.Add(results[i]);
            }
            catch { /* not a picture */ }
        }
        if (items.Count == 0)
        {
            ShowToast(loc.Format("st.art_none_any", r.Query));
            SoundtrackPictureMenu(r);
            return;
        }

        imagePicker.MoreOptions = () => SoundtrackPictureMenu(r);
        imagePicker.OnBack = r.Back;
        imagePicker.MoreOptionsText = "☰  " + loc["picture.search_more"];
        string title = loc.Format(r.Wide ? "st.choose_background_of" : "st.choose_cover_of", r.Heading);
        if (!r.Query.Equals(r.Heading, StringComparison.OrdinalIgnoreCase)) title += "  ·  " + loc.Format("picture.searched_as", r.Query);
        imagePicker.Show(title, items, index =>
        {
            HtpcVideo.CoverResult pick = usable[index];
            client.Send(new
            {
                cmd = "soundtrack_picture",
                albums = r.Albums.Select(a => new { album = a.Album, folder = a.Folder }).ToList(),
                franchise = r.Franchise,
                part = r.Wide ? "background" : "cover",
                url = pick.FullUrl,
                source = pick.Source,
            });
            ShowToast(loc["st.art_saving"]);
        }, wide: r.Wide, tall: !r.Wide);
    }

    /// <summary>The gallery's options: look with other words, the other picture (cover ↔ background), the list of sources.</summary>
    private void SoundtrackPictureMenu(SoundtrackPictureRequest r)
    {
        string group = r.Franchise.Length > 0 ? "franchises" : SoundtrackInfoLookup.GroupOfKind(r.Kind);
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["picture.search_other"],
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["picture.search_other"].TrimEnd('…'), r.Query,
                    text => { if (text.Trim().Length > 0) _ = ChooseSoundtrackPictureAsync(r with { Query = text.Trim() }); }, null, null),
            },
            new PopupItem
            {
                Label = loc[r.Wide ? "st.choose_cover" : "st.choose_background"],
                Activate = () => _ = ChooseSoundtrackPictureAsync(r with { Wide = !r.Wide }),
            },
            new PopupItem
            {
                Label = loc.Format("st.sources_of", loc["st.group_" + group]),
                Activate = () => SoundtrackSourcesMenu(group, () => SoundtrackPictureMenu(r)),
            },
        };
        if (r.Back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = r.Back });
        menuPopup.Show(loc.Format(r.Wide ? "st.choose_background_of" : "st.choose_cover_of", r.Heading), items, 0);
    }

    /// <summary>What a source still needs, said in the list ("" when it can be used).</summary>
    private string SoundtrackSourceState(string id, SoundtrackInfoLookup.Options o) => SoundtrackInfoLookup.Missing(id, o) switch
    {
        "key" => loc["st.source_needs_key"],
        "download" => loc["st.source_needs_download"],
        _ => "",
    };

    /// <summary>A group's sources: A turns one on or off, ← → move it up or down (the first ones are asked first).</summary>
    private void SoundtrackSourcesMenu(string group, Action? back = null, int selected = 0)
    {
        List<string> order = SoundtrackInfoLookup.Ordered(group, config.SoundtrackSourceOrder, config.SoundtrackSourcesOff, includeOff: true).ToList();
        SoundtrackInfoLookup.Options o = LocalBridge.SoundtrackOptionsFor(config);
        List<PopupItem> items = new();
        for (int i = 0; i < order.Count; i++)
        {
            string id = order[i];
            int index = i;
            string state = SoundtrackSourceState(id, o);
            items.Add(new PopupItem
            {
                Label = $"{i + 1}.  {SoundtrackInfoLookup.SourceNames.GetValueOrDefault(id, id)}",
                Value = () => config.SoundtrackSourcesOff.Contains(group + ":" + id) ? loc["value.off"] : state.Length > 0 ? state : loc["value.on"],
                Activate = () =>
                {
                    if (!config.SoundtrackSourcesOff.Remove(group + ":" + id)) config.SoundtrackSourcesOff.Add(group + ":" + id);
                    config.Save();
                    SoundtrackSourcesMenu(group, back, index);
                },
                Change = d =>
                {
                    int to = Math.Clamp(index + d, 0, order.Count - 1);
                    if (to == index) return;
                    order.RemoveAt(index);
                    order.Insert(to, id);
                    config.SoundtrackSourceOrder[group] = order;
                    config.Save();
                    SoundtrackSourcesMenu(group, back, to);
                },
            });
        }
        items.Add(new PopupItem { Label = loc["st.sources_help"], KeepOpen = true, Activate = () => ShowToast(loc["st.sources_help_text"]) });
        if (back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = back });
        menuPopup.Show(loc.Format("st.sources_of", loc["st.group_" + group]), items, Math.Min(selected, items.Count - 1));
    }

    /// <summary>How many of a group's sources are on and usable (for the settings row).</summary>
    private string SoundtrackSourcesValue(string group)
    {
        SoundtrackInfoLookup.Options o = LocalBridge.SoundtrackOptionsFor(config);
        string[] on = SoundtrackInfoLookup.Ordered(group, config.SoundtrackSourceOrder, config.SoundtrackSourcesOff);
        int usable = on.Count(id => SoundtrackInfoLookup.Missing(id, o).Length == 0);
        return loc.Format("st.sources_count", usable, on.Length);
    }

    // ---- the LaunchBox Games Database

    private bool launchBoxDownloading;

    private string LaunchBoxValue() =>
        launchBoxDownloading ? loc["st.launchbox_downloading"]
        : LaunchBoxDb.Updated(MusicStore.Dir) is DateTime when ? when.ToString("d", System.Globalization.CultureInfo.CurrentCulture)
        : loc["st.launchbox_none"];

    private void LaunchBoxAsk()
    {
        if (launchBoxDownloading) { ShowToast(loc["st.launchbox_downloading"]); return; }
        if (!client.IsLocal) { ShowToast(loc["st.art_local_only"]); return; }
        ((IScreenHost)this).ShowPopup(loc["st.launchbox_ask"], new List<PopupItem>
        {
            new() { Label = loc["tags.cancel"], Activate = () => { } },
            new()
            {
                Label = loc[LaunchBoxDb.Ready(MusicStore.Dir) ? "st.launchbox_update" : "st.launchbox_download"],
                Activate = () =>
                {
                    launchBoxDownloading = true;
                    client.Send(new { cmd = "launchbox_update" });
                    ShowToast(loc["st.launchbox_started"]);
                    RefreshSettings();
                },
            },
        });
    }

    /// <summary>The engine's news about the LaunchBox download.</summary>
    private bool OnSoundtrackMessage(string type, JsonElement m)
    {
        if (OnFindMessage(type, m)) return true;   // "Find the right game…" (MainWindow.SoundtrackFind.cs)
        switch (type)
        {
            case "launchbox_progress":
                ShowToast(loc.Format("st.launchbox_progress", (int)m.Num("mb")));
                return true;
            case "launchbox_done":
                launchBoxDownloading = false;
                ShowToast((m.Str("error") ?? "").Length > 0
                    ? loc.Format("st.launchbox_failed", m.Str("error") ?? "")
                    : loc.Format("st.launchbox_done", ((int)m.Num("games")).ToString("N0", System.Globalization.CultureInfo.CurrentCulture)));
                RefreshSettings();
                return true;
        }
        return false;
    }
}
