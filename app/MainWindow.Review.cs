using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using HtpcPlayer.Controls;
using HtpcPlayer.Core;
using HtpcPlayer.Core.Local;
using HtpcPlayer.Screens;

namespace HtpcPlayer;

// The review of new music (Music Player): each release the new-music folder found, with its MusicBrainz match, its
// cover, its album details and its songs to check or edit, then add, leave for later or refuse. The engine keeps the
// list (LocalBridge.Review.cs); these are the menus.
public partial class MainWindow
{
    private int reviewCount;
    private string reviewView = "list";           // list | release | album | tracks | track:<path> | candidates | cover
    private JsonElement? reviewRelease;           // the release on screen
    private JsonElement? reviewCandidates;
    private readonly List<(string Id, string Label, BitmapSource Image)> reviewCovers = new();
    private readonly List<(string Choice, string Label, BitmapSource Image)> reviewCoverExtras = new();   // the cover now, MusicBrainz's

    private static readonly string[] ReviewAlbumFields = { "album", "album_artist", "year", "genre", "release_type", "label" };
    private static readonly string[] ReviewTrackFields = { "title", "artist", "track_no", "disc_no" };

    IEnumerable<PopupItem> IScreenHost.ReviewItems()
    {
        if (AppMode.Movies || !client.IsLocal || (string.IsNullOrWhiteSpace(config.InboxFolder) && config.CategoryInbox.Count == 0)) return Array.Empty<PopupItem>();
        return new[]
        {
            new PopupItem
            {
                Label = loc["review.open"],
                Value = () => reviewCount > 0 ? loc.Format("review.waiting", reviewCount) : "",
                Activate = OpenReview,
            },
        };
    }

    void IScreenHost.OpenReviewScreen() => OpenReview();

    void IScreenHost.ForceLyrics(string url) => ForceLyrics(url);

    int IScreenHost.RenameArtistEverywhere(string from, string to) => RenameArtistEverywhere(from, to);

    void IScreenHost.CleanTags(IReadOnlyList<string> urls)
    {
        if (urls.Count == 0) return;
        client.Send(new { cmd = "clean_tags", urls = urls.ToList() });
        ShowToast(loc.Format("tools.clean_started", urls.Count));
    }

    void IScreenHost.SetNoLyrics(string url, bool value) => SetNoLyrics(url, value);

    /// <summary>The review screen (full screen); its data come as the engine sends them.</summary>
    private void OpenReview()
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        reviewView = "list";
        if (menuPopup.IsOpen) menuPopup.Close();
        Navigate(ScreenId.Review);
    }

    void IScreenHost.ReviewAction(string action, string id, string? path)
    {
        JsonElement? current = reviewRelease is JsonElement rr && rr.Str("id") == id ? rr : null;
        switch (action)
        {
            case "add" or "add_ready":
                {
                    // asked: added as they are, or moved into place too (the choice is remembered for next time)
                    void Apply(bool organize)
                    {
                        config.ReviewOrganize = organize;
                        config.Save();
                        if (action == "add") client.Send(new { cmd = "review_apply", ids = new[] { id }, organize });
                        else client.Send(new { cmd = "review_apply", organize });
                    }
                    menuPopup.Show(loc[action == "add" ? "review.add_now" : "hint.review_add_ready"], new List<PopupItem>
                    {
                        new() { Label = loc["review.add_only"], Value = () => ReviewOrganize ? "" : "✓", Activate = () => Apply(false) },
                        new() { Label = loc["review.add_organize"], Value = () => ReviewOrganize ? "✓" : "", Activate = () => Apply(true) },
                    });
                    RefreshHints();
                    return;
                }
            case "mb":
                ShowToast(loc["review.mb_searching"]);
                client.Send(new { cmd = "review_search", id });
                return;
            case "clear_mb": client.Send(new { cmd = "review_clear_mb", id }); return;
            case "sources": ShowReviewSources(id); return;
            case "ready" or "new" or "later": client.Send(new { cmd = "review_state", id, state = action }); return;
        }
        if (current is not JsonElement r) return;
        switch (action)
        {
            case "cover": ShowReviewCoverMenu(r); break;
            case "album": ShowReviewAlbum(r); break;
            case "track" when path != null: ShowReviewTrack(r, path); break;
            case "refuse": AskRefuse(r); break;
            case "menu": ShowReviewRelease(r); break;
            case "category":
                {
                    List<PopupItem> choices = new[] { "modern", "classical", "soundtracks" }.Select(c => new PopupItem
                    {
                        Label = loc["category." + c],
                        Value = () => c == (r.Str("category") ?? "modern") ? "✓" : "",
                        Activate = () => client.Send(new { cmd = "review_category", id, category = c }),
                    }).ToList();
                    menuPopup.Show(loc["review.category"], choices);
                    RefreshHints();
                    break;
                }
        }
    }

    private bool retagWaiting;

    /// <summary>Albums of the library, their tags looked up again: they join the review, which opens on them.</summary>
    private void RetagAlbums(IReadOnlyList<string> urls)
    {
        if (!client.IsLocal) { ShowToast(loc["tools.need_standalone"]); return; }
        if (config.LibraryRetag != "page")
        {
            // the release picker, as the tag editor's search (nothing goes to New music)
            if (DesktopVisible) ((Controls.Desktop.IDesktopHost)this).ShowReleaseSearching(loc["review.mb_searching"]);
            else ShowToast(loc["review.retag_looking"]);
            client.Send(new { cmd = "mb_lookup", urls, method = "tags", auto = false });
            return;
        }
        retagWaiting = true;
        client.Send(new { cmd = "review_retag", urls });
        ShowToast(loc["review.retag_looking"]);
    }

    void Controls.Desktop.IDesktopHost.RetagAlbums(IReadOnlyList<string> urls) => RetagAlbums(urls);

    void Controls.Desktop.IDesktopHost.DownloadLyrics(IReadOnlyList<string> urls) => LyricsManyMenu(urls.ToList());


    private DateTime openReviewAfterDrop = DateTime.MinValue;

    /// <summary>Music dropped for review has arrived in it: the review opens where the person is (the desktop mode's
    /// own; the TV screen otherwise, the mini player giving way to it).</summary>
    private void OpenReviewAfterDrop()
    {
        openReviewAfterDrop = DateTime.MinValue;
        if (DesktopVisible)
        {
            if (!desktopWindow!.Review.IsOpen) desktopWindow.OpenReview();
            return;
        }
        if (MiniVisible) ((IScreenHost)this).OpenMainFromMini();
        OpenReview();
    }

    /// <summary>The review's "move into place as they're added" (asked in the review, remembered).</summary>
    private bool ReviewOrganize => config.ReviewOrganize;

    private bool OnReviewMessage(string? type, JsonElement m)
    {
        if (type == "review_count" && (int)m.Num("count") > 0 && DateTime.UtcNow < openReviewAfterDrop)
            Dispatcher.BeginInvoke(new Action(OpenReviewAfterDrop));
        // the desktop mode's review, while open, takes them (no TV menu opens behind it)
        if (type != null && type.StartsWith("review_", StringComparison.Ordinal) && desktopWindow != null && desktopWindow.Review.IsOpen)
        {
            if (type == "review_count") reviewCount = (int)m.Num("count");
            else if (type == "review_list") reviewCount = m.Arr("releases").Count();
            desktopWindow.Review.OnMessage(type, m);
            return true;
        }
        switch (type)
        {
            case "review_count":
                reviewCount = (int)m.Num("count");
                return true;
            case "review_list":
                reviewCount = m.Arr("releases").Count();
                reviewScreen.SetList(m);
                return true;
            case "review_release":
                reviewRelease = m.Clone();
                reviewScreen.SetRelease(m);
                // a field popup open on it shows the new values (the screen shows the rest)
                if (reviewView == "album" || reviewView == "tracks" || reviewView.StartsWith("track:", StringComparison.Ordinal)) ShowReviewView();
                return true;
            case "review_previews":
                reviewScreen.SetPreviews(m);
                return true;
            case "review_candidates":
                reviewCandidates = m.Clone();
                reviewView = "candidates";
                ShowReviewCandidates();
                return true;
            case "review_cover_search_started":
                reviewCovers.Clear();
                ShowToast(loc["review.cover_searching"]);
                return true;
            case "review_cover_candidates":
                foreach (JsonElement c in m.Arr("candidates"))
                {
                    try
                    {
                        BitmapImage image = ImageTools.Decode(Convert.FromBase64String(c.Str("preview") ?? ""), 300);
                        string label = string.Join(" · ", new[] { c.Str("source") ?? "", c.Str("size_hint") ?? "" }.Where(s => s.Length > 0));
                        reviewCovers.Add((c.Str("id") ?? "", label, image));
                    }
                    catch { /* an unreadable preview */ }
                }
                return true;
            case "review_cover_search_done":
                ShowReviewCoverPicker();
                return true;
            case "review_cover_downloaded":
                return true;
            case "review_cover_extra":
                try
                {
                    BitmapImage image = ImageTools.Decode(Convert.FromBase64String(m.Str("preview") ?? ""), 300);
                    string choice = m.Str("choice") ?? "keep";
                    int w = (int)m.Num("width"), h = (int)m.Num("height");
                    string label = loc[choice == "mb" ? "review.cover_mb" : "review.cover_now"] + (w > 0 ? $" · {w}×{h}" : "");
                    reviewCoverExtras.RemoveAll(x => x.Choice == choice);
                    reviewCoverExtras.Insert(choice == "keep" ? 0 : reviewCoverExtras.Count, (choice, label, image));
                }
                catch { /* an unreadable preview */ }
                return true;
        }
        return false;
    }

    private string ReleaseId => reviewRelease?.Str("id") ?? "";

    private string StateName(string? state) => loc["review.state_" + (state is "ready" or "later" ? state : "new")];

    // ---- the list

    private void ShowReviewList(JsonElement m)
    {
        List<JsonElement> releases = m.Arr("releases").ToList();
        reviewCount = releases.Count;
        reviewView = "list";
        List<PopupItem> items = new();
        int ready = releases.Count(r => r.Str("state") == "ready");
        if (ready > 0)
            items.Add(new PopupItem { Label = loc.Format("review.add_ready", ready), Activate = () => client.Send(new { cmd = "review_apply" }) });
        foreach (JsonElement r in releases)
        {
            string id = r.Str("id") ?? "";
            string year = r.Str("year") ?? "";
            string mb = (r.Str("mb") ?? "").Length > 0 ? (r.Bool("mb_suggested") ? loc["review.mb_suggested_short"] : loc["review.mb_chosen_short"]) : loc["review.mb_none_short"];
            items.Add(new PopupItem
            {
                Label = (r.Str("artist") ?? "") + " – " + (r.Str("album") ?? "") + (year.Length > 0 ? " (" + year + ")" : ""),
                Value = () => string.Join(" · ", loc.Format("review.songs", (int)r.Num("count")), mb, StateName(r.Str("state"))),
                Activate = () =>
                {
                    reviewView = "release";
                    client.Send(new { cmd = "review_get", id });
                },
            });
        }
        if (releases.Count == 0) items.Add(new PopupItem { Label = loc["review.empty"], KeepOpen = true, Activate = () => { } });
        items.Add(new PopupItem
        {
            Label = loc["tools.inbox_check"],
            Activate = () =>
            {
                client.Send(new { cmd = "inbox_check" });
                ShowToast(loc["tools.inbox_looking"]);
            },
        });
        string title = m.Bool("applying") ? loc["review.title_adding"] : loc.Format("review.title", releases.Count);
        menuPopup.Show(title, items);
        RefreshHints();
    }

    // ---- one release

    private void ShowReviewView()
    {
        if (reviewRelease is not JsonElement r) return;
        if (reviewView == "album") ShowReviewAlbum(r);
        else if (reviewView == "tracks") ShowReviewTracks(r);
        else if (reviewView.StartsWith("track:", StringComparison.Ordinal)) ShowReviewTrack(r, reviewView[6..]);
        else ShowReviewRelease(r);
    }

    private string ReleaseTitle(JsonElement r)
    {
        string year = r.Str("year") ?? "";
        return (r.Str("artist") ?? "") + " – " + (r.Str("album") ?? "") + (year.Length > 0 ? " (" + year + ")" : "") + " · " + loc.Format("review.songs", (int)r.Num("count"));
    }

    private string CoverName(JsonElement r)
    {
        string cover = r.Str("cover") ?? "keep";
        if (cover == "mb") return "MusicBrainz";
        if (cover.StartsWith("file:", StringComparison.Ordinal)) return Path.GetFileName(cover[5..]);
        if (cover.StartsWith("candidate:", StringComparison.Ordinal)) return r.Str("cover_label") ?? loc["review.cover_found"];
        return loc[r.Bool("has_cover") ? "review.cover_keep" : "review.cover_none"];
    }

    private void ShowReviewRelease(JsonElement r)
    {
        reviewView = "release";
        string id = r.Str("id") ?? "";
        int changing = (int)r.Num("changing");
        string mb = r.Str("mb") ?? "";
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc["review.add_now"],
                Value = () => changing > 0 ? loc.Format("review.changing", changing) : "",
                Activate = () => client.Send(new { cmd = "review_apply", ids = new[] { id } }),
            },
            new PopupItem
            {
                Label = loc["review.mb"],
                Value = () => mb.Length == 0 ? loc["review.mb_none"] : (r.Bool("mb_suggested") ? loc["review.mb_suggested"] + " · " : "") + mb,
                Activate = () =>
                {
                    ShowToast(loc["review.mb_searching"]);
                    client.Send(new { cmd = "review_search", id });
                },
            },
            new PopupItem { Label = loc["review.cover"], Value = () => CoverName(r), Activate = () => ShowReviewCoverMenu(r) },
            new PopupItem
            {
                Label = loc["review.category"],
                Value = () => loc["category." + (r.Str("category") ?? "modern")],
                Activate = () =>
                {
                    List<PopupItem> choices = new[] { "modern", "classical", "soundtracks" }.Select(c => new PopupItem
                    {
                        Label = loc["category." + c],
                        Activate = () => client.Send(new { cmd = "review_category", id, category = c }),
                    }).ToList();
                    choices.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowReviewRelease(r) });
                    menuPopup.Show(loc["review.category"], choices);
                },
            },
            new PopupItem { Label = loc["review.album_details"], Activate = () => ShowReviewAlbum(r) },
            new PopupItem
            {
                Label = loc["review.songs_menu"],
                Value = () => loc.Format("review.songs", (int)r.Num("count")),
                Activate = () => ShowReviewTracks(r),
            },
        };
        if (mb.Length > 0)
            items.Add(new PopupItem { Label = loc["review.mb_clear"], Activate = () => client.Send(new { cmd = "review_clear_mb", id }) });
        string state = r.Str("state") ?? "new";
        if (state != "ready")
            items.Add(new PopupItem { Label = loc["review.mark_ready"], Activate = () => { client.Send(new { cmd = "review_state", id, state = "ready" }); reviewView = "list"; } });
        if (state != "later")
            items.Add(new PopupItem { Label = loc["review.later"], Activate = () => { client.Send(new { cmd = "review_state", id, state = "later" }); reviewView = "list"; } });
        items.Add(new PopupItem { Label = loc["review.refuse"], Activate = () => AskRefuse(r) });
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = OpenReview });
        menuPopup.Show(ReleaseTitle(r) + " · " + StateName(state), items);
        RefreshHints();
    }

    private void AskRefuse(JsonElement r)
    {
        string id = r.Str("id") ?? "";
        string what = loc["review.refuse_" + (config.InboxRefused is "leave" or "recycle" ? config.InboxRefused : "move")];
        List<PopupItem> items = new()
        {
            new PopupItem { Label = loc["tools.cancel"], Activate = () => { } },
            new PopupItem { Label = loc["review.refuse_go"], Value = () => what, Activate = () => { reviewView = "list"; client.Send(new { cmd = "review_refuse", id }); } },
            new PopupItem { Label = loc["review.dismiss"], Activate = () => { reviewView = "list"; client.Send(new { cmd = "review_dismiss", id }); } },
        };
        menuPopup.Show(loc.Format("review.refuse_ask", r.Str("album") ?? ""), items);
        RefreshHints();
    }

    // ---- MusicBrainz choices

    /// <summary>Other places to look a release up (soundtracks above all): VGMdb, Discogs, or a link to any of them.</summary>
    private void ShowReviewSources(string id)
    {
        List<PopupItem> items = new();
        foreach (string source in new[] { "vgmdb", "discogs", "musicbrainz" })
        {
            string s = source;
            items.Add(new PopupItem
            {
                Label = loc["review.search_" + s],
                Value = () => s == "discogs" && string.IsNullOrWhiteSpace(config.DiscogsToken) ? loc["review.needs_token"] : "",
                Activate = () =>
                {
                    ShowToast(loc["review.mb_searching"]);
                    client.Send(new { cmd = "review_search", id, source = s });
                },
            });
        }
        items.Add(new PopupItem
        {
            Label = loc["review.source_link"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["review.source_link"].TrimEnd('…'), "", link =>
            {
                if (link.Trim().Length == 0) return;
                reviewView = "release";
                ShowToast(loc["tools.mb_loading"]);
                client.Send(new { cmd = "review_choose", id, mbid = link.Trim() });
            }),
        });
        menuPopup.Show(loc["review.other_sources"], items);
        RefreshHints();
    }

    private void ShowReviewCandidates()
    {
        if (reviewCandidates is not JsonElement m) return;
        string id = m.Str("id") ?? "";
        string artist = m.Str("artist") ?? "", album = m.Str("album") ?? "";
        string source = m.Str("source") ?? "musicbrainz";
        List<PopupItem> items = new();
        foreach (JsonElement c in m.Arr("candidates"))
        {
            string mbid = c.Str("id") ?? "";
            string year = (c.Str("date") ?? "").Length >= 4 ? c.Str("date")![..4] : "";
            string details = string.Join(" · ", new[] { year, c.Str("type") ?? "", c.Str("format") ?? "", c.Str("country") ?? "",
                                                        loc.Format("tools.mb_tracks", (int)c.Num("tracks")), c.Str("label") ?? "" }.Where(s => s.Length > 0));
            items.Add(new PopupItem
            {
                Label = (c.Str("title") ?? "") + (c.Str("artist") is { Length: > 0 } who ? "  —  " + who : ""),
                Value = () => details,
                Activate = () =>
                {
                    reviewView = "release";
                    ShowToast(loc["tools.mb_loading"]);
                    client.Send(new { cmd = "review_choose", id, mbid });
                },
            });
        }
        if (items.Count == 0)
            items.Add(new PopupItem
            {
                Label = m.Str("error") == "discogs_token" ? loc["review.discogs_token_needed"]
                      : (m.Str("error") is string e && e.Length > 0) ? loc.Format("tools.mb_error", e) : loc["tools.mb_none"],
                KeepOpen = true, Activate = () => { },
            });
        items.Add(new PopupItem
        {
            Label = loc["tools.mb_search_other"],
            Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tools.mb_search_artist"], artist, newArtist =>
                ((IScreenHost)this).ShowTextEntry(loc["tools.mb_search_album"], album, newAlbum =>
                    client.Send(new { cmd = "review_search", id, artist = newArtist.Trim(), album = newAlbum.Trim(), source }))),
        });
        items.Add(new PopupItem
        {
            Label = loc["review.search_fingerprint"],
            Activate = () =>
            {
                ShowToast(loc["tags.by_sound_listening"]);
                client.Send(new { cmd = "review_search", id, source = "musicbrainz", method = "fingerprint" });
            },
        });
        // the same search on the other sources (soundtracks: VGMdb, Discogs)
        foreach (string other in new[] { "musicbrainz", "vgmdb", "discogs" }.Where(x => x != source))
        {
            string o = other;
            items.Add(new PopupItem
            {
                Label = loc["review.search_" + o],
                Activate = () =>
                {
                    ShowToast(loc["review.mb_searching"]);
                    client.Send(new { cmd = "review_search", id, artist, album, source = o });
                },
            });
        }
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { reviewView = "release"; } });
        menuPopup.Show(loc["review.source_" + source] + " · " + loc.Format("tools.mb_title", artist, album, (int)m.Num("count")), items);
        RefreshHints();
    }

    // ---- the cover

    private void ShowReviewCoverMenu(JsonElement r)
    {
        string id = r.Str("id") ?? "";
        List<PopupItem> items = new()
        {
            new PopupItem
            {
                Label = loc[r.Bool("has_cover") ? "review.cover_keep" : "review.cover_none"],
                Activate = () => client.Send(new { cmd = "review_cover", id, choice = "keep", label = "" }),
            },
        };
        if (r.Bool("mb_has_front"))
            items.Add(new PopupItem { Label = loc["review.cover_mb"], Activate = () => client.Send(new { cmd = "review_cover", id, choice = "mb", label = "MusicBrainz" }) });
        items.Add(new PopupItem
        {
            Label = loc["review.cover_search"],
            Activate = () =>
            {
                reviewCoverExtras.Clear();
                reviewCovers.Clear();
                client.Send(new { cmd = "review_cover_search", id });
            },
        });
        items.Add(new PopupItem
        {
            Label = loc["review.cover_file"],
            Activate = () =>
            {
                PickFile(loc["review.cover_file"], new[] { ".jpg", ".jpeg", ".png", ".webp", ".bmp" },
                    path => client.Send(new { cmd = "review_cover", id, choice = "file:" + path, label = Path.GetFileName(path) }));
            },
        });
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { } });
        menuPopup.Show(loc["review.cover"] + " · " + CoverName(r), items);
        RefreshHints();
    }

    private void ShowReviewCoverPicker()
    {
        string id = ReleaseId;
        if (reviewCovers.Count == 0) ShowToast(loc["review.cover_nothing"]);
        // the cover now and MusicBrainz's first, to compare with what was found
        List<(string Choice, string Label, BitmapSource Image)> all = reviewCoverExtras
            .Concat(reviewCovers.Select(c => ("candidate:" + c.Id, c.Label, c.Image))).ToList();
        if (all.Count == 0) return;
        ((IScreenHost)this).ShowImagePicker(loc["review.cover_pick"], all.Select(c => new PickerItem(c.Label, c.Image)).ToList(), index =>
        {
            if (index < 0 || index >= all.Count) return;
            (string choice, string label, _) = all[index];
            client.Send(new { cmd = "review_cover", id, choice, label = choice == "keep" ? "" : choice == "mb" ? "MusicBrainz" : label });
        });
    }

    // ---- album details and songs

    private void ShowReviewAlbum(JsonElement r)
    {
        reviewView = "album";
        string id = r.Str("id") ?? "";
        JsonElement fields = r.Obj("album_fields") ?? default;
        string[] keys = (r.Str("category") ?? "modern") switch
        {
            "classical" => ReviewAlbumFields.Concat(new[] { "composer", "work", "conductor" }).ToArray(),
            "soundtracks" => ReviewAlbumFields.Concat(new[] { "franchise", "st_type", "st_title" }).ToArray(),
            _ => ReviewAlbumFields,
        };
        List<PopupItem> items = keys.Select(k =>
        {
            string value = fields.Str(k) ?? "";
            return new PopupItem
            {
                Label = loc["tags." + k],
                Value = () => value.Length == 0 ? "—" : value,
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tags." + k], value, text =>
                    client.Send(new { cmd = "review_edit", id, key = k, value = text.Trim() })),
            };
        }).ToList();
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { reviewView = "release"; } });
        menuPopup.Show(loc["review.album_details"] + " · " + (r.Str("album") ?? ""), items);
        RefreshHints();
    }

    private void ShowReviewTracks(JsonElement r)
    {
        reviewView = "tracks";
        List<PopupItem> items = new();
        foreach (JsonElement t in r.Arr("tracks"))
        {
            string path = t.Str("path") ?? "";
            JsonElement tags = t.Obj("tags") ?? default;
            bool changed = t.Arr("changed").Any();
            string no = tags.Str("track_no") ?? "";
            string title = tags.Str("title") is { Length: > 0 } ti ? ti : t.Str("file") ?? "";
            items.Add(new PopupItem
            {
                Label = (no.Length > 0 ? no.PadLeft(2, '0') + ".  " : "") + title + (changed ? "  •" : ""),
                Value = () => tags.Str("artist") ?? "",
                Activate = () => ShowReviewTrack(r, path),
            });
        }
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => ShowReviewRelease(r) });
        menuPopup.Show(loc["review.songs_menu"] + " · " + loc["review.changed_mark"], items);
        RefreshHints();
    }

    private void ShowReviewTrack(JsonElement r, string path)
    {
        reviewView = "track:" + path;
        string id = r.Str("id") ?? "";
        JsonElement track = r.Arr("tracks").FirstOrDefault(t => string.Equals(t.Str("path"), path, StringComparison.OrdinalIgnoreCase));
        if (track.ValueKind != JsonValueKind.Object) { ShowReviewTracks(r); return; }
        JsonElement tags = track.Obj("tags") ?? default;
        HashSet<string> changed = new(track.Arr("changed").Select(c => c.GetString() ?? ""));
        List<PopupItem> items = ReviewTrackFields.Select(k =>
        {
            string value = tags.Str(k) ?? "";
            return new PopupItem
            {
                Label = loc["tags." + k] + (changed.Contains(k) ? "  •" : ""),
                Value = () => value.Length == 0 ? "—" : value,
                Activate = () => ((IScreenHost)this).ShowTextEntry(loc["tags." + k], value, text =>
                    client.Send(new { cmd = "review_edit", id, path, key = k, value = text.Trim() })),
            };
        }).ToList();
        items.Add(new PopupItem { Label = "‹  " + loc["hint.back"], IsBack = true, Activate = () => { reviewView = "release"; } });
        menuPopup.Show(track.Str("file") ?? "", items);
        RefreshHints();
    }
}
