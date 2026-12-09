using System.Text.Json;

namespace HtpcPlayer.Core.Local;

// "Find the right game (movie, show, franchise)…": every site's results for a name, and the one chosen kept as chosen by hand.
public sealed partial class LocalBridge
{
    // the last results shown (by the app's request id), so a choice needs only its number
    private readonly Dictionary<int, List<SoundtrackInfoLookup.Candidate>> titleResults = new();
    private readonly Dictionary<int, List<SoundtrackInfoLookup.FranchiseCandidate>> franchiseResults = new();

    private void SoundtrackCandidates(JsonElement m)
    {
        int id = (int)m.Num("id");
        string query = (m.Str("query") ?? "").Trim(), group = m.Str("group") ?? "games";
        bool franchise = m.Bool("franchise");
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        _ = Task.Run(async () =>
        {
            List<Dictionary<string, object?>> items = new();
            try
            {
                if (franchise)
                {
                    List<SoundtrackInfoLookup.FranchiseCandidate> found = await SoundtrackInfoLookup.FranchiseCandidates(query, options, token).ConfigureAwait(false);
                    Post(() => { franchiseResults.Clear(); franchiseResults[id] = found; });
                    for (int i = 0; i < found.Count; i++)
                        items.Add(new() { ["index"] = i, ["source"] = found[i].Source, ["title"] = found[i].Name, ["year"] = found[i].Year, ["kind"] = "", ["about"] = found[i].About });
                }
                else
                {
                    List<SoundtrackInfoLookup.Candidate> found = await SoundtrackInfoLookup.TitleCandidates(query, group, options, token).ConfigureAwait(false);
                    Post(() => { titleResults.Clear(); titleResults[id] = found; });
                    for (int i = 0; i < found.Count; i++)
                        items.Add(new() { ["index"] = i, ["source"] = found[i].Source, ["title"] = found[i].Title, ["year"] = found[i].Year, ["kind"] = found[i].Kind, ["about"] = found[i].About });
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Write("soundtrack results", ex); }
            Emit(new Dictionary<string, object?> { ["type"] = "soundtrack_candidates", ["id"] = id, ["franchise"] = franchise, ["query"] = query, ["group"] = group, ["items"] = items });
        });
    }

    /// <summary>The result chosen: its details and pictures fetched, and kept for these albums (or this franchise) as chosen by hand.</summary>
    private void ChooseSoundtrack(JsonElement m)
    {
        int id = (int)m.Num("id"), index = (int)m.Num("index");
        bool franchise = m.Bool("franchise");
        string name = (m.Str("name") ?? "").Trim();
        List<(string Album, string Folder)> albums = m.Arr("albums").Select(a => ((a.Str("album") ?? "").Trim(), a.Str("folder") ?? "")).Where(a => a.Item1.Length > 0).ToList();
        SoundtrackInfoLookup.Options options = SoundtrackOptions();
        CancellationToken token = mbCancel.Token;
        void Tell(bool ok, string title, string source) =>
            Emit(new Dictionary<string, object?> { ["type"] = "soundtrack_chosen", ["ok"] = ok, ["title"] = title, ["source"] = source, ["franchise"] = franchise });

        if (franchise)
        {
            if (!franchiseResults.TryGetValue(id, out var list) || index < 0 || index >= list.Count || name.Length == 0) { Tell(false, "", ""); return; }
            SoundtrackInfoLookup.FranchiseCandidate chosen = list[index];
            _ = Task.Run(async () =>
            {
                SoundtrackInfoLookup.FranchiseInfo? info = null;
                try
                {
                    if (await chosen.Resolve(token).ConfigureAwait(false) is { } found)
                        info = await SoundtrackInfoLookup.FinishFranchise(name, found, options, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex) { CrashLog.Write("franchise chosen", ex); }
                Post(() =>
                {
                    if (info == null) { Tell(false, chosen.Name, chosen.Source); return; }
                    FranchiseInfos()[name] = info;
                    SaveCache(FranchisesFile, FranchiseInfos());
                    foreach ((string album, string folder) in albums) Remember(album, folder, name);
                    if (franchiseAlbums.TryGetValue(name, out HashSet<string>? its)) foreach (string album in its) WriteAlbumFile(album);
                    EmitFranchiseInfo(new[] { name });
                    Tell(true, chosen.Name, chosen.Source);
                });
            });
            return;
        }

        if (!titleResults.TryGetValue(id, out var titles) || index < 0 || index >= titles.Count || albums.Count == 0) { Tell(false, "", ""); return; }
        SoundtrackInfoLookup.Candidate pick = titles[index];
        _ = Task.Run(async () =>
        {
            SoundtrackInfoLookup.TitleInfo? info = null;
            try
            {
                if (await pick.Resolve(token).ConfigureAwait(false) is { } found)
                    info = await SoundtrackInfoLookup.FinishChosen(found, options, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Write("soundtrack chosen", ex); }
            Post(() =>
            {
                if (info == null) { Tell(false, pick.Title, pick.Source); return; }
                foreach ((string album, string folder) in albums)
                {
                    string key = album.ToLowerInvariant();
                    // "Not part of a franchise" stays as it was
                    bool alone = SoundtrackInfos().TryGetValue(key, out var before) && before.NoFranchise;
                    SoundtrackInfoLookup.TitleInfo kept = info with { Edited = true };
                    if (alone) kept = kept with { NoFranchise = true, Franchise = "", FranchiseArt = "" };
                    SoundtrackInfos()[key] = kept;
                    Remember(album, folder, kept.Franchise);
                    WriteAlbumFile(album);
                }
                SaveCache(SoundtracksFile, SoundtrackInfos());
                EmitSoundtrackInfo(albums.Select(a => a.Album));
                string f = SoundtrackInfos().TryGetValue(albums[0].Album.ToLowerInvariant(), out var first) ? first.Franchise : "";
                if (f.Length > 0)
                {
                    if (!FranchiseInfos().ContainsKey(f) && config.SoundtrackLookup && !franchiseAsk.Any(q => q.Name.Equals(f, StringComparison.OrdinalIgnoreCase)))
                    {
                        franchiseAsk.Enqueue((f, info.FranchiseArt));
                        AskNextSoundtrack();
                    }
                    else EmitFranchiseInfo(new[] { f });
                }
                Tell(true, info.Title, info.Source);
            });
        });
    }
}
