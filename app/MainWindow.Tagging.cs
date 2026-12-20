using System.IO;
using System.Text.Json;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// Music Player's tag tools: MusicBrainz lookups (the choices and the changes shown first, or applied by themselves),
// cleaning tags (unwanted fields, tidy-ups), renaming and moving files into place, the new-music folder, and their settings.
// The work is done by the engine (LocalBridge.Files.cs); this is the menus, questions and messages.
public partial class MainWindow
{
    private readonly List<(string Name, int Born, int Died)> composerYearsPending = new();
    private System.Windows.Threading.DispatcherTimer? composerYearsTimer;
    private readonly List<(string Composer, string Work, WorkDetails Details)> workDetailsPending = new();
    private readonly List<(string Album, SoundtrackTitle Info)> soundtrackPending = new();
    private System.Windows.Threading.DispatcherTimer? soundtrackTimer;
    private System.Windows.Threading.DispatcherTimer? workDetailsTimer;
    private List<string>? organizeUrls;       // the songs of the last "organize" preview (null with organizeAll)
    private bool organizeAll;
    private JsonElement? mbLastCandidates;    // the last choices sent (to pick another release after a preview)
    private bool mbAsked;                     // a MusicBrainz question is (or was) on screen: closed when the lookup ends

    private static readonly string[] MbFieldKeys =
    {
        "title", "artist", "album", "album_artist", "year", "track_no", "disc_no", "genre", "label", "release_type", "media_type", "disc_name",
    };

    // ================================================================ the library's "Tags" menu

    IEnumerable<PopupItem> IScreenHost.TagToolItems(IReadOnlyList<string> urls, string name, Action? back)
    {
        List<PopupItem> WithBack(List<PopupItem> menu)
        {
            if (back != null) menu.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = back });
            return menu;
        }
        if (AppMode.Movies) return Array.Empty<PopupItem>();
        List<string> list = urls.ToList();
        // the song's folder (an album's: its first song's), in the File Explorer with the file selected
        PopupItem folder = new() { Label = loc["tools.open_folder"], Activate = () => OpenInExplorer(list.FirstOrDefault()) };
        if (!client.IsLocal) return new[] { folder };
        // ("Look up on MusicBrainz" is gone: "Download Tags" looks there first)
        // ("Look up on VGMdb or Discogs" is gone: Download Tags asks MusicBrainz, then VGMdb and Discogs by itself)
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.clean"], Activate = () => client.Send(new { cmd = "clean_tags", urls = list }) },
            // everything about these songs' lyrics, together
            new PopupItem { Label = loc["lyr.menu"], IsGroup = true, Activate = () => LyricsMenu(list, back) },
            folder,
            new PopupItem
            {
                Label = loc[config.OrganizeMove ? "tools.organize" : "tools.organize_copy"],
                Activate = () =>
                {
                    organizeUrls = list;
                    organizeAll = false;
                    client.Send(new { cmd = "organize_preview", urls = list });
                },
            },
        };
        items.Add(new PopupItem { Label = loc["tools.set_category"], Value = () => CategoryName(library.Category), Activate = () => CategoryChoice(list, back) });
        items.Insert(0, new PopupItem { Label = loc["review.retag"], Activate = () => RetagAlbums(list) });
        items.Add(new PopupItem { Label = loc["remove.menu"], IsGroup = true, Activate = () => RemoveMenu(list, name, back) });
        return items;
    }

    /// <summary>Moves songs to another category of the library (their CATEGORY tag), or back to their folder's.</summary>
    private void CategoryChoice(List<string> urls, Action? back = null)
    {
        List<PopupItem> items = new[] { "modern", "classical", "soundtracks" }.Select(c => new PopupItem
        {
            Label = CategoryName(c),
            Activate = () => client.Send(new { cmd = "set_category", urls, category = c }),
        }).ToList();
        items.Add(new PopupItem { Label = loc["tools.category_by_folder"], Activate = () => client.Send(new { cmd = "set_category", urls, category = "" }) });
        if (back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = back });
        menuPopup.Show(loc["tools.set_category"], items);
        RefreshHints();
    }

    /// <summary>
    /// The app's own file browser on a song's folder, the song selected: picking a song plays it, picking any other file
    /// opens it with its Windows program.
    /// </summary>
    private void BrowseInApp(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (dir == null || !Directory.Exists(dir)) { ShowToast(loc["tools.folder_missing"]); return; }
        string[] extensions = TagIO.AudioExtensions.Concat(new[] { ".lrc", ".elrc", ".txt", ".cue", ".log", ".jpg", ".jpeg", ".png", ".webp", ".m3u", ".m3u8" }).Distinct().ToArray();
        if (page != ScreenId.Videos)
        {
            ScreenId from = page;
            Navigate(ScreenId.Videos);
            videosScreen.AfterBrowse = () => Navigate(from);
        }
        videosScreen.Browse(Path.GetFileName(dir), true, chosen =>
        {
            if (string.IsNullOrWhiteSpace(chosen)) return;
            if (TagIO.IsAudio(chosen)) ((IScreenHost)this).PlayTracks(new[] { chosen }, 0);
            else
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(chosen) { UseShellExecute = true }); }
                catch (Exception ex) { ShowToast(loc.Format("tools.folder_failed", ex.Message)); }
            }
        }, extensions, dir, Path.GetFileName(path));
    }

    /// <summary>Opens the File Explorer on a song's folder, with the song selected.</summary>
    private void OpenInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (config.OpenFolderWith == "app")
        {
            BrowseInApp(path);
            return;
        }
        try
        {
            if (File.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false });
            else if (Path.GetDirectoryName(path) is string dir && Directory.Exists(dir))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = false });
            else ShowToast(loc["tools.folder_missing"]);
        }
        catch (Exception ex)
        {
            ShowToast(loc.Format("tools.folder_failed", ex.Message));
        }
    }

    public void ShareLyrics(string url) => AskShareLyrics(url);

    /// <summary>Everything about these songs' lyrics in one menu: download, download again, upload, and the tag.</summary>
    private void LyricsMenu(IReadOnlyList<string> list, Action? back)
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc[list.Count == 1 ? "lyr.find_one" : "lyr.find_many"],
                Activate = () =>
                {
                    if (list.Count == 1)
                    {
                        ShowToast(loc["lyr.searching"]);
                        client.Send(new { cmd = "lyrics_search", url = list[0] });
                    }
                    else LyricsManyMenu(list.ToList());
                },
            },
        };
        if (list.Count == 1)
        {
            string one = list[0];
            items.Add(new PopupItem { Label = loc["lyr.share"], Activate = () => AskShareLyrics(one) });
            items.Add(new PopupItem
            {
                Label = loc["lyr.none_mark"], Value = () => NoLyricsMarks.Has(one) ? "✓" : "",
                KeepOpen = true, Activate = () => SetNoLyrics(one, !NoLyricsMarks.Has(one)),
            });
        }
        if (back != null) items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = back });
        menuPopup.Show(loc["lyr.menu"], items);
    }

    /// <summary>This song's lyrics, downloaded again even though it has some (the mark is cleared first).</summary>
    public void ForceLyrics(string url)
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        NoLyricsMarks.Set(url, false);
        client.Send(new { cmd = "set_no_lyrics", urls = new[] { url }, value = false });
        LyricsManyMenu(new List<string> { url }, replace: true);
    }

    /// <summary>
    /// An artist renamed in every tag of every song under that name: artist, album artist and composer, each only where
    /// it is that name. How many songs were changed.
    /// </summary>
    public int RenameArtistEverywhere(string from, string to)
    {
        to = to.Trim();
        if (to.Length == 0 || string.Equals(to, from, StringComparison.Ordinal)) return 0;
        bool Same(string value) => string.Equals(value.Trim(), from, StringComparison.CurrentCultureIgnoreCase);
        // each field on its own: a song where only the composer is this name keeps its performer
        foreach (string field in new[] { "artist", "album_artist", "composer" })
        {
            List<string> urls = library.AllTracks.Where(t => Same(field switch
            {
                "artist" => t.Artist,
                "album_artist" => t.AlbumArtist,
                _ => t.Composer,
            })).Select(t => t.Url).ToList();
            if (urls.Count > 0) client.Send(new { cmd = "set_tags", urls, tags = new Dictionary<string, string> { [field] = to } });
        }
        int songs = library.AllTracks.Count(t => Same(t.Artist) || Same(t.AlbumArtist) || Same(t.Composer));
        // what was typed for the old name follows it
        if (romanizer.Current(from) is { Length: > 0 } roman) romanizer.SetCustom(to, roman);
        if (songs > 0) ShowToast(loc.Format("artist.renamed", songs));
        return songs;
    }

    /// <summary>Every tag name found in the files (the last answer to "tag_names"; empty until it's asked for).</summary>
    public List<string> TagNames { get; private set; } = new();

    /// <summary>Raised when that list arrives.</summary>
    public event Action? TagNamesArrived;

    /// <summary>Asks the engine for the tag names in the files (a sample of them).</summary>
    public void AskTagNames()
    {
        if (client.IsLocal) client.Send(new { cmd = "tag_names" });
    }

    /// <summary>
    /// A tag found in the files, turned into one Lyra reads from now on (its key: x_mood): the files are read again for
    /// it in the background, and the library then has its values.
    /// </summary>
    public string UseCustomTag(string name)
    {
        string wanted = name.Trim().ToUpperInvariant();
        if (!config.CustomTags.Any(t => string.Equals(t, wanted, StringComparison.OrdinalIgnoreCase)))
        {
            config.CustomTags.Add(wanted);
            CustomTagsChanged();
            ShowToast(loc.Format("tags.custom_reading", wanted));
        }
        return HtpcPlayer.Core.Local.TagIO.CustomKeyOf(wanted);
    }

    /// <summary>Marks a song as having no lyrics (or not).</summary>
    public void SetNoLyrics(string url, bool value)
    {
        NoLyricsMarks.Set(url, value);
        client.Send(new { cmd = "set_no_lyrics", urls = new[] { url }, value });
        ShowToast(loc[value ? "lyr.none_on" : "lyr.none_off"]);
    }

    public void SoundtrackAction(string name, List<LibTrack> songs, string what) => libraryScreen.SoundtrackAction(name, songs, what);

    /// <summary>Sharing a song's lyrics on LRCLIB is public: asked first, Cancel first.</summary>
    private void AskShareLyrics(string url)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.cancel"], Activate = () => { } },
            new PopupItem { Label = loc["lyr.share_go"], Activate = () => client.Send(new { cmd = "lyrics_publish", url }) },
        };
        menuPopup.Show(loc["lyr.share_ask"], items);
        RefreshHints();
    }

    // ================================================================ messages from the engine

    private bool OnToolsMessage(string? type, JsonElement m)
    {
        if (OnReviewMessage(type, m)) return true;   // the review of new music (MainWindow.Review.cs)
        if (type != null && OnSoundtrackMessage(type, m)) return true;   // soundtrack sources (MainWindow.Soundtracks.cs)
        switch (type)
        {
            case "files_started":
                ActivityStarted(m);
                return true;
            case "files_progress":
                ActivityProgress(m);
                return true;
            case "files_done":
                ActivityDone(m);
                if (!m.Bool("quiet")) OnFilesDone(m);
                return true;
            case "files_moved":
                return true;
            case "organize_preview":
                ShowOrganizeQuestion(m);
                return true;
            case "booklets_found":
                desktopWindow?.RefreshOpenAlbum();
                return true;
            case "review_opened":
                if (retagWaiting)
                {
                    retagWaiting = false;
                    if (DesktopVisible) desktopWindow!.OpenReview(library: true);   // (the "Tag lookups" page, apart from New music)
                    else OpenReviewAfterDrop();
                }
                return true;
            case "removed_list":
                ShowRemovedList(m);
                return true;
            case "moves_history":
                if (wantMoveBack)
                {
                    wantMoveBack = false;
                    ShowMoveBackChoices(m);
                }
                return true;
            // every tag name the files have: the library's "+" and sort menus offer them (the answer to "tag_names")
            case "tag_names":
                TagNames = m.Arr("names").Select(n => n.GetString() ?? "").Where(n => n.Length > 0).ToList();
                TagNamesArrived?.Invoke();
                return true;
            case "composer_info":
                foreach (JsonElement c in m.Arr("items"))
                    composerYearsPending.Add((c.Str("name") ?? "", (int)c.Num("born"), (int)c.Num("died")));
                // applied in batches (each one rebuilds the classical library)
                composerYearsTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(2), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
                {
                    composerYearsTimer!.Stop();
                    if (composerYearsPending.Count == 0) return;
                    List<(string, int, int)> batch = composerYearsPending.ToList();
                    composerYearsPending.Clear();
                    library.SetComposerYears(batch);
                }, Dispatcher);
                composerYearsTimer.Stop();
                composerYearsTimer.Start();
                return true;
            case "soundtrack_info":
                foreach (JsonElement t in m.Arr("items"))
                    soundtrackPending.Add((t.Str("album") ?? "", new SoundtrackTitle(t.Str("title") ?? "", t.Str("kind") ?? "", t.Str("year") ?? "", t.Str("franchise") ?? "",
                        t.Str("description") ?? "", t.Str("cover") ?? "", t.Str("source") ?? "", t.Str("studio") ?? "", t.Str("background") ?? "", t.Bool("edited"), t.Bool("no_franchise"))));
                // applied in batches (each one rebuilds the soundtracks)
                soundtrackTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1.5), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
                {
                    soundtrackTimer!.Stop();
                    if (soundtrackPending.Count == 0) return;
                    List<(string, SoundtrackTitle)> batch = soundtrackPending.ToList();
                    soundtrackPending.Clear();
                    library.SetSoundtrackTitles(batch);
                    // "Keep details in: the tags": the songs of these albums get it now
                    if (config.SoundtrackStore == "tags" && client.IsLocal)
                    {
                        HashSet<string> albums = batch.Select(b => b.Item1.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        List<LibTrack> songs = library.AllTracks.Where(t => t.StGuessed && albums.Contains(t.Album.Trim())).ToList();
                        var items = LibraryService.GuessedSoundtrackTags(songs).Where(kv => kv.Value.Count > 0).Select(kv => new { url = kv.Key, tags = kv.Value }).ToList();
                        if (items.Count > 0) client.Send(new { cmd = "set_tags_each", items });
                        foreach (LibTrack t in songs) t.StGuessed = false;
                    }
                }, Dispatcher);
                soundtrackTimer.Stop();
                soundtrackTimer.Start();
                return true;
            case "art_result":
            {
                // Pictures… › a source, or a picture chosen in the gallery: what came of it
                string source = m.Str("source") ?? "";
                string who = Core.Local.SoundtrackInfoLookup.SourceNames.GetValueOrDefault(source, source);
                ShowToast((m.Str("problem") ?? "") switch
                {
                    "key" => loc.Format("st.art_key", who),
                    "download" => loc["st.art_launchbox"],
                    "none" => loc.Format("st.art_none", who, m.Str("name") ?? ""),
                    "failed" => loc["picture.save_failed"],
                    _ when m.Bool("chosen") => loc["picture.saved"],
                    _ => loc.Format(m.Bool("background") ? "st.art_done_both" : "st.art_done", who),
                });
                return true;
            }
            case "franchise_info":
                library.SetFranchises(m.Arr("items").Select(f => new FranchiseDetails(f.Str("name") ?? "", f.Str("description") ?? "", f.Str("year") ?? "", f.Str("cover") ?? "", f.Str("source") ?? "", f.Str("background") ?? "")).ToList());
                return true;
            case "work_info":
                foreach (JsonElement w in m.Arr("items"))
                    workDetailsPending.Add((w.Str("composer") ?? "", w.Str("work") ?? "", new WorkDetails(w.Str("composed") ?? "", w.Str("catalog") ?? "",
                        w.Str("key") ?? "", w.Str("description") ?? "", w.Str("source") ?? "", w.Str("premiere") ?? "")));
                // applied in batches (each one redraws the library)
                workDetailsTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
                {
                    workDetailsTimer!.Stop();
                    if (workDetailsPending.Count == 0) return;
                    List<(string, string, WorkDetails)> batch = workDetailsPending.ToList();
                    workDetailsPending.Clear();
                    library.SetWorkDetails(batch);
                }, Dispatcher);
                workDetailsTimer.Stop();
                workDetailsTimer.Start();
                return true;
            case "lyrics_results":
                ShowLyricsResults(m);
                return true;
            case "mb_started":
                ShowToast(loc.Format("tools.mb_started", (int)m.Num("albums")));
                return true;
            case "mb_candidates":
                mbLastCandidates = m.Clone();
                ShowMbCandidates(m);
                return true;
            case "mb_preview":
                ShowMbPreview(m);
                return true;
            case "mb_error":
                {
                    string error = m.Str("error") ?? "";
                    ShowToast(error == "discogs_token" ? loc["review.discogs_token_needed"]
                              : error == "acoustid_key" ? loc["tags.by_sound_no_key"]
                              : error == "fpcalc" ? loc["picker.no_fpcalc"]
                              : error == "acoustid_none" ? loc["tags.by_sound_none"]
                              : loc.Format("tools.mb_error", error == "release_not_found" ? loc["tools.mb_not_found"] : error));
                    return true;
                }
            case "mb_done":
                OnMbDone(m);
                return true;
        }
        return false;
    }

    private bool awaitingShortcutUndo;
    private string? shortcutUndoJob;

    public void StopPlayback()
    {
        if (ThumbsOnVideo) moviePlayer.Close();
        else if (connected) client.Send(new { cmd = "stop" });
        RefreshTaskbarButtons();
    }

    /// <summary>Ctrl+Z: the last tag change put back (Ctrl+Alt+Z: the last undo done again).</summary>
    public void UndoLastTagChange(bool redo)
    {
        awaitingShortcutUndo = true;
        client.Send(new { cmd = redo ? "redo_last" : "undo_last" });
    }

    /// <summary>A tool command was refused: said plainly (true = handled).</summary>
    private bool ToolsAckFailed(string cmd, string error)
    {
        if (cmd is "undo_last" or "redo_last")
        {
            awaitingShortcutUndo = false;
            ShowToast(error switch
            {
                "nothing_to_undo" => loc["tags.no_backups"],
                "nothing_to_redo" => loc["tags.nothing_to_redo"],
                "busy" => loc["tools.busy"],
                _ => loc.Format("toast.command_failed", cmd, error),
            });
            return true;
        }
        if (cmd is not ("clean_tags" or "organize" or "organize_preview" or "organize_back" or "mb_lookup" or "mb_choose" or "mb_apply" or "mb_search" or "mb_skip" or "inbox_check"
                        or "lyrics_find" or "lyrics_search" or "lyrics_save" or "lyrics_publish"
                        or "set_category" or "review_category" or "review_previews"
                        or "review_apply" or "review_get" or "review_search" or "review_choose" or "review_edit" or "review_cover" or "review_refuse" or "review_dismiss" or "review_state"))
            return false;
        ShowToast(error switch
        {
            "busy" => loc["tools.busy"],
            "no_root" => loc["tools.no_root"],
            "nothing_to_do" => loc["tools.nothing"],
            "no_inbox" => loc["tools.no_inbox"],
            "no_lyrics" => loc["lyr.share_none"],
            "lrclib_missing_info" => loc["lyr.share_missing"],
            "unknown_release" => loc["review.gone"],
            _ => loc.Format("toast.command_failed", cmd, error),
        });
        return true;
    }

    // ---- the activity card: what's happening to the files (organize, move back, clean), in the window in use

    private ActivityCard? tvActivity;

    private IEnumerable<ActivityCard> ActivityCards()
    {
        if (tvActivity == null)
        {
            tvActivity = new ActivityCard();
            WindowRoot.Children.Add(tvActivity);
        }
        tvActivity.SetAccent(accent);
        yield return tvActivity;
        if (desktopWindow?.Activity is ActivityCard desk)
        {
            desk.SetAccent(accent);
            yield return desk;
        }
    }

    private static bool Tracked(string kind) => kind is "organize" or "organize_back" or "clean" or "remove" or "remove_undo";

    private void ActivityStarted(JsonElement m)
    {
        string kind = m.Str("kind") ?? "";
        if (!Tracked(kind)) return;
        int total = (int)m.Num("total");
        string what = loc[kind == "organize" ? (m.Bool("copy") ? "activity.copying" : "activity.moving")
            : kind == "organize_back" || kind == "remove_undo" ? "activity.moving_back"
            : kind == "remove" ? "activity.removing" : "activity.cleaning"];
        foreach (ActivityCard card in ActivityCards()) card.Start(what, loc.Format("activity.files", total));
    }

    private long lastActivityTick;

    private void ActivityProgress(JsonElement m)
    {
        string kind = m.Str("kind") ?? "";
        if (!Tracked(kind)) return;
        int done = (int)m.Num("done"), total = (int)m.Num("total");
        // (at most ~12 times a second: many small files move faster than they can be drawn)
        long now = Environment.TickCount64;
        if (done < total && now - lastActivityTick < 80) return;
        lastActivityTick = now;
        string counter = loc.Format("tools.progress", done, total);
        foreach (ActivityCard card in ActivityCards()) card.Progress(done, total, m.Str("file") ?? "", m.Str("to") ?? "", counter);
    }

    private void ActivityDone(JsonElement m)
    {
        string kind = m.Str("kind") ?? "";
        if (!Tracked(kind)) return;
        int ok = (int)m.Num("ok_count"), failed = (int)m.Num("failed_count");
        string summary = failed > 0 ? loc.Format("activity.done_failed", ok, failed) : loc.Format("activity.done", ok);
        if ((int)m.Num("later") > 0) summary += " · " + loc.Format("activity.later", (int)m.Num("later"));
        List<(string, string)> problems = m.Arr("failures").Select(f => (System.IO.Path.GetFileName(f.Str("url") ?? ""), f.Str("error") ?? "")).ToList();
        if (kind == "remove") summary = loc.Format(m.Str("how") switch { "move" => "remove.done_moved", "delete" => "remove.done_deleted", _ => "remove.done_hidden" }, m.Str("title") ?? "", ok);
        if (kind == "remove_undo") summary = loc.Format("remove.undone", m.Str("title") ?? "", ok);
        string? undo = kind == "remove" ? m.Str("undo") : null;
        foreach (ActivityCard card in ActivityCards())
        {
            card.Done(summary, problems);
            if (!string.IsNullOrEmpty(undo)) card.Offer(loc["remove.undo"], () => client.Send(new { cmd = "remove_undo", id = undo }));
        }
    }

    private void OnFilesDone(JsonElement m)
    {
        string kind = m.Str("kind") ?? "";
        if (kind is "remove" or "remove_undo") return;   // (the activity card says it, with its Undo)
        int ok = (int)m.Num("ok_count"), failed = (int)m.Num("failed_count");
        if (kind == "lyrics")
        {
            string done = loc.Format("lyr.done", ok, (int)m.Num("synced"));
            if ((int)m.Num("had") > 0) done += " · " + loc.Format("lyr.done_had", (int)m.Num("had"));
            if ((int)m.Num("missing") > 0) done += " · " + loc.Format("lyr.done_missing", (int)m.Num("missing"));
            if (failed > 0) done += " · " + loc.Format("tools.failed", failed, "");
            ShowToast(done.TrimEnd(' ', ':'));
            return;
        }
        string text = kind == "organize_back"
            ? ok == 0 && failed == 0 ? loc["tools.back_nothing"] : loc.Format("tools.moved_back", ok)
            : kind == "organize"
            ? ok == 0 && failed == 0 ? loc["tools.organize_nothing"] : loc.Format(m.Bool("copy") ? "tools.copied" : "tools.moved", ok)
            : loc.Format("tools.cleaned", ok, (int)m.Num("removed"), (int)m.Num("tidied"));
        if ((int)m.Num("skipped") > 0) text += " · " + loc.Format("tools.skipped_playing", (int)m.Num("skipped"));
        if (failed > 0)
        {
            string detail = m.Arr("failures").Select(f => f.Str("error") ?? "").FirstOrDefault() ?? "";
            text += " · " + loc.Format("tools.failed", failed, detail);
            sound.Play(UiSound.Error);
        }
        ShowToast(text);
    }

    // ---- renaming and moving

    private void OrganizeAllAsk()
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        organizeUrls = null;
        organizeAll = true;
        client.Send(new { cmd = "organize_preview", all = true, limit = 5000 });
    }

    void HtpcPlayer.Controls.Desktop.IDesktopHost.OrganizeAsk(IReadOnlyList<string>? urls)
    {
        if (urls == null) { OrganizeAllAsk(); return; }
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        if (urls.Count == 0) { ShowToast(loc["tools.organize_nothing"]); return; }
        organizeUrls = urls.ToList();
        organizeAll = false;
        client.Send(new { cmd = "organize_preview", urls, limit = 5000 });
    }

    bool HtpcPlayer.Controls.Desktop.IDesktopHost.CanOrganize => client.IsLocal;

    private bool wantMoveBack;

    /// <summary>Music moved into place, moved back where it was: the runs are asked for, then chosen from.</summary>
    private void MoveBackAsk()
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        wantMoveBack = true;   // (the answer, moves_history, opens the choices)
        client.Send(new { cmd = "moves_history" });
    }

    void HtpcPlayer.Controls.Desktop.IDesktopHost.MoveBackAsk() => MoveBackAsk();

    /// <summary>"Move back: the last move (12 songs, today 14:02) · the last 3 moves · every move": newest first.</summary>
    private void ShowMoveBackChoices(JsonElement m)
    {
        List<(int Index, string When, int Count, string From)> runs = m.Arr("runs")
            .Select(r => ((int)r.Num("index"), r.Str("when") ?? "", (int)r.Num("count"), r.Str("from") ?? "")).ToList();
        List<(string Label, string Detail, Action Run)> choices = new();
        for (int i = 0; i < Math.Min(runs.Count, 8); i++)
        {
            var r = runs[i];
            int songs = runs.Take(i + 1).Sum(x => x.Count);
            string label = i == 0 ? loc.Format("tools.back_last", r.Count, r.When) : loc.Format("tools.back_since", i + 1, songs, r.When);
            int index = r.Index;
            choices.Add((label, r.From, () => client.Send(new { cmd = "organize_back", index })));
        }
        if (runs.Count > 1)
            choices.Add((loc.Format("tools.back_all", runs.Count, runs.Sum(x => x.Count)), "", () => client.Send(new { cmd = "organize_back", all = true })));
        // moves made before they were written down: back to where a library backup had the songs
        foreach (BackupInfo backup in LibraryBackup.All(config).OrderByDescending(b => b.When).Take(6))
        {
            string path = backup.Path;
            choices.Add((loc.Format("tools.back_backup", backup.When.ToString("yyyy-MM-dd HH:mm")), loc.Format("tools.back_backup_songs", backup.Songs),
                () => client.Send(new { cmd = "organize_back_backup", path })));
        }
        if (choices.Count == 0)
        {
            ShowToast(loc["tools.back_none"]);
            return;
        }
        if (DesktopVisible)
        {
            desktopWindow!.AskMoveBack(loc["tools.back_title"], choices);
            return;
        }
        List<PopupItem> items = new() { new PopupItem { Label = loc["tools.cancel"], Activate = () => { } } };
        foreach (var c in choices) items.Add(new PopupItem { Label = c.Label, Value = () => c.Detail, Activate = c.Run });
        menuPopup.Show(loc["tools.back_title"], items);
        RefreshHints();
    }

    /// <summary>Organizes every song of one category (its own root, pattern and rules), after the usual question.</summary>
    private void OrganizeCategoryAsk(string category)
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        List<string> urls = library.AllTracks.Where(t => t.Category == category).Select(t => t.Url).ToList();
        if (urls.Count == 0) { ShowToast(loc["tools.organize_nothing"]); return; }
        organizeUrls = urls;
        organizeAll = false;
        client.Send(new { cmd = "organize_preview", urls, limit = 5000 });
    }

    /// <summary>"Move 24 songs into D:\Music?" with the first new places, Cancel first (a quick A never moves anything).</summary>
    private void ShowOrganizeQuestion(JsonElement m)
    {
        int moving = (int)m.Num("moving");
        if (moving == 0)
        {
            ShowToast(loc["tools.organize_nothing"]);
            return;
        }
        string root = m.Str("root") ?? "";
        bool copy = m.Bool("copy");
        void Go()
        {
            if (organizeAll) client.Send(new { cmd = "organize", all = true });
            else if (organizeUrls != null) client.Send(new { cmd = "organize", urls = organizeUrls });
        }
        if (DesktopVisible)
        {
            // asked in the desktop window: every move listed, each one ticked; untick to leave it where it is
            List<(string From, string To)> moves = m.Arr("items").Select(item => (item.Str("from") ?? "", item.Str("to") ?? "")).Where(x => x.Item1.Length > 0).ToList();
            if (moves.Count == moving)
            {
                HashSet<int> chosen = new(Enumerable.Range(0, moves.Count));
                string Shown(string to) => to.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? to[root.Length..].TrimStart('\\', '/') : to;
                List<PopupItem> rows = new()
                {
                    new PopupItem
                    {
                        Label = loc[copy ? "tools.organize_go_copy" : "tools.organize_go"], Value = () => loc.Format("tools.organize_count", chosen.Count, moves.Count),
                        Activate = () =>
                        {
                            if (chosen.Count == 0) return;
                            client.Send(new { cmd = "organize", urls = chosen.OrderBy(i => i).Select(i => moves[i].From).ToList() });
                        },
                    },
                    new PopupItem { Label = loc["tools.pick_all"], KeepOpen = true, Activate = () => { for (int i = 0; i < moves.Count; i++) chosen.Add(i); } },
                    new PopupItem { Label = loc["tools.pick_none"], KeepOpen = true, Activate = () => chosen.Clear() },
                };
                for (int i = 0; i < moves.Count; i++)
                {
                    int n = i;
                    rows.Add(new PopupItem
                    {
                        Label = Path.GetFileName(moves[n].From) + "   →   " + Shown(moves[n].To),
                        Value = () => chosen.Contains(n) ? "✓" : "",
                        KeepOpen = true,
                        Activate = () => { if (!chosen.Remove(n)) chosen.Add(n); },
                    });
                }
                string heading = loc.Format(copy ? "tools.organize_ask_copy" : "tools.organize_ask", moving) + (root.Length > 0 ? "  ·  " + root : "");
                desktopWindow!.ShowMenu(heading, rows, 0);
                return;
            }
            List<string> places = m.Arr("items").Take(8).Select(item =>
            {
                string to = item.Str("to") ?? "";
                return to.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? to[root.Length..].TrimStart('\\', '/') : to;
            }).ToList();
            if (moving > 8) places.Add(loc.Format("tools.and_more", moving - 8));
            string question = loc.Format(copy ? "tools.organize_ask_copy" : "tools.organize_ask", moving);
            if ((int)m.Num("skipped") > 0) question += " · " + loc.Format("tools.skipped_playing", (int)m.Num("skipped"));
            desktopWindow!.AskOrganize(question, root, places, loc[copy ? "tools.organize_go_copy" : "tools.organize_go"], Go);
            return;
        }
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.cancel"], Activate = () => { } },
            new PopupItem
            {
                Label = loc[copy ? "tools.organize_go_copy" : "tools.organize_go"],
                Value = () => root,
                Activate = Go,
            },
        };
        foreach (JsonElement item in m.Arr("items").Take(8))
        {
            string from = item.Str("from") ?? "", to = item.Str("to") ?? "";
            string shown = to.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? to[root.Length..].TrimStart('\\', '/') : to;
            items.Add(new PopupItem { Label = "→  " + shown, Value = () => Path.GetFileName(from), KeepOpen = true, Activate = () => { } });
        }
        if (moving > 8) items.Add(new PopupItem { Label = loc.Format("tools.and_more", moving - 8), KeepOpen = true, Activate = () => { } });
        string title = loc.Format(copy ? "tools.organize_ask_copy" : "tools.organize_ask", moving);
        if ((int)m.Num("skipped") > 0) title += " · " + loc.Format("tools.skipped_playing", (int)m.Num("skipped"));
        menuPopup.Show(title, items);
        RefreshHints();
    }

    // ---- MusicBrainz

    /// <summary>Why a lookup failed, in words.</summary>
    private string MbErrorText(string error) => error switch
    {
        "discogs_token" => loc["review.discogs_token_needed"],
        "acoustid_key" => loc["tags.by_sound_no_key"],
        "fpcalc" => loc["picker.no_fpcalc"],
        "acoustid_none" => loc["tags.by_sound_none"],
        "release_not_found" => loc["tools.mb_not_found"],
        _ => loc.Format("tools.mb_error", error),
    };

    private void ShowMbCandidates(JsonElement m)
    {
        string groupId = m.Str("group_id") ?? "";
        if (desktopWindow != null && DesktopVisible)
        {
            desktopWindow.ShowReleasePicker(m, false, groupId);   // (the desktop's picker: "other releases" from a preview comes back to it)
            return;
        }
        string artist = m.Str("artist") ?? "", album = m.Str("album") ?? "";
        string source = m.Str("source") ?? "musicbrainz";
        int count = (int)m.Num("count"), remaining = (int)m.Num("remaining");
        List<PopupItem> items = new();
        foreach (JsonElement c in m.Arr("candidates"))
        {
            string id = c.Str("id") ?? "";
            string year = (c.Str("date") ?? "").Length >= 4 ? c.Str("date")![..4] : "";
            string details = string.Join(" · ", new[]
            {
                year, c.Str("type") ?? "", c.Str("format") ?? "", c.Str("country") ?? "",
                loc.Format("tools.mb_tracks", (int)c.Num("tracks")), c.Str("label") ?? "",
            }.Where(s => s.Length > 0));
            items.Add(new PopupItem
            {
                Label = (c.Str("title") ?? "") + (c.Str("artist") is { Length: > 0 } who ? "  —  " + who : ""),
                Value = () => details,
                Activate = () =>
                {
                    ShowToast(loc["tools.mb_loading"]);
                    client.Send(new { cmd = "mb_choose", group_id = groupId, release_id = id });
                },
            });
        }
        if (items.Count == 0) items.Add(new PopupItem { Label = loc["tools.mb_none"], KeepOpen = true, Activate = () => { } });
        items.Add(new PopupItem
        {
            Label = loc["tools.mb_search_other"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.mb_search_artist"], artist, newArtist =>
                ((IScreenHost)this).ShowTextEntry(loc["tools.mb_search_album"], album, newAlbum =>
                    client.Send(new { cmd = "mb_search", group_id = groupId, artist = newArtist.Trim(), album = newAlbum.Trim(), source }),
                    null, () => client.Send(new { cmd = "mb_skip", group_id = groupId })),
                null, () => client.Send(new { cmd = "mb_skip", group_id = groupId })),
        });
        if (source == "musicbrainz")
        {
            string otherMethod = (m.Str("method") ?? "tags") == "fingerprint" ? "tags" : "fingerprint";
            items.Add(new PopupItem
            {
                Label = loc["picker.method_" + (otherMethod == "tags" ? "tags" : "sound")],
                Activate = () => client.Send(new { cmd = "mb_search", group_id = groupId, artist, album, source, method = otherMethod }),
            });
        }
        // the same album on the other sources, or a link to the release
        foreach (string other in new[] { "musicbrainz", "vgmdb", "discogs" }.Where(x => x != source))
        {
            string o = other;
            items.Add(new PopupItem { Label = loc["review.search_" + o], Activate = () => client.Send(new { cmd = "mb_search", group_id = groupId, artist, album, source = o }) });
        }
        items.Add(new PopupItem
        {
            Label = loc["review.source_link"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["review.source_link"].TrimEnd('…'), "", link =>
            {
                if (link.Trim().Length == 0) { client.Send(new { cmd = "mb_skip", group_id = groupId }); return; }
                ShowToast(loc["tools.mb_loading"]);
                client.Send(new { cmd = "mb_choose", group_id = groupId, release_id = link.Trim() });
            }, null, () => client.Send(new { cmd = "mb_skip", group_id = groupId })),
        });
        items.Add(new PopupItem { Label = loc["tools.mb_skip"], IsBack = true, Activate = () => client.Send(new { cmd = "mb_skip", group_id = groupId }) });
        if (remaining > 0) items.Add(new PopupItem { Label = loc.Format("tools.mb_stop", remaining), Activate = () => client.Send(new { cmd = "mb_cancel" }) });

        mbAsked = true;
        string title = loc["review.source_" + source] + " · " + loc.Format("tools.mb_title", artist, album, count);
        if (m.Bool("unsure")) title = loc["tools.mb_unsure"] + " · " + title;
        menuPopup.Show(title, items);
        RefreshHints();
    }

    private void ShowMbPreview(JsonElement m)
    {
        m = m.Clone();   // kept by the menu's actions (the song details come back to it)
        string groupId = m.Str("group_id") ?? "";
        JsonElement rel = m.Obj("release") ?? default;
        int matched = (int)m.Num("matched"), total = (int)m.Num("total"), remaining = (int)m.Num("remaining");
        bool cover = m.Bool("cover");
        List<JsonElement> songs = m.Arr("items").ToList();
        int changing = songs.Count(s => s.Obj("changes") is JsonElement c && c.EnumerateObject().Any());

        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tools.mb_apply"],
                Value = () => loc.Format("tools.mb_apply_sub", matched, total) + (cover ? " · " + loc["tools.mb_with_cover"] : ""),
                Activate = () => client.Send(new { cmd = "mb_apply", group_id = groupId }),
            },
        };
        foreach (JsonElement song in songs)
        {
            JsonElement changes = song.Obj("changes") ?? default;
            JsonElement old = song.Obj("old") ?? default;
            List<string> keys = changes.ValueKind == JsonValueKind.Object ? changes.EnumerateObject().Select(p => p.Name).ToList() : new();
            string number = song.Str("number") ?? "";
            string name = song.Str("name") ?? "";
            string newTitle = changes.Str("title") ?? name;
            string label = (number.Length > 0 ? number + ".  " : "") + (newTitle != name ? name + "  →  " + newTitle : name);
            string value = keys.Count == 0 ? loc["tools.mb_same"] : string.Join(", ", keys.Take(4).Select(k => loc["tags." + k].ToLowerInvariant())) + (keys.Count > 4 ? " +" + (keys.Count - 4) : "");
            items.Add(new PopupItem
            {
                Label = label,
                Value = () => value,
                Activate = keys.Count == 0 ? () => { } : () => ShowMbSongChanges(name, keys, changes, old, m),
                KeepOpen = keys.Count == 0,
            });
        }
        List<string> unmatched = m.Arr("unmatched").Select(u => u.GetString() ?? "").ToList();
        if (unmatched.Count > 0)
            items.Add(new PopupItem { Label = loc.Format("tools.mb_unmatched", unmatched.Count), Value = () => string.Join(", ", unmatched.Take(3)), KeepOpen = true, Activate = () => { } });
        if (mbLastCandidates is JsonElement last)
            items.Add(new PopupItem { Label = loc["tools.mb_other"], Activate = () => ShowMbCandidates(last) });
        items.Add(new PopupItem { Label = loc["tools.mb_skip"], IsBack = true, Activate = () => client.Send(new { cmd = "mb_skip", group_id = groupId }) });
        if (remaining > 0) items.Add(new PopupItem { Label = loc.Format("tools.mb_stop", remaining), Activate = () => client.Send(new { cmd = "mb_cancel" }) });

        string date = rel.ValueKind == JsonValueKind.Object ? rel.Str("date") ?? "" : "";
        string type = rel.ValueKind == JsonValueKind.Object ? rel.Str("type") ?? "" : "";
        string title = loc.Format("tools.mb_preview_title", rel.Str("artist") ?? "", rel.Str("title") ?? "",
                                  string.Join(", ", new[] { date.Length >= 4 ? date[..4] : "", type, rel.Str("label") ?? "" }.Where(s => s.Length > 0)));
        if (changing == 0) title += " · " + loc["tools.mb_all_same"];
        mbAsked = true;
        menuPopup.Show(title, items);
        RefreshHints();
    }

    /// <summary>One song's changes, field by field (old → new); back returns to the album's preview.</summary>
    private void ShowMbSongChanges(string name, List<string> keys, JsonElement changes, JsonElement old, JsonElement preview)
    {
        JsonElement keep = preview;
        List<PopupItem> items = keys.Select(k =>
        {
            string before = old.Str(k) ?? "", after = changes.Str(k) ?? "";
            return new PopupItem
            {
                Label = loc["tags." + k],
                Value = () => (before.Length == 0 ? "∅" : before) + "  →  " + after,
                KeepOpen = true,
                Activate = () => { },
            };
        }).ToList();
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowMbPreview(keep) });
        menuPopup.Show(name, items);
        RefreshHints();
    }

    private void OnMbDone(JsonElement m)
    {
        int applied = (int)m.Num("applied"), skipped = (int)m.Num("skipped"), unsure = (int)m.Num("unsure");
        mbLastCandidates = null;
        if (mbAsked && menuPopup.IsOpen) menuPopup.Close();
        mbAsked = false;
        string text = loc.Format("tools.mb_done", applied);
        if (skipped > 0) text += " · " + loc.Format("tools.mb_done_skipped", skipped);
        if (unsure > 0) text += " · " + loc.Format("tools.mb_done_unsure", unsure);
        ShowToast(text);
    }

    // ================================================================ lyrics from the internet

    private string SaveAsName(string mode) => loc["lyr.save_" + (mode is "embed" or "both" ? mode : "lrc")];

    private static string NextSaveAs(string mode, int d)
    {
        string[] modes = { "lrc", "embed", "both" };
        return modes[Wrap(Math.Max(Array.IndexOf(modes, mode), 0), modes.Length, d)];
    }

    /// <summary>Many songs: how to save (the setting, changeable here with ← →), only the songs without lyrics or all, then go.</summary>
    private void LyricsManyMenu(List<string> urls, string? saveAs = null, bool replace = false)
    {
        string mode = saveAs ?? config.LyricsSaveAs;
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc.Format("lyr.find_go", urls.Count),
                Activate = () => client.Send(new { cmd = "lyrics_find", urls, save_as = mode, replace }),
            },
            new PopupItem
            {
                Label = loc["lyr.save_as"],
                Value = () => SaveAsName(mode),
                KeepOpen = true,
                Change = d => { mode = NextSaveAs(mode, d); },
                Activate = () => { mode = NextSaveAs(mode, 1); },
            },
            new PopupItem
            {
                Label = loc["lyr.replace"],
                Value = () => OnOff(replace),
                KeepOpen = true,
                Change = _ => replace = !replace,
                Activate = () => replace = !replace,
            },
        };
        menuPopup.Show(loc["lyr.find_many"], items);
        RefreshHints();
    }

    /// <summary>Every version found for one song: pick one, then how to save it.</summary>
    private void ShowLyricsResults(JsonElement m)
    {
        m = m.Clone();
        string url = m.Str("url") ?? "";
        List<JsonElement> found = m.Arr("items").ToList();
        if (found.Count == 0)
        {
            ShowToast(loc["lyr.none"]);
            return;
        }
        int syncedCount = found.Count(f => f.Bool("synced"));
        ShowToast(loc.Format("lyr.found_count", found.Count, syncedCount));
        List<PopupItem> items = found.Select(f =>
        {
            string text = f.Str("text") ?? "";
            string kind = loc[f.Bool("synced") ? "lyr.synced" : "lyr.plain"];
            return new PopupItem
            {
                Label = (f.Str("source_name") ?? "") + " · " + kind,
                Value = () => f.Str("preview") ?? "",
                Activate = () => AskLyricsSave(url, text, m),
            };
        }).ToList();
        menuPopup.Show(loc.Format("lyr.results_title", m.Str("title") ?? ""), items);
        RefreshHints();
    }

    bool Controls.Desktop.IDesktopHost.LyricsCanEmbed => client.IsLocal;

    void Controls.Desktop.IDesktopHost.SaveLyricsText(string url, string text, string saveAs, Action saved)
    {
        if (!client.IsLocal)
        {
            SaveLrcBeside(url, text, saved);
            return;
        }
        client.Send(new { cmd = "lyrics_save", url, text, save_as = saveAs is "embed" or "both" ? saveAs : "lrc" });   // (the engine says when it's saved)
        saved();
    }

    /// <summary>MusicBee's mode: a .lrc next to the song (the old one kept as .lrc.bak).</summary>
    private void SaveLrcBeside(string url, string text, Action saved)
    {
        try
        {
            string path = Path.ChangeExtension(url, ".lrc");
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.WriteAllText(path, text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n", new System.Text.UTF8Encoding(false));
            ShowToast(loc["sync.saved"]);
            client.Send(new { cmd = "get_lyrics", url });
            saved();
        }
        catch (Exception ex)
        {
            ShowToast(loc.Format("sync.save_failed", ex.Message));
        }
    }

    void IScreenHost.SaveEditedLyrics(string url, string text, Action saved)
    {
        if (!client.IsLocal)
        {
            // MusicBee's mode: a .lrc next to the song (the old one kept as .lrc.bak)
            try
            {
                string path = Path.ChangeExtension(url, ".lrc");
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.WriteAllText(path, text.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n", new System.Text.UTF8Encoding(false));
                ShowToast(loc["sync.saved"]);
                client.Send(new { cmd = "get_lyrics", url });
                saved();
            }
            catch (Exception ex)
            {
                ShowToast(loc.Format("sync.save_failed", ex.Message));
            }
            return;
        }
        string[] modes = { "lrc", "embed", "both" };
        List<PopupItem> items = modes.Select(mode => new PopupItem
        {
            Label = SaveAsName(mode),
            Value = () => mode == config.LyricsSaveAs ? loc["lyr.default"] : "",
            Activate = () =>
            {
                client.Send(new { cmd = "lyrics_save", url, text, save_as = mode });
                saved();
            },
        }).ToList();
        items.Add(new PopupItem { Label = loc["sync.keep"], IsBack = true, Activate = () => { } });
        menuPopup.Show(loc["lyr.save_how"], items, Math.Max(0, Array.IndexOf(modes, config.LyricsSaveAs)));
        RefreshHints();
    }

    private void AskLyricsSave(string url, string text, JsonElement results)
    {
        PopupItem Save(string mode) => new()
        {
            Label = SaveAsName(mode),
            Value = () => mode == config.LyricsSaveAs ? loc["lyr.default"] : "",
            Activate = () => client.Send(new { cmd = "lyrics_save", url, text, save_as = mode }),
        };
        List<PopupItem> items = new() { Save("lrc"), Save("embed"), Save("both") };
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowLyricsResults(results) });
        menuPopup.Show(loc["lyr.save_how"], items);
        RefreshHints();
    }

    private void LyricsSourcesMenu(int selected = 0)
    {
        List<string> order = (config.LyricsSources ?? new()).Where(s => LyricsFinder.AllSources.Contains(s)).ToList();
        foreach (string s in LyricsFinder.AllSources) if (!order.Contains(s)) order.Add(s);
        config.LyricsSources = order;
        List<PopupItem> items = new();
        for (int i = 0; i < order.Count; i++)
        {
            int at = i;
            string id = order[i];
            items.Add(new PopupItem
            {
                Label = (i + 1) + ".  " + LyricsFinder.SourceName(id),
                Value = () => config.LyricsSourcesOff.Contains(id) ? loc["value.off"] : "✓",
                Activate = () =>
                {
                    if (!config.LyricsSourcesOff.Remove(id)) config.LyricsSourcesOff.Add(id);
                    config.Save();
                    LyricsSourcesMenu(at);
                },
                // ← → move it earlier or later in the order
                Change = d =>
                {
                    int to = Math.Clamp(at + (d < 0 ? -1 : 1), 0, order.Count - 1);
                    if (to == at) return;
                    order.RemoveAt(at);
                    order.Insert(to, id);
                    config.Save();
                    LyricsSourcesMenu(to);
                },
            });
        }
        items.Add(new PopupItem { Label = loc["lyr.sources_help"], KeepOpen = true, Activate = () => ShowToast(loc["lyr.sources_help_text"]) });
        menuPopup.Show(loc["lyr.sources"], items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    /// <summary>A key or ID typed in (shown hidden: only its last 4 letters).</summary>
    private void KeyRow(string label, Func<string?> get, Action<string?> set) =>
        AddRow(label, () => string.IsNullOrWhiteSpace(get()) ? loc["value.none"] : "••••" + get()![^Math.Min(4, get()!.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc[label], get() ?? "", text =>
            {
                set(text.Trim().Length == 0 ? null : text.Trim());
                config.Save();
                RefreshSettings();
            }));

    // ================================================================ settings › Tags and files

    private void BuildTagToolSettings()
    {
        if (AppMode.Movies) return;
        BeginCategory("settings.cat.tagfiles");
        AddRow("genres.menu", () => "…", null, GenreCleanupMenu);   // (both players: the tags are written by either)
        // the music source plugins (Soulseek...): their Find music menu
        foreach (PluginInfo source in SourcePlugins)
        {
            PluginInfo p = source;
            AddRow(loc.Format("source.open", p.Manifest.Name), () => sources.TryGetValue(p.Manifest.Id, out MusicSource? s) ? SourceStateText(s) : "…", null, () => OpenSource(p, ""));
        }
        if (!IsStandalone)
        {
            AddRow("tools.need_standalone_row", () => "", null, () => SwitchPlayerMode("standalone"));
            return;
        }
        AddRow("tags.custom", () => config.CustomTags.Count == 0 ? loc["value.none"] : string.Join(", ", config.CustomTags), null, CustomTagsMenu);
        AddRow("tools.clean_auto", () => loc["tools.clean_auto_" + config.CleanAuto], d =>
        {
            string[] modes = { "off", "new", "edited" };
            config.CleanAuto = modes[Wrap(Math.Max(Array.IndexOf(modes, config.CleanAuto), 0), modes.Length, d)];
        });
        AddRow("tools.mb_mode", () => loc[config.MbConfirm ? "tools.mode_confirm" : "tools.mode_auto"], _ => config.MbConfirm = !config.MbConfirm);
        // which sites the tags may come from (off: the lookup skips them and goes to the next one)
        foreach ((string id, string label) in new[] { ("musicbrainz", "tools.source_musicbrainz"), ("vgmdb", "tools.source_vgmdb"), ("discogs", "tools.source_discogs") })
        {
            string site = id;
            AddRow(label, () => OnOff(!config.TagSourcesOff.Contains(site, StringComparer.OrdinalIgnoreCase)), _ =>
            {
                if (config.TagSourcesOff.RemoveAll(s => string.Equals(s, site, StringComparison.OrdinalIgnoreCase)) == 0) config.TagSourcesOff.Add(site);
            });
        }
        AddRow("tools.organize_move", () => loc[config.OrganizeMove ? "tools.move" : "tools.copy"], _ => config.OrganizeMove = !config.OrganizeMove);
        AddRow("tools.organize_all", () => "…", null, OrganizeAllAsk);
        AddRow("tools.back", () => "…", null, MoveBackAsk);
        AddRow("remove.list", () => "…", null, RemovedListAsk);
        AddRow("remove.folder", () => Shorten(RemovedFolderShown(), 46), null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["remove.folder"], config.RemovedFolder, text =>
            {
                config.RemovedFolder = text.Trim();
                config.Save();
                RefreshSettings();
            }));
        AddRow("tools.open_folder_with", () => loc[config.OpenFolderWith == "app" ? "tools.open_in_app" : "tools.open_in_explorer"],
               _ => config.OpenFolderWith = config.OpenFolderWith == "app" ? "explorer" : "app");

        // ---- unwanted tags
        BeginSub("settings.sub.unwanted");
        AddRow("tools.unwanted_list", () => loc.Format("tools.count", UnwantedNow().Count), null, () => UnwantedMenu());
        AddRow("tools.unwanted_add", () => "…", null, AddUnwantedFields);
        AddRow("tools.unwanted_import", () => "…", null, ImportMp3tagAction);
        AddRow("tools.unwanted_classical", () => loc.Format("tools.count", UnwantedClassicalNow().Count), null, () => UnwantedClassicalMenu());
        AddRow("tools.unwanted_id3v1", () => OnOff(config.CleanId3v1), _ => config.CleanId3v1 = !config.CleanId3v1);
        AddRow("tools.unwanted_reset", () => "…", null, () =>
        {
            config.UnwantedTags = null;
            config.UnwantedTagsExtra.Clear();
            config.Save();
            ShowToast(loc["tools.unwanted_reset_done"]);
            RefreshSettings();
        });

        // ---- tidy-ups
        BeginSub("settings.sub.tidy");
        AddRow("tools.tidy_year", () => OnOff(config.TidyYear), _ => config.TidyYear = !config.TidyYear);
        AddRow("tools.tidy_spaces", () => OnOff(config.TidySpaces), _ => config.TidySpaces = !config.TidySpaces);
        AddRow("tools.tidy_case", () => OnOff(config.TidyCaseWords), _ => config.TidyCaseWords = !config.TidyCaseWords);
        AddRow("tools.tidy_label", () => OnOff(config.TidyPublisherToLabel), _ => config.TidyPublisherToLabel = !config.TidyPublisherToLabel);
        AddRow("tools.tidy_trim", () => OnOff(config.TidyTrimSpaces), _ => config.TidyTrimSpaces = !config.TidyTrimSpaces);
        AddRow("tools.tidy_numbers", () => OnOff(config.TidyTrackNumbers), _ => config.TidyTrackNumbers = !config.TidyTrackNumbers);
        AddRow("tools.tidy_release_type", () => OnOff(config.TidyReleaseType), _ => config.TidyReleaseType = !config.TidyReleaseType);

        // ---- names and folders
        // each category its own way: where its music goes, how its files are named, its field rules; then what is the same for all
        BeginSub("settings.sub.organize");
        AddHeader("settings.sec.org_modern");
        AddRow("tools.root", RootValue, null, RootMenu);
        AddRow("tools.pattern", () => Shorten(OrganizeExample(config.OrganizePattern), 60), null, () => PatternMenu());
        AddRow("tools.rules", () => loc.Format("tools.count", (config.OrganizeRules ?? new()).Count), null, () => RulesFor("modern"));
        foreach (string category in new[] { "classical", "soundtracks" })
        {
            string c = category;
            AddHeader("settings.sec.org_" + c);
            AddRow("tools.category_root", () => CategoryFolderValue(c, "root"), null, () => CategoryFolderMenu(c, "root"));
            AddRow("tools.category_pattern", () => Shorten(OrganizeExample(CategoryPattern(c), c), 60), null, () => CategoryPatternMenu(c));
            AddRow("tools.rules", () => loc.Format("tools.count", RulesList(c).Count), null, () => RulesFor(c));
            AddRow("tools.organize_category", () => "…", null, () => OrganizeCategoryAsk(c));
        }
        AddHeader("settings.sec.org_all");
        AddRow("tools.organize_move", () => loc[config.OrganizeMove ? "tools.move" : "tools.copy"], _ => config.OrganizeMove = !config.OrganizeMove);
        AddRow("tools.clean_folders", () => OnOff(config.OrganizeCleanFolders), _ => config.OrganizeCleanFolders = !config.OrganizeCleanFolders);
        AddRow("tools.after_edit", () => OnOff(config.OrganizeAfterEdit), _ => config.OrganizeAfterEdit = !config.OrganizeAfterEdit);
        AddRow("tools.organize_all", () => "…", null, OrganizeAllAsk);
        AddRow("tools.back", () => "…", null, MoveBackAsk);

        // ---- categories
        BeginSub("settings.sub.categories");
        AddHeader("settings.sec.cat_folders");
        AddRow("tools.category_folders", () => loc.Format("tools.count", config.FolderCategories.Count), null, () => MusicFoldersMenu());
        foreach (string category in new[] { "classical", "soundtracks" })
        {
            string c = category;
            AddRow("tools.category_inbox_" + c, () => CategoryFolderValue(c, "inbox"), null, () => CategoryFolderMenu(c, "inbox"));
        }
        AddHeader("settings.sec.cat_find");
        AddRow("tools.auto_soundtracks", () => OnOff(config.AutoSoundtracks), _ =>
        {
            config.AutoSoundtracks = !config.AutoSoundtracks;
            config.Save();
            ((IScreenHost)this).ReloadLibrary();
        });
        AddRow("tools.auto_classical", () => OnOff(config.AutoClassical), _ =>
        {
            config.AutoClassical = !config.AutoClassical;
            config.Save();
            ((IScreenHost)this).ReloadLibrary();
        });
        AddRow("settings.lib_tabs", () => loc.Format("settings.lib_tabs_count", TabsShownCount()), null, () => TabsMenu());
        AddHeader("settings.sec.cat_classical");
        AddRow("tools.mb_classical", () => OnOff(config.MbClassical), _ => config.MbClassical = !config.MbClassical);
        AddRow("tools.work_info", () => OnOff(config.WorkInfo), _ => config.WorkInfo = !config.WorkInfo);
        AddRow("tools.discogs_token", () => string.IsNullOrWhiteSpace(config.DiscogsToken) ? loc["value.none"] : "••••" + config.DiscogsToken![^Math.Min(4, config.DiscogsToken.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["tools.discogs_token_title"], config.DiscogsToken ?? "", text =>
            {
                config.DiscogsToken = text.Trim().Length == 0 ? null : text.Trim();
                config.Save();
                RefreshSettings();
            }));
        // naming a song by its sound (fpcalc ships with Lyra; the key is free, from acoustid.org)
        AddRow("settings.acoustid_key", () => string.IsNullOrWhiteSpace(config.AcoustIdKey) ? loc["value.none"] : "••••" + config.AcoustIdKey![^Math.Min(4, config.AcoustIdKey.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["settings.acoustid_key"], config.AcoustIdKey ?? "", text =>
            {
                config.AcoustIdKey = text.Trim().Length == 0 ? null : text.Trim();
                config.Save();
                RefreshSettings();
            }));
        AddHeader("settings.sec.listen");
        AddRow("listen.stats", () => loc["stats.open"], null, ShowStatsTv);
        AddRow("listen.lastfm_scrobble", () => OnOff(config.LastFmScrobble), _ => { config.LastFmScrobble = !config.LastFmScrobble; if (config.LastFmScrobble) LastFmClient.FlushAsync().ConfigureAwait(false); });
        AddRow("listen.lastfm_love", () => OnOff(config.LastFmLove), _ => config.LastFmLove = !config.LastFmLove);
        if (!HtpcPlayer.Core.Listening.LastFmApp.Present)   // (with the app's own key, only the user name and password are asked)
        AddRow("listen.lastfm_key", () => string.IsNullOrWhiteSpace(config.LastFmKey) ? loc["value.none"] : "••••" + config.LastFmKey[^Math.Min(4, config.LastFmKey.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.lastfm_key"], config.LastFmKey, text => { config.LastFmKey = text.Trim(); config.Save(); RefreshSettings(); }));
        if (!HtpcPlayer.Core.Listening.LastFmApp.Present)
        AddRow("listen.lastfm_secret", () => string.IsNullOrWhiteSpace(config.LastFmSecret) ? loc["value.none"] : "••••" + config.LastFmSecret[^Math.Min(4, config.LastFmSecret.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.lastfm_secret"], config.LastFmSecret, text => { config.LastFmSecret = text.Trim(); config.Save(); RefreshSettings(); }));
        AddRow("listen.lastfm_user", () => config.LastFmUser.Length == 0 ? loc["value.none"] : config.LastFmUser, null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.lastfm_user"], config.LastFmUser, text => { config.LastFmUser = text.Trim(); config.Save(); RefreshSettings(); }));
        AddRow("listen.lastfm_account", () => LastFmClient.Connected ? loc["listen.lastfm_signout"] : loc["listen.lastfm_signin"], null, () =>
        {
            if (LastFmClient.Connected) { LastFmClient.SignOut(); RefreshSettings(); return; }
            ((IScreenHost)this).ShowTextEntry(loc["listen.lastfm_password"], "", async text =>
            {
                string problem = await LastFmClient.SignInAsync(config.LastFmUser, text);
                ((IScreenHost)this).ShowToast(problem.Length == 0 ? loc.Format("listen.lastfm_signed", config.LastFmUser) : loc.Format("listen.lastfm_failed", problem));
                RefreshSettings();
            });
        });
        AddRow("listenbrainz.scrobble", () => OnOff(config.ListenBrainzScrobble), _ =>
        {
            config.ListenBrainzScrobble = !config.ListenBrainzScrobble;
            if (config.ListenBrainzScrobble && !ListenBrainzClient.Connected)
            {
                config.ListenBrainzScrobble = false;
                ((IScreenHost)this).ShowTextEntry(loc["listenbrainz.token"], "", async text =>
                {
                    string problem = await ListenBrainzClient.SignInAsync(text);
                    if (problem.Length == 0) { config.ListenBrainzScrobble = true; config.Save(); }
                    ((IScreenHost)this).ShowToast(problem.Length == 0 ? loc.Format("listenbrainz.signed", config.ListenBrainzUser) : loc.Format("listenbrainz.failed", problem));
                    RefreshSettings();
                });
            }
            else if (config.ListenBrainzScrobble) ListenBrainzClient.FlushAsync().ConfigureAwait(false);
        });
        AddRow("listenbrainz.account", () => ListenBrainzClient.Connected ? loc["listenbrainz.signout"] : loc["listenbrainz.signin"], null, () =>
        {
            if (ListenBrainzClient.Connected) { ListenBrainzClient.SignOut(); config.ListenBrainzScrobble = false; config.Save(); RefreshSettings(); return; }
            ((IScreenHost)this).ShowTextEntry(loc["listenbrainz.token"], "", async text =>
            {
                string problem = await ListenBrainzClient.SignInAsync(text);
                ((IScreenHost)this).ShowToast(problem.Length == 0 ? loc.Format("listenbrainz.signed", config.ListenBrainzUser) : loc.Format("listenbrainz.failed", problem));
                RefreshSettings();
            });
        });
        AddRow("listen.discord", () => OnOff(config.DiscordPresence), _ => { config.DiscordPresence = !config.DiscordPresence; if (!config.DiscordPresence) DiscordClient.UpdateAsync("", "", "", false, 0).ConfigureAwait(false); });
        AddRow("listen.discord_format", () => config.DiscordFormat, null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.discord_format"], config.DiscordFormat, text => { config.DiscordFormat = text.Trim().Length > 0 ? text.Trim() : "{albumartist} - {title}"; config.Save(); RefreshSettings(); }));
        AddRow("listen.discord_id", () => string.IsNullOrWhiteSpace(config.DiscordAppId) ? loc["value.none"] : config.DiscordAppId, null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.discord_id"], config.DiscordAppId, text => { config.DiscordAppId = text.Trim(); config.Save(); RefreshSettings(); }));
        AddRow("listen.imgur_id", () => string.IsNullOrWhiteSpace(config.ImgurClientId) ? loc["value.none"] : "••••" + config.ImgurClientId[^Math.Min(4, config.ImgurClientId.Length)..], null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["listen.imgur_id"], config.ImgurClientId, text => { config.ImgurClientId = text.Trim(); config.Save(); RefreshSettings(); }));
        AddRow("listen.artist_header", () => OnOff(config.DesktopArtistHeader), _ => config.DesktopArtistHeader = !config.DesktopArtistHeader);
        AddRow("listen.artist_heart", () => OnOff(config.ArtistPanelHeart), _ => config.ArtistPanelHeart = !config.ArtistPanelHeart);
        AddRow("listen.artist_bio", () => OnOff(config.ArtistPanelBio), _ => config.ArtistPanelBio = !config.ArtistPanelBio);
        AddRow("listen.artist_facts", () => OnOff(config.ArtistPanelFacts), _ => config.ArtistPanelFacts = !config.ArtistPanelFacts);
        AddRow("listen.artist_credits", () => OnOff(config.ArtistPanelCredits), _ => config.ArtistPanelCredits = !config.ArtistPanelCredits);
        AddRow("listen.artist_top", () => OnOff(config.ArtistPanelTop), _ => config.ArtistPanelTop = !config.ArtistPanelTop);
        AddHeader("settings.sec.cat_soundtracks");
        AddRow("tools.st_lookup", () => OnOff(config.SoundtrackLookup), _ => config.SoundtrackLookup = !config.SoundtrackLookup);
        AddRow("tools.st_covers", () => OnOff(config.SoundtrackCovers), _ => config.SoundtrackCovers = !config.SoundtrackCovers);
        AddRow("tools.st_descriptions", () => OnOff(config.SoundtrackDescriptions), _ => config.SoundtrackDescriptions = !config.SoundtrackDescriptions);
        AddRow("tools.st_store", () => loc["tools.st_store_" + (config.SoundtrackStore is "app" or "tags" ? config.SoundtrackStore! : "folder")], d =>
            config.SoundtrackStore = CycleOption(new[] { "folder", "app", "tags" }, config.SoundtrackStore is "app" or "tags" ? config.SoundtrackStore! : "folder", d));

        // ---- soundtrack sources: which sites, in what order, and their keys
        BeginSub("settings.sub.st_sources");
        AddHeader("settings.sec.st_order");
        foreach (string group in Core.Local.SoundtrackInfoLookup.SourceGroups)
        {
            string g = group;
            AddRow("st.src_" + g, () => SoundtrackSourcesValue(g), null, () => SoundtrackSourcesMenu(g, RefreshSettings));
        }
        AddHeader("settings.sec.st_games");
        KeyRow("tools.igdb_id", () => config.IgdbClientId, v => config.IgdbClientId = v);
        KeyRow("tools.igdb_secret", () => config.IgdbClientSecret, v => config.IgdbClientSecret = v);
        KeyRow("tools.steamgriddb_key", () => config.SteamGridDbKey, v => config.SteamGridDbKey = v);
        KeyRow("tools.rawg_key", () => config.RawgKey, v => config.RawgKey = v);
        KeyRow("tools.ss_dev_id", () => config.ScreenScraperDevId, v => config.ScreenScraperDevId = v);
        KeyRow("tools.ss_dev_password", () => config.ScreenScraperDevPassword, v => config.ScreenScraperDevPassword = v);
        KeyRow("tools.ss_user", () => config.ScreenScraperUser, v => config.ScreenScraperUser = v);
        KeyRow("tools.ss_password", () => config.ScreenScraperPassword, v => config.ScreenScraperPassword = v);
        AddRow("tools.launchbox", LaunchBoxValue, null, LaunchBoxAsk);
        AddHeader("settings.sec.st_video");
        KeyRow("tools.tmdb_key", () => config.TmdbKey, v => config.TmdbKey = v);
        KeyRow("tools.tvdb_key", () => config.TvdbKey, v => config.TvdbKey = v);
        KeyRow("tools.tvdb_pin", () => config.TvdbPin, v => config.TvdbPin = v);
        KeyRow("tools.fanart_key", () => config.FanartKey, v => config.FanartKey = v);
        KeyRow("tools.omdb_key", () => config.OmdbKey, v => config.OmdbKey = v);

        // ---- lyrics from the internet
        BeginSub("settings.sub.lyrics_dl");
        AddRow("lyr.auto", () => OnOff(config.LyricsDownload), _ => config.LyricsDownload = !config.LyricsDownload);
        AddRow("lyr.save_as", () => SaveAsName(config.LyricsSaveAs), d => config.LyricsSaveAs = NextSaveAs(config.LyricsSaveAs, d));
        AddRow("lyr.sources", () => loc.Format("tools.count", LyricsFinder.AllSources.Length - config.LyricsSourcesOff.Count), null, () => LyricsSourcesMenu());
        AddRow("lyr.toast", () => OnOff(config.LyricsAutoToast), _ => config.LyricsAutoToast = !config.LyricsAutoToast);
        AddRow("lyr.prefer_synced", () => OnOff(config.LyricsPreferSynced), _ => config.LyricsPreferSynced = !config.LyricsPreferSynced);
        AddRow("lyr.skip_genres", () => string.IsNullOrWhiteSpace(config.LyricsSkipGenres) ? loc["value.none"] : Shorten(config.LyricsSkipGenres, 36), null, () =>
            ((IScreenHost)this).ShowTextEntry(loc["lyr.skip_genres_title"], config.LyricsSkipGenres ?? "", text =>
            {
                config.LyricsSkipGenres = text.Trim();
                config.Save();
                RefreshSettings();
            }));
        AddRow("lyr.retry", () => config.LyricsRetryDays <= 0 ? loc["lyr.retry_never"] : loc.Format("lyr.retry_days", config.LyricsRetryDays), d =>
        {
            int[] days = { 7, 30, 90, 365, 0 };
            config.LyricsRetryDays = days[Wrap(Math.Max(Array.IndexOf(days, config.LyricsRetryDays), 0), days.Length, d)];
        });
        AddRow("lyr.inbox", () => OnOff(config.InboxLyrics), _ => config.InboxLyrics = !config.InboxLyrics);
        AddRow("settings.inbox_booklets", () => OnOff(config.InboxBooklets), _ => config.InboxBooklets = !config.InboxBooklets);
        AddRow("settings.booklets_all", () => "…", null, () => { if (connected) client.Send(new { cmd = "booklets_find", all = true }); });

        // ---- names in other forms
        BeginSub("settings.sub.names");
        AddRow("tools.names_artist", () => FormName(config.NamesArtist), d => config.NamesArtist = NextForm(config.NamesArtist, d));
        AddRow("tools.names_album_artist", () => OnOff(config.NamesAlbumArtistOriginal), _ => config.NamesAlbumArtistOriginal = !config.NamesAlbumArtistOriginal);
        AddRow("tools.names_sort", () => OnOff(config.NamesSort), _ => config.NamesSort = !config.NamesSort);
        AddRow("tools.names_title", () => FormName(config.NamesTitle), d => config.NamesTitle = NextForm(config.NamesTitle, d));
        AddRow("tools.names_album", () => FormName(config.NamesAlbum), d => config.NamesAlbum = NextForm(config.NamesAlbum, d));
        AddRow("tools.names_keep", () => OnOff(config.NamesKeepInTags), _ => config.NamesKeepInTags = !config.NamesKeepInTags);
        AddRow("tools.translate_lang", () => LanguageName(config.TranslateLanguage), d =>
        {
            int at = Array.IndexOf(TranslateLanguages, config.TranslateLanguage);
            config.TranslateLanguage = TranslateLanguages[Wrap(Math.Max(at, 0), TranslateLanguages.Length, d)];
        });
        AddRow("tools.translate_latin", () => OnOff(config.TranslateLatin), _ => config.TranslateLatin = !config.TranslateLatin);

        // ---- MusicBrainz
        BeginSub("settings.sub.musicbrainz");
        AddRow("tools.mb_mode", () => loc[config.MbConfirm ? "tools.mode_confirm" : "tools.mode_auto"], _ => config.MbConfirm = !config.MbConfirm);
        AddRow("tools.mb_fields", () => loc.Format("tools.count", config.MbFields.Count), null, () => MbFieldsMenu());
        AddRow("tools.mb_credits", () => OnOff(config.MbArtistCredits), _ => config.MbArtistCredits = !config.MbArtistCredits);
        AddRow("tools.mb_original_year", () => OnOff(config.MbOriginalYear), _ => config.MbOriginalYear = !config.MbOriginalYear);
        AddRow("tools.mb_full_date", () => OnOff(config.MbFullDate), _ => config.MbFullDate = !config.MbFullDate);
        AddRow("tools.mb_genres", () => OnOff(config.MbGenres), _ => config.MbGenres = !config.MbGenres);
        AddRow("tools.mb_cover", () => OnOff(config.MbCover), _ => config.MbCover = !config.MbCover);
        AddRow("tools.mb_cover_replace", () => OnOff(config.MbCoverReplace), _ => config.MbCoverReplace = !config.MbCoverReplace);
        AddRow("tools.mb_ids", () => OnOff(config.MbIds), _ => config.MbIds = !config.MbIds);

        // ---- the new-music folder
        BeginSub("settings.sub.inbox");
        AddRow("tools.inbox_folder", () => string.IsNullOrWhiteSpace(config.InboxFolder) ? loc["value.none"] : Shorten(config.InboxFolder, 40), null, InboxMenu);
        AddRow("tools.inbox_review", () => loc[config.InboxReview ? "tools.inbox_review_on" : "tools.inbox_review_off"], _ => config.InboxReview = !config.InboxReview);
        AddRow("tools.auto_playlists", () => OnOff(config.AutoPlaylists), _ =>
        {
            config.AutoPlaylists = !config.AutoPlaylists;
            config.Save();
            client.Send(new { cmd = "auto_playlists_now" });
        });
        AddRow("tools.auto_recent_count", () => config.AutoRecentCount.ToString(), d =>
        {
            config.AutoRecentCount = Math.Clamp(config.AutoRecentCount + d * 25, 25, 500);
            config.Save();
            client.Send(new { cmd = "auto_playlists_now" });
        });
        AddRow("tools.drop_review", () => OnOff(config.DropReview), _ => config.DropReview = !config.DropReview);
        AddRow("tools.library_retag", () => loc["value.retag_" + (config.LibraryRetag == "page" ? "page" : "picker")], d =>
            config.LibraryRetag = CycleOption(new[] { "picker", "page" }, config.LibraryRetag == "page" ? "page" : "picker", d));
        AddRow("tools.review_organize", () => OnOff(config.ReviewOrganize), _ => config.ReviewOrganize = !config.ReviewOrganize);
        AddRow("review.open", () => reviewCount > 0 ? loc.Format("review.waiting", reviewCount) : "…", null, () => { config.Save(); OpenReview(); });
        AddRow("settings.review_button_style", () => PillStyleLabel(config.ReviewButtonStyle), d =>
            config.ReviewButtonStyle = CycleOption(PillLook.Styles, config.ReviewButtonStyle, d));
        AddRow("settings.review_button_color", () => PillColorLabel(config.ReviewButtonColor), d =>
            config.ReviewButtonColor = CycleOption(PillLook.Colors, config.ReviewButtonColor, d));
        AddRow("tools.inbox_refused", () => loc["review.refuse_" + (config.InboxRefused is "leave" or "recycle" ? config.InboxRefused : "move")], d =>
        {
            string[] modes = { "move", "leave", "recycle" };
            config.InboxRefused = modes[Wrap(Math.Max(Array.IndexOf(modes, config.InboxRefused), 0), modes.Length, d)];
        });
        AddRow("tools.inbox_watch", () => OnOff(config.InboxWatch), _ => { config.InboxWatch = !config.InboxWatch; SendInboxConfig(); });
        AddRow("tools.inbox_mb", () => OnOff(config.InboxMusicBrainz), _ => config.InboxMusicBrainz = !config.InboxMusicBrainz);
        AddRow("tools.inbox_organize", () => OnOff(config.InboxOrganize), _ => config.InboxOrganize = !config.InboxOrganize);
        AddRow("tools.inbox_clean", () => loc["tools.clean_auto_" + config.CleanAuto], d =>
        {
            string[] modes = { "off", "new", "edited" };
            config.CleanAuto = modes[Wrap(Math.Max(Array.IndexOf(modes, config.CleanAuto), 0), modes.Length, d)];
        });
        AddRow("tools.inbox_check", () => "…", null, () =>
        {
            if (string.IsNullOrWhiteSpace(config.InboxFolder)) { ShowToast(loc["tools.no_inbox"]); return; }
            config.Save();
            client.Send(new { cmd = "inbox_check" });
            ShowToast(loc["tools.inbox_looking"]);
        });
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : "…" + text[^(max - 1)..];

    // ---- unwanted fields

    private List<string> UnwantedNow() => config.UnwantedTags ?? TagTools.DefaultUnwanted.ToList();

    private void UnwantedMenu(int selected = 0)
    {
        List<string> chosen = UnwantedNow();
        HashSet<string> on = new(chosen, StringComparer.OrdinalIgnoreCase);
        List<string> all = TagTools.CommonFields.Concat(config.UnwantedTagsExtra).Concat(chosen)
                                   .Select(f => f.ToUpperInvariant()).Distinct().ToList();
        List<PopupItem> items = new()
        {
            new PopupItem { Label = "＋  " + loc["tools.unwanted_add"], Activate = AddUnwantedFields },
            new PopupItem { Label = "＋  " + loc["tools.unwanted_import"], Activate = ImportMp3tagAction },
            new PopupItem
            {
                Label = loc["tools.unwanted_none"],
                Activate = () => { config.UnwantedTags = new(); config.Save(); UnwantedMenu(2); },
            },
        };
        foreach (string field in all)
        {
            string f = field;
            void Toggle()
            {
                config.UnwantedTags ??= TagTools.DefaultUnwanted.ToList();
                int at = config.UnwantedTags.FindIndex(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) config.UnwantedTags.RemoveAt(at);
                else config.UnwantedTags.Add(f);
                on = new HashSet<string>(config.UnwantedTags, StringComparer.OrdinalIgnoreCase);
            }
            items.Add(new PopupItem
            {
                Label = f,
                Value = () => on.Contains(f) ? "✓" : "",
                KeepOpen = true,
                Change = _ => Toggle(),
                Activate = Toggle,
            });
        }
        menuPopup.Show(loc.Format("tools.unwanted_title", on.Count), items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    private void AddUnwantedFields()
    {
        ((IScreenHost)this).ShowTextEntry(loc["tools.unwanted_add_title"], "", text =>
        {
            List<string> fields = text.Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                      .Select(f => f.ToUpperInvariant()).Where(f => f.Length is > 0 and <= 80).ToList();
            if (fields.Count == 0) return;
            AddUnwanted(fields);
            ShowToast(loc.Format("tools.unwanted_added", fields.Count));
            UnwantedMenu();
        });
    }

    private void AddUnwanted(IEnumerable<string> fields)
    {
        config.UnwantedTags ??= TagTools.DefaultUnwanted.ToList();
        foreach (string f in fields)
        {
            if (!TagTools.CommonFields.Contains(f, StringComparer.OrdinalIgnoreCase) && !config.UnwantedTagsExtra.Contains(f, StringComparer.OrdinalIgnoreCase))
                config.UnwantedTagsExtra.Add(f);
            if (!config.UnwantedTags.Contains(f, StringComparer.OrdinalIgnoreCase)) config.UnwantedTags.Add(f);
        }
        config.Save();
        RefreshSettings();
    }

    /// <summary>The fields of an Mp3tag action's "Remove fields" steps join the list (ticked).</summary>
    private void ImportMp3tagAction()
    {
        PickFile(loc["tools.unwanted_import"], new[] { ".mta" }, path =>
        {
            try
            {
                List<string> fields = TagTools.FieldsFromMp3tagAction(path);
                if (fields.Count == 0) { ShowToast(loc["tools.mta_empty"]); return; }
                AddUnwanted(fields);
                ShowToast(loc.Format("tools.mta_done", fields.Count, Path.GetFileNameWithoutExtension(path)));
            }
            catch (Exception ex)
            {
                ShowToast(loc.Format("tools.mta_failed", ex.Message));
            }
        });
    }

    // ---- names and folders

    /// <summary>What the pattern makes of a sample song (or the one playing, when it is in the library).</summary>
    private string OrganizeExample(string pattern, string category = "modern")
    {
        StoredTrack sample = new() { Path = @"C:\x\song.flac" };
        sample.Tags["title"] = "Wolves";
        sample.Tags["artist"] = "Kanye West";
        sample.Tags["album_artist"] = "Kanye West";
        sample.Tags["album"] = "The Life of Pablo";
        sample.Tags["year"] = "2016";
        sample.Tags["track_no"] = "13";
        sample.Tags["disc_no"] = "1";
        sample.Tags["genre"] = "Hip Hop";
        sample.Tags["release_type"] = "Album";
        sample.Tags["label"] = "GOOD Music";
        if (category == "classical")
        {
            // a movement of a symphony
            sample.Tags["title"] = "Symphony No. 5 in C minor, Op. 67: I. Allegro con brio";
            sample.Tags["artist"] = sample.Tags["album_artist"] = "Wiener Philharmoniker, Carlos Kleiber";
            sample.Tags["composer"] = "Ludwig van Beethoven";
            sample.Tags["work"] = "Symphony No. 5 in C minor, Op. 67";
            sample.Tags["movement_name"] = "Allegro con brio";
            sample.Tags["movement"] = "1";
            sample.Tags["conductor"] = "Carlos Kleiber";
            sample.Tags["album"] = "Beethoven: Symphonies Nos. 5 & 7";
            sample.Tags["year"] = "1975";
            sample.Tags["track_no"] = "1";
            sample.Tags["genre"] = "Classical";
            sample.Tags["label"] = "Deutsche Grammophon";
        }
        else if (category == "soundtracks")
        {
            sample.Tags["title"] = "One-Winged Angel";
            sample.Tags["artist"] = sample.Tags["album_artist"] = "Nobuo Uematsu";
            sample.Tags["album"] = "Final Fantasy VII Original Soundtrack";
            sample.Tags["franchise"] = "Final Fantasy";
            sample.Tags["st_title"] = "Final Fantasy VII";
            sample.Tags["st_type"] = "Game";
            sample.Tags["release_type"] = "Soundtrack";
            sample.Tags["year"] = "1997";
            sample.Tags["track_no"] = "22";
            sample.Tags["disc_no"] = "4";
            sample.Tags["genre"] = "Video Game Music";
            sample.Tags["label"] = "DigiCube";
        }
        try
        {
            string usual = string.IsNullOrWhiteSpace(config.OrganizeRoot) ? config.MusicFolders.FirstOrDefault() ?? @"D:\Music" : config.OrganizeRoot;
            string root = category == "modern" ? usual
                : config.CategoryRoots.GetValueOrDefault(category) is { Length: > 0 } own ? own
                : config.FolderCategories.Where(kv => kv.Value == category).Select(kv => kv.Key).FirstOrDefault() ?? usual;
            TagTools.PatternContext context = new(new NameForms(), RulesList(category));
            return TagTools.TargetPath(root, string.IsNullOrWhiteSpace(pattern) ? TagTools.Patterns[0] : pattern, sample, context);
        }
        catch (Exception ex)
        {
            return "⚠ " + ex.Message;
        }
    }

    private void PatternMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = "✎  " + loc["tools.pattern_own"],
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.pattern_own_title"], config.OrganizePattern, text =>
                {
                    string p = text.Trim();
                    if (p.Length == 0) return;
                    config.OrganizePattern = p;
                    if (!TagTools.Patterns.Contains(p) && !config.OrganizePatterns.Contains(p)) config.OrganizePatterns.Add(p);
                    config.Save();
                    ShowToast(OrganizeExample(p));
                    RefreshSettings();
                }, text => ShowToast(OrganizeExample(text))),
            },
        };
        foreach (string pattern in TagTools.Patterns.Concat(config.OrganizePatterns).Distinct())
        {
            string p = pattern;
            bool own = config.OrganizePatterns.Contains(p);
            items.Add(new PopupItem
            {
                Label = (p == config.OrganizePattern ? "● " : "○ ") + p,
                Value = () => Shorten(OrganizeExample(p), 40),
                Activate = () =>
                {
                    config.OrganizePattern = p;
                    config.Save();
                    RefreshSettings();
                },
                Change = own ? _ =>
                {
                    // ← → on one of the user's own patterns: forget it
                    config.OrganizePatterns.Remove(p);
                    config.Save();
                    PatternMenu();
                } : null,
            });
        }
        items.Add(new PopupItem { Label = loc["tools.pattern_help"], KeepOpen = true, Activate = () => ShowToast(loc["tools.pattern_help_text"]) });
        // what the pattern gives, right there at the top (no separate "preview" row any more)
        items.Insert(0, new PopupItem { Label = loc["tools.pattern_now"], Value = () => Shorten(OrganizeExample(config.OrganizePattern), 54), KeepOpen = true, Activate = () => { } });
        menuPopup.Show(loc["tools.pattern"], items, 1);
        RefreshHints();
    }

    private string RootValue()
    {
        if (!string.IsNullOrWhiteSpace(config.OrganizeRoot)) return Shorten(config.OrganizeRoot, 40);
        string? first = config.MusicFolders.FirstOrDefault();
        return first == null ? loc["value.not_set"] : loc.Format("tools.root_first", Shorten(first, 32));
    }

    private void RootMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.root_choose"], Activate = () => PickFolder(loc["tools.root"], f => { config.OrganizeRoot = f; config.Save(); RefreshSettings(); }) },
            new PopupItem { Label = loc["tools.root_default"], Activate = () => { config.OrganizeRoot = ""; config.Save(); RefreshSettings(); } },
        };
        menuPopup.Show(loc["tools.root"], items);
        RefreshHints();
    }

    /// <summary>A file to open: Windows' own dialog in desktop mode, the TV browser in TV mode.</summary>
    private void PickFile(string title, string[] types, Action<string> chosen)
    {
        if (DesktopVisible)
        {
            string kinds = types.Length > 0 ? string.Join(";", types.Select(t => "*" + t)) : "*.*";
            Microsoft.Win32.OpenFileDialog pick = new() { Title = title, Filter = $"{title} ({kinds})|{kinds}|*.*|*.*" };
            if (pick.ShowDialog(desktopWindow) == true && File.Exists(pick.FileName)) chosen(pick.FileName);
            return;
        }
        if (videoHost == null) { ShowToast(loc["local.no_browser"]); return; }
        videoHost.Browse(title, true, path =>
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) chosen(path);
        }, types.Length > 0 ? types : null);
    }

    private void PickFolder(string title, Action<string> chosen)
    {
        // in desktop mode, Windows' own folder picker: the TV window's browser opened behind the desktop window, where
        // nothing could be picked (the backup folder, the organizing root, the inbox…)
        if (DesktopVisible)
        {
            Microsoft.Win32.OpenFolderDialog pick = new() { Title = title };
            if (pick.ShowDialog(desktopWindow) == true && pick.FolderName.Length > 0)
            {
                string picked = pick.FolderName.TrimEnd('\\');
                if (picked.Length == 2 && picked[1] == ':') picked += "\\";
                chosen(picked);
            }
            return;
        }
        if (videoHost == null) { ShowToast(loc["local.no_browser"]); return; }
        videoHost.Browse(title, false, path =>
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string folder = path.TrimEnd('\\');
            if (folder.Length == 2 && folder[1] == ':') folder += "\\";
            chosen(folder);
        });
    }

    // ---- classical's own list of unwanted tags (the fields classical music uses start unticked)

    private List<string> UnwantedClassicalNow() => config.UnwantedTagsClassical
        ?? UnwantedNow().Where(f => !TagTools.ClassicalKeep.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();

    private void UnwantedClassicalMenu(int selected = 0)
    {
        List<string> chosen = UnwantedClassicalNow();
        HashSet<string> on = new(chosen, StringComparer.OrdinalIgnoreCase);
        List<string> all = TagTools.ClassicalKeep.Concat(TagTools.CommonFields).Concat(config.UnwantedTagsExtra).Concat(chosen)
                                   .Select(f => f.ToUpperInvariant()).Distinct().ToList();
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tools.unwanted_classical_same"],
                Activate = () => { config.UnwantedTagsClassical = null; config.Save(); UnwantedClassicalMenu(0); },
            },
        };
        foreach (string field in all)
        {
            string f = field;
            void Toggle()
            {
                config.UnwantedTagsClassical ??= UnwantedClassicalNow();
                int at = config.UnwantedTagsClassical.FindIndex(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) config.UnwantedTagsClassical.RemoveAt(at);
                else config.UnwantedTagsClassical.Add(f);
                on = new HashSet<string>(config.UnwantedTagsClassical, StringComparer.OrdinalIgnoreCase);
            }
            items.Add(new PopupItem
            {
                Label = f + (TagTools.ClassicalKeep.Contains(f, StringComparer.OrdinalIgnoreCase) ? "  ♪" : ""),
                Value = () => on.Contains(f) ? "✓" : "",
                KeepOpen = true,
                Change = _ => Toggle(),
                Activate = Toggle,
            });
        }
        menuPopup.Show(loc.Format("tools.unwanted_classical_title", on.Count), items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    // ---- categories: each one's root folder, naming pattern and new music folder

    private string CategoryName(string category) => loc["category." + category];

    private void CategoryFolderMenu(string category, string kind)
    {
        // kind: root | inbox
        Dictionary<string, string> map = kind == "root" ? config.CategoryRoots : config.CategoryInbox;
        string title = CategoryName(category) + " · " + loc[kind == "root" ? "tools.root" : "tools.inbox_folder"];
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tools.root_choose"],
                Activate = () => PickFolder(title, f =>
                {
                    map[category] = f;
                    config.Save();
                    if (kind == "inbox") SendInboxConfig();
                    RefreshSettings();
                }),
            },
        };
        if (map.TryGetValue(category, out string? current) && !string.IsNullOrWhiteSpace(current))
            items.Add(new PopupItem
            {
                Label = loc[kind == "root" ? "tools.category_root_default" : "tools.inbox_stop"],
                Activate = () =>
                {
                    map.Remove(category);
                    config.Save();
                    if (kind == "inbox") SendInboxConfig();
                    RefreshSettings();
                },
            });
        menuPopup.Show(title, items);
        RefreshHints();
    }

    private string CategoryFolderValue(string category, string kind)
    {
        Dictionary<string, string> map = kind == "root" ? config.CategoryRoots : config.CategoryInbox;
        if (map.TryGetValue(category, out string? folder) && !string.IsNullOrWhiteSpace(folder)) return Shorten(folder, 40);
        if (kind == "inbox") return loc["value.none"];
        string? first = config.FolderCategories.Where(kv => kv.Value == category).Select(kv => kv.Key).FirstOrDefault();
        return first == null ? loc["tools.category_no_folder"] : loc.Format("tools.root_first", Shorten(first, 32));
    }

    private string CategoryPattern(string category) =>
        config.CategoryPatterns.TryGetValue(category, out string? p) && !string.IsNullOrWhiteSpace(p) ? p : LocalBridge.DefaultPattern(category);

    private void CategoryPatternMenu(string category)
    {
        string[] presets = category == "classical"
            ? new[]
            {
                LocalBridge.DefaultPattern("classical"),
                @"$if2(%composer%,%albumartist%)\$if2(%work%,%album%)\%album% (%year%)\$num(%track%,1). %title%",
                @"$if2(%composer%,%albumartist%)\%album%\$num(%track%,2). %title%",
            }
            : new[]
            {
                LocalBridge.DefaultPattern("soundtracks"),
                @"[%soundtracktype%\]$if2(%franchise%,%albumartist%)\%album%\$num(%track%,2). %title%",
                @"$if2(%soundtrackfor%,%album%)\%album%\$num(%track%,2). %title%",
            };
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = "✎  " + loc["tools.pattern_own"],
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.pattern_own_title"], CategoryPattern(category), text =>
                {
                    if (text.Trim().Length == 0) return;
                    config.CategoryPatterns[category] = text.Trim();
                    config.Save();
                    RefreshSettings();
                }, text => ShowToast(OrganizeExample(text, category))),
            },
        };
        foreach (string preset in presets)
        {
            string p = preset;
            items.Add(new PopupItem
            {
                Label = (p == CategoryPattern(category) ? "● " : "○ ") + p,
                Value = () => Shorten(OrganizeExample(p, category), 40),   // what it gives, beside it
                Activate = () =>
                {
                    config.CategoryPatterns[category] = p;
                    config.Save();
                    RefreshSettings();
                },
            });
        }
        items.Add(new PopupItem { Label = loc["tools.pattern_help"], KeepOpen = true, Activate = () => ShowToast(loc["tools.pattern_help_classical"]) });
        items.Insert(0, new PopupItem { Label = loc["tools.pattern_now"], Value = () => Shorten(OrganizeExample(CategoryPattern(category), category), 54), KeepOpen = true, Activate = () => { } });
        menuPopup.Show(CategoryName(category) + " · " + loc["tools.pattern"], items, 1);
        RefreshHints();
    }

    // ---- field extras ("Album" → "Studio Albums")

    private static readonly string[] RuleFields = { "releasetype", "album", "albumartist", "artist", "genre", "media", "label", "year", "discsubtitle", "title", "soundtracktype", "franchise", "composer" };

    private static string RuleSample(string field) => field.ToLowerInvariant() switch
    {
        "releasetype" => "EP",
        "genre" => "Rock",
        "media" or "mediatype" => "CD",
        "year" => "2016",
        "soundtracktype" => "Game",
        "franchise" => "Final Fantasy",
        "composer" => "Ludwig van Beethoven",
        _ => "Name",
    };

    private string RuleText(FieldRule r) =>
        "%" + r.Field + "%  " + (string.IsNullOrWhiteSpace(r.When) || r.When == "*" ? loc["tools.rule_any"] : "= " + r.When) + "  →  " + r.Becomes;

    private string rulesCategory = "modern";

    /// <summary>A category's own field rules (modern: the usual list), made from its starting ones the first time.</summary>
    private List<FieldRule> RulesList(string category)
    {
        if (category == "modern") return config.OrganizeRules ??= new();
        if (!config.CategoryRules.TryGetValue(category, out List<FieldRule>? list)) config.CategoryRules[category] = list = FieldRule.DefaultsFor(category);
        return list;
    }

    private List<FieldRule> EditedRules
    {
        get => RulesList(rulesCategory);
        set { if (rulesCategory == "modern") config.OrganizeRules = value; else config.CategoryRules[rulesCategory] = value; }
    }

    private void RulesFor(string category)
    {
        rulesCategory = category;
        RulesMenu();
    }

    private void RulesMenu(int selected = 0)
    {
        List<PopupItem> items = new()
        {
            new PopupItem { Label = "＋  " + loc["tools.rule_add"], Activate = AddRule },
            new PopupItem
            {
                Label = loc["tools.rule_preset"],
                Activate = () =>
                {
                    EditedRules = FieldRule.DefaultsFor(rulesCategory);
                    config.Save();
                    RefreshSettings();
                    RulesMenu();
                },
            },
        };
        for (int i = 0; i < EditedRules.Count; i++)
        {
            int at = i;
            FieldRule rule = EditedRules[i];
            string sample = string.IsNullOrWhiteSpace(rule.When) || rule.When == "*" ? RuleSample(rule.Field) : rule.When;
            items.Add(new PopupItem
            {
                Label = RuleText(rule),
                Value = () => sample + " → " + TagTools.Dress(rule.Becomes, sample),
                Activate = () => RuleMenu(at),
            });
        }
        if (EditedRules.Count > 0)
            items.Add(new PopupItem
            {
                Label = loc["tools.rule_clear"],
                Activate = () =>
                {
                    EditedRules.Clear();
                    config.Save();
                    RefreshSettings();
                },
            });
        items.Add(new PopupItem { Label = loc["tools.rule_help"], KeepOpen = true, Activate = () => ShowToast(loc["tools.rule_help_text"]) });
        menuPopup.Show(CategoryName(rulesCategory) + " · " + loc["tools.rules"], items, Math.Min(selected, items.Count - 1));
        RefreshHints();
    }

    private void RuleMenu(int at)
    {
        if (EditedRules == null || at >= EditedRules.Count) return;
        FieldRule rule = EditedRules[at];
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tools.rule_edit"],
                Activate = () => AskRuleResult(rule.Field, rule.When, rule.Becomes, becomes =>
                {
                    rule.Becomes = becomes;
                    config.Save();
                    RulesMenu(at + 2);
                }),
            },
            new PopupItem
            {
                Label = loc["tools.rule_when"],
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.rule_when_title"], rule.When, when =>
                {
                    rule.When = when.Trim();
                    config.Save();
                    RulesMenu(at + 2);
                }),
            },
        };
        if (at > 0)
            items.Add(new PopupItem
            {
                Label = loc["tools.rule_up"],
                Activate = () =>
                {
                    EditedRules.RemoveAt(at);
                    EditedRules.Insert(at - 1, rule);
                    config.Save();
                    RulesMenu(at + 1);
                },
            });
        items.Add(new PopupItem
        {
            Label = loc["tools.rule_remove"],
            Activate = () =>
            {
                EditedRules.RemoveAt(at);
                config.Save();
                RefreshSettings();
                RulesMenu();
            },
        });
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => RulesMenu(at + 2) });
        menuPopup.Show(RuleText(rule), items);
        RefreshHints();
    }

    /// <summary>A new extra, step by step: the field, the value it applies to, what it becomes.</summary>
    private void AddRule()
    {
        void WithField(string field)
        {
            ((IScreenHost)this).ShowTextEntry(loc.Format("tools.rule_when_for", field), "", when =>
                AskRuleResult(field, when.Trim(), "{value}", becomes =>
                {
                    FieldRule rule = new() { Field = field, When = when.Trim(), Becomes = becomes };
                    // a rule for one value goes before the "any value" rules of the same field (the first that fits wins)
                    int any = EditedRules.FindIndex(r => r.Field.Equals(field, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(r.When) || r.When == "*"));
                    if (rule.When.Length > 0 && rule.When != "*" && any >= 0) EditedRules.Insert(any, rule);
                    else EditedRules.Add(rule);
                    config.Save();
                    RefreshSettings();
                    RulesMenu();
                }));
        }
        List<PopupItem> items = RuleFields.Select(f => new PopupItem { Label = "%" + f + "%", Value = () => loc["tools.rule_field_" + f], Activate = () => WithField(f) }).ToList();
        items.Add(new PopupItem
        {
            Label = loc["tools.rule_other_field"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.rule_field_title"], "", f =>
            {
                string field = f.Trim().Trim('%');
                if (field.Length > 0) WithField(field);
            }),
        });
        menuPopup.Show(loc["tools.rule_add"], items);
        RefreshHints();
    }

    private void AskRuleResult(string field, string when, string initial, Action<string> done)
    {
        string sample = string.IsNullOrWhiteSpace(when) || when == "*" ? RuleSample(field) : when;
        ((IScreenHost)this).ShowTextEntry(loc.Format("tools.rule_becomes_title", sample), initial, text =>
        {
            if (text.Trim().Length > 0) done(text.Trim());
        }, text => ShowToast(sample + "  →  " + TagTools.Dress(text, sample)));
    }

    // ---- names in other forms

    private static readonly string[] NameFormsOrder = { "keep", "romanized", "translated" };

    private static readonly string[] TranslateLanguages = { "en", "app", "pt", "es", "fr", "de", "it", "ja", "ko", "zh-CN" };

    private string FormName(string? form) => loc["tools.form_" + (NameFormsOrder.Contains(form) ? form : "keep")];

    private static string NextForm(string? form, int d) =>
        NameFormsOrder[Wrap(Math.Max(Array.IndexOf(NameFormsOrder, form ?? "keep"), 0), NameFormsOrder.Length, d)];

    private string LanguageName(string? code) => code switch
    {
        "app" => loc["tools.lang_app"],
        "en" => "English",
        "pt" => "Português",
        "es" => "Español",
        "fr" => "Français",
        "de" => "Deutsch",
        "it" => "Italiano",
        "ja" => "日本語",
        "ko" => "한국어",
        "zh-CN" => "中文",
        _ => code ?? "en",
    };

    // ---- MusicBrainz

    private void MbFieldsMenu(int selected = 0)
    {
        List<PopupItem> items = new();
        foreach (string key in MbFieldKeys)
        {
            string k = key;
            void Toggle()
            {
                if (!config.MbFields.Remove(k)) config.MbFields.Add(k);
            }
            items.Add(new PopupItem
            {
                Label = loc["tags." + k],
                Value = () => config.MbFields.Contains(k) ? "✓" : "",
                KeepOpen = true,
                Change = _ => Toggle(),
                Activate = Toggle,
            });
        }
        menuPopup.Show(loc["tools.mb_fields"], items, selected);
        RefreshHints();
    }

    // ---- the new-music folder

    private void InboxMenu()
    {
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["tools.inbox_choose"],
                Activate = () => PickFolder(loc["tools.inbox_folder"], f =>
                {
                    if (config.MusicFolders.Any(m => string.Equals(m.TrimEnd('\\'), f.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    {
                        ShowToast(loc["tools.inbox_is_library"]);
                        return;
                    }
                    config.InboxFolder = f;
                    config.Save();
                    SendInboxConfig();
                    RefreshSettings();
                }),
            },
        };
        if (!string.IsNullOrWhiteSpace(config.InboxFolder))
            items.Add(new PopupItem
            {
                Label = loc["tools.inbox_stop"],
                Activate = () =>
                {
                    config.InboxFolder = "";
                    config.Save();
                    SendInboxConfig();
                    RefreshSettings();
                },
            });
        menuPopup.Show(loc["tools.inbox_folder"], items);
        RefreshHints();
    }

    private void SendInboxConfig()
    {
        config.Save();
        if (client.IsLocal) client.Send(new { cmd = "inbox_config" });
    }
}
