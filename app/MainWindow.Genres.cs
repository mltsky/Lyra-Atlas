using HtpcPlayer.Controls;
using HtpcPlayer.Core;

namespace HtpcPlayer;

// Cleaning up genres (Settings › Tags and files › Clean up genres in the TV mode; Tools in the desktop mode): the genres
// spelled in slightly different ways found (Core/GenreCleanup.cs) and joined into one name, written into the songs' tags.
public partial class MainWindow
{
    /// <summary>Writes the new genres: each song whose tag changes, its own new tag, in one job. Returns how many songs.</summary>
    int Screens.IScreenHost.RenameGenre(string from, string to) => ApplyGenreRenames(new Dictionary<string, string> { [from] = to });

    private int ApplyGenreRenames(IReadOnlyDictionary<string, string> renames)
    {
        if (renames.Count == 0) return 0;
        if (!connected)
        {
            ShowToast(loc["toast.not_connected"]);
            return 0;
        }
        Dictionary<string, List<LibTrack>> plan = GenreCleanup.Plan(library.AllTracks, renames);
        var items = plan.SelectMany(kv => kv.Value.Select(t => new { url = t.Url, tags = new Dictionary<string, string> { ["genre"] = kv.Key } })).ToList();
        if (items.Count == 0)
        {
            ShowToast(loc["genres.nothing"]);
            return 0;
        }
        client.Send(new { cmd = "set_tags_each", items });
        // the library shows them at once (the files are written in the background)
        foreach ((string genre, List<LibTrack> songs) in plan)
            foreach (LibTrack t in songs) t.Genre = genre;
        CrashLog.Mark("genres: " + renames.Count + " name(s) joined, " + items.Count + " song(s)");
        ShowToast(loc.Format("genres.writing", items.Count));
        return items.Count;
    }

    int Controls.Desktop.IDesktopHost.ApplyGenreRenames(IReadOnlyDictionary<string, string> renames) => ApplyGenreRenames(renames);

    // ================================================================ the TV mode: a menu of the groups found

    private List<GenreCleanup.Group> genreGroups = new();

    private void GenreCleanupMenu()
    {
        if (!library.Loaded)
        {
            ShowToast(loc["desktop.loading"]);
            return;
        }
        genreGroups = GenreCleanup.FindGroups(library.AllTracks);
        if (genreGroups.Count == 0)
        {
            ShowToast(loc["genres.none"]);
            return;
        }
        ShowGenreGroups(0);
    }

    private void ShowGenreGroups(int selected)
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["genres.apply"],
                Value = () => loc.Format("genres.songs", GenreCleanup.Plan(library.AllTracks, GenreCleanup.RenamesOf(genreGroups)).Sum(kv => kv.Value.Count)),
                Activate = () =>
                {
                    int count = GenreCleanup.Plan(library.AllTracks, GenreCleanup.RenamesOf(genreGroups)).Sum(kv => kv.Value.Count);
                    if (count == 0) return;
                    menuPopup.Show(loc.Format("genres.confirm", count), new List<PopupItem>
                    {
                        new() { Label = loc["genres.apply_now"], Activate = () => ApplyGenreRenames(GenreCleanup.RenamesOf(genreGroups)) },
                        new() { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowGenreGroups(0) },
                    });
                },
            },
        };
        foreach (GenreCleanup.Group g in genreGroups.Take(80))
        {
            GenreCleanup.Group group = g;
            items.Add(new PopupItem
            {
                // the names that become one; ← → choose which (or to leave them as they are)
                Label = string.Join(", ", group.Variants.Select(v => v.Name + " (" + v.Songs + ")")),
                Value = () => group.Apply ? "→ " + group.Target : loc["genres.leave"],
                Change = d =>
                {
                    List<string?> choices = new() { null };
                    choices.AddRange(group.Variants.Select(v => v.Name));
                    int at = group.Apply ? choices.IndexOf(group.Target) : 0;
                    int next = ((Math.Max(0, at) + d) % choices.Count + choices.Count) % choices.Count;
                    group.Apply = choices[next] != null;
                    if (choices[next] is string name) group.Target = name;
                },
                Activate = () => Wording(group),
            });
        }
        menuPopup.Show(loc.Format("genres.title_found", genreGroups.Count), items, selected);
        RefreshHints();
    }

    /// <summary>A name of one's own for a group (another spelling than the ones the songs have).</summary>
    private void Wording(GenreCleanup.Group group) =>
        ((Screens.IScreenHost)this).ShowTextEntry(loc["genres.name_prompt"], group.Target, text =>
        {
            if (text.Trim().Length == 0) return;
            group.Target = text.Trim();
            group.Apply = true;
            Dispatcher.BeginInvoke(new Action(() => ShowGenreGroups(genreGroups.IndexOf(group) + 1)));
        }, null, () => Dispatcher.BeginInvoke(new Action(() => ShowGenreGroups(genreGroups.IndexOf(group) + 1))));

    // ================================================================ custom tags (Settings › Tags and files)

    private void CustomTagsChanged()
    {
        config.Save();
        if (connected) client.Send(new { cmd = "custom_tags" });
        RefreshSettings();
    }

    /// <summary>The custom tags: each one (A: take it out of the list; the files keep it), and adding one.</summary>
    private void CustomTagsMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tags.custom_add"],
                Activate = () => ((Screens.IScreenHost)this).ShowTextEntry(loc["tags.custom_prompt"], "", text =>
                {
                    string name = text.Trim().ToUpperInvariant();
                    if (name.Length == 0 || config.CustomTags.Contains(name)) return;
                    config.CustomTags.Add(name);
                    CustomTagsChanged();
                    ShowToast(loc.Format("tags.custom_saved", config.CustomTags.Count));
                }, null, null),
            },
        };
        foreach (string name in config.CustomTags.ToList())
        {
            string n = name;
            items.Add(new PopupItem
            {
                Label = n,
                Value = () => loc["tags.custom_remove"],
                Activate = () =>
                {
                    config.CustomTags.Remove(n);
                    CustomTagsChanged();
                    CustomTagsMenu();
                },
            });
        }
        menuPopup.Show(loc["tags.custom"], items);
    }
}
