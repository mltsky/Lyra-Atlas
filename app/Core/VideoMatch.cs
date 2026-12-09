using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HtpcPlayer.Core;

/// <summary>A YouTube result with its music-video score (higher = more likely the song's official video).</summary>
public sealed record ScoredVideo(YtCandidate Video, double Score);

/// <summary>
/// Picks a song's music video among YouTube's results. Each result gets points for having the song and the
/// artist in its title, coming from the artist's (or VEVO) channel, saying "official video", and lasting about
/// as long as the song; and loses points for live versions, covers, lyric videos, reactions, karaoke, remixes,
/// sped-up/nightcore edits and "Topic" (audio only) channels, unless the song itself is one of those.
/// </summary>
public static class VideoMatch
{
    /// <summary>At or above this (and clearly ahead of the 2nd), the best one just plays; below it, the top 3 are offered.</summary>
    public const double SureScore = 75;

    // [words, points]: penalties that don't apply when the song's own title (or album) has the word
    private static readonly (string[] Words, double Points)[] Unwanted =
    {
        (new[] { "live", "ao vivo", "en vivo", "en directo", "concert", "concerto", "tour", "festival", "unplugged", "acoustic", "acustico", "session", "sessions", "performance", "performs", "tiny desk" }, -22),
        (new[] { "cover", "covers", "tribute" }, -38),
        (new[] { "lyric", "lyrics", "letra", "legendado", "legendada", "traducao", "tradução", "sub espanol", "subtitulada", "vietsub", "romanized", "color coded" }, -26),
        (new[] { "reaction", "reacting", "react", "reage", "reagindo", "reaccion" }, -45),
        (new[] { "karaoke", "instrumental", "backing track", "minus one" }, -42),
        (new[] { "remix", "rmx", "mashup", "bootleg" }, -20),
        (new[] { "nightcore", "sped up", "speed up", "slowed", "reverb", "8d", "bass boosted", "daycore" }, -45),
        (new[] { "teaser", "trailer", "preview", "snippet", "behind the scenes", "making of", "bts", "interview", "documentary" }, -28),
        (new[] { "fancam", "fan cam", "dance practice", "dance cover", "choreography", "relay dance", "mirrored" }, -30),
        (new[] { "piano", "guitar", "tutorial", "how to play", "drum cam", "bass cover", "violin", "ukulele" }, -30),
        (new[] { "full album", "album completo", "playlist", "mix", "megamix", "compilation", "greatest hits", "hour", "1 hour", "10 hours" }, -40),
        (new[] { "parody", "meme", "shorts", "tiktok", "ai cover" }, -35),
        (new[] { "audio", "official audio", "visualizer", "visualiser", "art track" }, -12),
        (new[] { "extended", "uncensored", "explicit", "clean", "dirty" }, -4),
    };

    private static readonly string[] OfficialWords =
    {
        "official music video", "official video", "music video", "official mv", "mv", "m v", "videoclipe", "clipe oficial",
        "video oficial", "videoclip oficial", "videoclip", "official hd video", "official 4k video", "clip officiel", "offizielles musikvideo",
    };

    public static List<ScoredVideo> Rank(PluginContext song, IReadOnlyList<YtCandidate> results)
    {
        string title = Core(song.Title);
        string artist = Normalize(string.IsNullOrWhiteSpace(song.Artist) ? song.AlbumArtist : song.Artist);
        string mainArtist = Normalize(MainArtist(string.IsNullOrWhiteSpace(song.Artist) ? song.AlbumArtist : song.Artist));
        string songText = " " + Normalize(song.Title) + " " + Normalize(song.Album) + " " + artist + " ";
        return results.Select(r => new ScoredVideo(r, Score(r, title, artist, mainArtist, songText, song.Seconds)))
                      .OrderByDescending(s => s.Score)
                      .ToList();
    }

    /// <summary>True when the best one is good enough to play without asking.</summary>
    public static bool IsSure(IReadOnlyList<ScoredVideo> ranked) =>
        ranked.Count > 0 && ranked[0].Score >= SureScore && (ranked.Count == 1 || ranked[0].Score - ranked[1].Score >= 8 || ranked[0].Score >= SureScore + 20);

    private static double Score(YtCandidate v, string title, string artist, string mainArtist, string songText, double songSeconds)
    {
        string name = " " + Normalize(v.Title) + " ";
        string channel = Normalize(v.Channel);
        string channelTight = channel.Replace(" ", "");
        double score = 0;

        // the song's title
        if (title.Length > 0 && name.Contains(" " + title + " ")) score += 40;
        else score += 28 * Overlap(title, name);

        // the artist: in the title, or it's their channel
        bool artistInName = (mainArtist.Length > 0 && name.Contains(" " + mainArtist + " ")) || (artist.Length > 0 && name.Contains(" " + artist + " "));
        string artistTight = mainArtist.Replace(" ", "");
        bool artistChannel = artistTight.Length > 0 && (channelTight == artistTight || channelTight == artistTight + "vevo"
            || channelTight == artistTight + "official" || channelTight == "official" + artistTight || channelTight.StartsWith(artistTight, StringComparison.Ordinal));
        if (artistInName) score += 22;
        if (artistChannel) score += 22;
        else if (!artistInName && artistTight.Length > 0) score -= 20;   // neither: very likely someone else's
        if (channel.EndsWith("vevo", StringComparison.Ordinal)) score += 10;
        if (v.ArtistChannel) score += 14;
        else if (v.Verified && artistChannel) score += 5;
        if (channel.EndsWith(" topic", StringComparison.Ordinal)) score -= 30;   // auto-generated: a still picture with the audio

        // "official video"
        if (OfficialWords.Any(w => name.Contains(" " + w + " "))) score += 16;
        else if (name.Contains(" official ")) score += 6;

        // what it shouldn't be (unless the song itself is)
        foreach ((string[] words, double points) in Unwanted)
            foreach (string word in words)
            {
                string w = " " + Normalize(word) + " ";
                if (name.Contains(w) && !songText.Contains(w))
                {
                    score += points;
                    break;
                }
            }

        // length: a music video is the song, maybe with an intro or an ending
        if (songSeconds > 20 && v.Seconds > 0)
        {
            double extra = v.Seconds - songSeconds;
            if (Math.Abs(extra) <= 12) score += 12;
            else if (extra > -25 && extra <= 60) score += 7;
            else if (extra > 60 && extra <= 150) score += 0;
            else if (extra < -25 && v.Seconds < songSeconds * 0.75) score -= 18;   // cut short (a teaser, a TikTok)
            else score -= 14;
        }
        else if (v.Seconds > 0 && (v.Seconds < 75 || v.Seconds > 900)) score -= 12;

        // YouTube's own order and popularity help a little
        score += Math.Max(0, 6 - v.Rank * 1.5);
        if (v.Views > 0) score += Math.Min(10, Math.Log10(v.Views) * 1.2);
        return Math.Round(score, 1);
    }

    /// <summary>Share of the title's words found in the name.</summary>
    private static double Overlap(string title, string name)
    {
        string[] words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return 0;
        return words.Count(w => name.Contains(" " + w + " ")) / (double)words.Length;
    }

    /// <summary>The song's title without "(feat. ...)", "[Remastered]", "- 2011 Remaster"...</summary>
    public static string Core(string title)
    {
        string t = Regex.Replace(title, @"\s*[\(\[][^\)\]]*[\)\]]", " ");
        t = Regex.Replace(t, @"\s+-\s+.*(remaster|version|edit|mix|mono|stereo|live|demo|bonus).*$", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"\s+(feat\.?|ft\.?|featuring)\s+.*$", "", RegexOptions.IgnoreCase);
        string n = Normalize(t);
        return n.Length > 0 ? n : Normalize(title);
    }

    /// <summary>The first artist of "A feat. B", "A & B", "A, B", "A x B".</summary>
    public static string MainArtist(string artist)
    {
        string[] parts = Regex.Split(artist, @"\s+(?:feat\.?|ft\.?|featuring|with|x|vs\.?)\s+|\s*[,;&/]\s*", RegexOptions.IgnoreCase);
        string first = parts.FirstOrDefault(p => p.Trim().Length > 0)?.Trim() ?? artist;
        return first.Length >= 2 ? first : artist;
    }

    /// <summary>Lower case, no accents, "&" = "and", punctuation as spaces.</summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string d = text.ToLowerInvariant().Replace("&", " and ").Replace("’", "").Replace("'", "").Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(d.Length);
        bool space = false;
        foreach (char c in d)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) { sb.Append(c); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).Trim();
    }

    public static string KeyOf(PluginContext song) =>
        Normalize(MainArtist(string.IsNullOrWhiteSpace(song.Artist) ? song.AlbumArtist : song.Artist)) + "|" + Core(song.Title);
}

/// <summary>The video chosen for a song (picked among the top 3, or watched after switching to it): used next time.</summary>
public static class VideoPicks
{
    public sealed record Pick(string Id, string Title);

    private static Dictionary<string, Pick>? picks;
    private static string FilePath => Path.Combine(AppConfig.DataDir, "youtube-picks.json");

    private static Dictionary<string, Pick> All()
    {
        if (picks != null) return picks;
        try
        {
            picks = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<Dictionary<string, Pick>>(File.ReadAllText(FilePath)) ?? new()
                : new();
        }
        catch
        {
            picks = new();
        }
        return picks;
    }

    public static Pick? Get(string key) => key.Length > 1 && All().TryGetValue(key, out Pick? p) ? p : null;

    public static void Set(string key, Pick pick)
    {
        if (key.Length <= 1) return;
        All()[key] = pick;
        Save();
    }

    public static void Forget(string key)
    {
        if (All().Remove(key)) Save();
    }

    public static int Count => All().Count;

    public static void Clear()
    {
        All().Clear();
        Save();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppConfig.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(picks));
        }
        catch (Exception ex)
        {
            CrashLog.Write("escolhas de vídeo", ex);
        }
    }
}
