using System.Globalization;
using System.Text;
using TL = TagLib;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Reads and writes the tags of music files (TagLib#): MP3, FLAC, M4A/ALAC/AAC, Ogg, Opus, WMA, WAV, AIFF, APE, WavPack, Musepack...
/// The common fields go through TagLib's shared tag; the ones without a common field (disc name, release type, media, label,
/// mood, publisher) are read from the names each format uses, and written to the one already in the file (or the usual one).
/// </summary>
public static class TagIO
{
    public static readonly string[] AudioExtensions =
    {
        ".mp3", ".flac", ".m4a", ".m4b", ".mp4", ".aac", ".ogg", ".oga", ".opus", ".wma", ".wav", ".aif", ".aiff", ".aifc",
        ".ape", ".wv", ".mpc", ".dsf", ".tta", ".spx", ".mp2", ".mka", ".alac",
    };

    private static readonly HashSet<string> AudioSet = new(AudioExtensions, StringComparer.OrdinalIgnoreCase);

    public static bool IsAudio(string path) => AudioSet.Contains(Path.GetExtension(path));

    /// <summary>Every tag the library keeps (lyrics are read from the file when asked, not kept).</summary>
    public static readonly string[] TagKeys =
    {
        "title", "artist", "album", "album_artist", "year", "genre", "track_no", "track_count", "disc_no", "disc_count",
        "composer", "conductor", "grouping", "publisher", "mood", "bpm", "comment", "disc_name", "release_type", "media_type", "label",
        "artist_sort", "album_artist_sort", "title_sort", "album_sort", "romanized", "translated",
        "category", "work", "section", "movement_name", "movement", "franchise", "st_type", "st_title", "score_kind", "release_version", "version_of", "version_kind",
        // classical: the work's own details and who plays it
        "movement_total", "opus", "work_key", "composed", "orchestra", "soloists", "choir", "arranger", "lyricist", "subtitle", "composer_sort",
    };

    /// <summary>Fields the tag editor can change (the tags, lyrics, and the library's rating and love).</summary>
    public static bool IsEditable(string key) => Array.IndexOf(TagKeys, key) >= 0 || key is "lyrics" or "rating" or "love" || Array.IndexOf(MusicBrainzKeys, key) >= 0
        || Array.IndexOf(CustomKeys, key) >= 0;

    // ---- custom tags (Settings › Tags and files › Custom tags): fields of one's own, read and written under their name
    // (ID3: a TXXX frame; FLAC/Ogg: a field; MP4: an iTunes "----" box; APE, WMA: an item). Their keys are "x_" + name.

    /// <summary>The custom tags' keys (x_language...), in the order they were added.</summary>
    public static string[] CustomKeys { get; private set; } = Array.Empty<string>();

    /// <summary>A custom tag's name as written in the files (x_language → LANGUAGE).</summary>
    public static Dictionary<string, string> CustomNames { get; } = new(StringComparer.Ordinal);

    public static string CustomKeyOf(string name) =>
        "x_" + new string(name.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

    /// <summary>The custom tags in use from now on (names as typed; the same name twice, or a known field's, is skipped).</summary>
    public static void SetCustomTags(IEnumerable<string>? names)
    {
        lock (Extra)
        {
            foreach (string key in CustomKeys) Extra.Remove(key);
            CustomNames.Clear();
            List<string> keys = new();
            foreach (string raw in names ?? Enumerable.Empty<string>())
            {
                string name = raw.Trim().ToUpperInvariant();
                if (name.Length == 0) continue;
                string key = CustomKeyOf(name);
                if (key.Length < 3 || Extra.ContainsKey(key) || keys.Contains(key)) continue;
                Extra[key] = new Spec(Array.Empty<string>(), new[] { name }, new[] { name }, new[] { name }, new[] { name }, new[] { name });
                CustomNames[key] = name;
                keys.Add(key);
            }
            CustomKeys = keys.ToArray();
        }
    }

    /// <summary>A file's custom tags (read again when the list changes: the library had none of them).</summary>
    public static Dictionary<string, string> ReadCustom(string path)
    {
        Dictionary<string, string> values = new();
        string[] keys = CustomKeys;
        if (keys.Length == 0) return values;
        try
        {
            using TL.File f = TL.File.Create(path);
            foreach (string key in keys)
                if (Extra.ContainsKey(key)) values[key] = ReadExtra(f, key);
        }
        catch
        {
            // (unreadable: none)
        }
        return values;
    }

    /// <summary>MusicBrainz's IDs (written by the MusicBrainz lookup when chosen; not shown anywhere).</summary>
    public static readonly string[] MusicBrainzKeys = { "mb_release_id", "mb_recording_id", "mb_artist_id", "mb_album_artist_id", "mb_release_group_id" };

    /// <summary>Own names for the extra fields (from the settings: e.g. release_type = "RELEASETYPE"), tried first.</summary>
    public static Dictionary<string, string> NameOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Spec(string[] Id3Frames, string[] Txxx, string[] Xiph, string[] Apple, string[] Ape, string[] Asf);

    private static readonly Dictionary<string, Spec> Extra = new()
    {
        ["publisher"] = new(new[] { "TPUB" }, new[] { "PUBLISHER" }, new[] { "PUBLISHER", "ORGANIZATION" }, new[] { "PUBLISHER" }, new[] { "Publisher" }, new[] { "WM/Publisher" }),
        ["mood"] = new(new[] { "TMOO" }, new[] { "MOOD" }, new[] { "MOOD" }, new[] { "MOOD" }, new[] { "Mood" }, new[] { "WM/Mood" }),
        ["disc_name"] = new(new[] { "TSST" }, new[] { "DISCSUBTITLE", "DISCNAME", "DISC NAME" }, new[] { "DISCSUBTITLE", "DISCNAME" }, new[] { "DISCSUBTITLE", "DISCNAME" }, new[] { "DiscSubtitle", "DISCNAME" }, new[] { "WM/SetSubTitle" }),
        ["release_type"] = new(Array.Empty<string>(), new[] { "RELEASETYPE", "RELEASE TYPE", "MusicBrainz Album Type" }, new[] { "RELEASETYPE", "RELEASE TYPE", "MUSICBRAINZ_ALBUMTYPE" }, new[] { "RELEASETYPE", "MusicBrainz Album Type" }, new[] { "RELEASETYPE", "MUSICBRAINZ_ALBUMTYPE" }, new[] { "WM/ReleaseType", "MusicBrainz/Album Type" }),
        ["media_type"] = new(new[] { "TMED" }, new[] { "MEDIATYPE", "MEDIA TYPE" }, new[] { "MEDIA", "MEDIATYPE" }, new[] { "MEDIA", "MEDIATYPE" }, new[] { "Media", "MEDIATYPE" }, new[] { "WM/Media" }),
        ["label"] = new(Array.Empty<string>(), new[] { "LABEL", "RECORD LABEL" }, new[] { "LABEL", "RECORDLABEL" }, new[] { "LABEL" }, new[] { "Label" }, new[] { "WM/Label" }),
        // the names in other forms (Mp3tag users keep the title's romanization in ROMANIZED)
        ["romanized"] = new(Array.Empty<string>(), new[] { "ROMANIZED", "ROMANIZED TITLE" }, new[] { "ROMANIZED", "ROMANIZEDTITLE" }, new[] { "ROMANIZED" }, new[] { "ROMANIZED" }, new[] { "ROMANIZED" }),
        // categories: classical works and movements (Picard's names), soundtracks' franchise, kind and title
        ["category"] = new(Array.Empty<string>(), new[] { "CATEGORY" }, new[] { "CATEGORY" }, new[] { "CATEGORY" }, new[] { "CATEGORY" }, new[] { "CATEGORY" }),
        ["work"] = new(Array.Empty<string>(), new[] { "WORK" }, new[] { "WORK" }, new[] { "WORK" }, new[] { "WORK" }, new[] { "WORK" }),
        // a big work's part or act ("Part One", "Act II"): Lyra's own name (no tagger has a standard one), read under others too
        ["section"] = new(Array.Empty<string>(), new[] { "SECTION", "WORKPART", "WORK PART" }, new[] { "SECTION", "WORKPART" }, new[] { "SECTION", "WORKPART" }, new[] { "SECTION", "WORKPART" }, new[] { "SECTION", "WORKPART" }),
        ["movement_name"] = new(Array.Empty<string>(), new[] { "MOVEMENTNAME", "MOVEMENT NAME" }, new[] { "MOVEMENTNAME" }, new[] { "MOVEMENTNAME" }, new[] { "MOVEMENTNAME" }, new[] { "MOVEMENTNAME" }),
        ["movement"] = new(Array.Empty<string>(), new[] { "MOVEMENT", "MOVEMENTNUMBER" }, new[] { "MOVEMENT", "MOVEMENTNUMBER" }, new[] { "MOVEMENT" }, new[] { "MOVEMENT" }, new[] { "MOVEMENT" }),
        ["franchise"] = new(Array.Empty<string>(), new[] { "FRANCHISE", "SERIES" }, new[] { "FRANCHISE", "SERIES" }, new[] { "FRANCHISE" }, new[] { "FRANCHISE" }, new[] { "FRANCHISE" }),
        ["st_type"] = new(Array.Empty<string>(), new[] { "SOUNDTRACK TYPE" }, new[] { "SOUNDTRACKTYPE" }, new[] { "SOUNDTRACK TYPE" }, new[] { "SOUNDTRACK TYPE" }, new[] { "SOUNDTRACK TYPE" }),
        ["st_title"] = new(Array.Empty<string>(), new[] { "SOUNDTRACK FOR" }, new[] { "SOUNDTRACKFOR" }, new[] { "SOUNDTRACK FOR" }, new[] { "SOUNDTRACK FOR" }, new[] { "SOUNDTRACK FOR" }),
        // a soundtrack written for the work (score) or gathered from songs (licensed)
        ["score_kind"] = new(Array.Empty<string>(), new[] { "SCORE KIND" }, new[] { "SCOREKIND" }, new[] { "SCORE KIND" }, new[] { "SCORE KIND" }, new[] { "SCORE KIND" }),
        // which release of the album it is (Japanese, Deluxe, Normal...)
        ["release_version"] = new(Array.Empty<string>(), new[] { "RELEASE VERSION" }, new[] { "RELEASEVERSION" }, new[] { "RELEASE VERSION" }, new[] { "RELEASE VERSION" }, new[] { "RELEASE VERSION" }),
        // the song is a remix, an instrumental, a live take or a cover of another one (and which)
        ["version_of"] = new(Array.Empty<string>(), new[] { "VERSION OF" }, new[] { "VERSIONOF" }, new[] { "VERSION OF" }, new[] { "VERSION OF" }, new[] { "VERSION OF" }),
        ["version_kind"] = new(Array.Empty<string>(), new[] { "VERSION KIND" }, new[] { "VERSIONKIND" }, new[] { "VERSION KIND" }, new[] { "VERSION KIND" }, new[] { "VERSION KIND" }),
        // classical (Picard's and Mp3tag's names where they have one)
        ["movement_total"] = new(Array.Empty<string>(), new[] { "MOVEMENTTOTAL", "MOVEMENT TOTAL" }, new[] { "MOVEMENTTOTAL" }, new[] { "MOVEMENTTOTAL" }, new[] { "MOVEMENTTOTAL" }, new[] { "MOVEMENTTOTAL" }),
        ["opus"] = new(Array.Empty<string>(), new[] { "OPUS", "CATALOG", "WORK CATALOG" }, new[] { "OPUS", "CATALOG" }, new[] { "OPUS" }, new[] { "OPUS" }, new[] { "OPUS" }),
        ["work_key"] = new(new[] { "TKEY" }, new[] { "KEY", "INITIALKEY" }, new[] { "KEY", "INITIALKEY" }, new[] { "initialkey", "KEY" }, new[] { "KEY" }, new[] { "WM/InitialKey" }),
        ["composed"] = new(Array.Empty<string>(), new[] { "COMPOSITIONDATE", "COMPOSED", "COMPOSITION DATE" }, new[] { "COMPOSITIONDATE", "COMPOSED" }, new[] { "COMPOSITIONDATE" }, new[] { "COMPOSITIONDATE" }, new[] { "COMPOSITIONDATE" }),
        ["orchestra"] = new(Array.Empty<string>(), new[] { "ORCHESTRA", "ENSEMBLE" }, new[] { "ORCHESTRA", "ENSEMBLE" }, new[] { "ORCHESTRA" }, new[] { "ORCHESTRA" }, new[] { "ORCHESTRA" }),
        ["soloists"] = new(Array.Empty<string>(), new[] { "SOLOISTS", "SOLOIST" }, new[] { "SOLOISTS", "SOLOIST" }, new[] { "SOLOISTS" }, new[] { "SOLOISTS" }, new[] { "SOLOISTS" }),
        ["choir"] = new(Array.Empty<string>(), new[] { "CHOIR", "CHORUS" }, new[] { "CHOIR", "CHORUS" }, new[] { "CHOIR" }, new[] { "CHOIR" }, new[] { "CHOIR" }),
        ["arranger"] = new(Array.Empty<string>(), new[] { "ARRANGER" }, new[] { "ARRANGER" }, new[] { "ARRANGER" }, new[] { "Arranger" }, new[] { "ARRANGER" }),
        ["lyricist"] = new(new[] { "TEXT" }, new[] { "LYRICIST" }, new[] { "LYRICIST" }, new[] { "LYRICIST" }, new[] { "Lyricist" }, new[] { "WM/Writer" }),
        ["subtitle"] = new(new[] { "TIT3" }, new[] { "SUBTITLE" }, new[] { "SUBTITLE" }, new[] { "SUBTITLE" }, new[] { "Subtitle" }, new[] { "WM/SubTitle" }),
        ["composer_sort"] = new(new[] { "TSOC" }, new[] { "COMPOSERSORT" }, new[] { "COMPOSERSORT" }, new[] { "COMPOSERSORT" }, new[] { "COMPOSERSORT" }, new[] { "WM/ComposerSort" }),
        ["translated"] = new(Array.Empty<string>(), new[] { "TRANSLATED", "TRANSLATED TITLE" }, new[] { "TRANSLATED", "TRANSLATEDTITLE" }, new[] { "TRANSLATED" }, new[] { "TRANSLATED" }, new[] { "TRANSLATED" }),
    };

    private enum Kind { Id3, Xiph, Apple, Ape, Asf }

    private static Kind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".flac" or ".ogg" or ".oga" or ".opus" or ".spx" => Kind.Xiph,
        ".m4a" or ".m4b" or ".mp4" or ".alac" => Kind.Apple,
        ".ape" or ".wv" or ".mpc" => Kind.Ape,
        ".wma" => Kind.Asf,
        _ => Kind.Id3,
    };

    // ================================================================ reading

    /// <summary>A new library entry for a file: its tags and what TagLib says about the audio. Never throws: a file TagLib
    /// cannot read still comes back (titled after the file).</summary>
    public static StoredTrack Read(string path)
    {
        StoredTrack track = new() { Path = path, Added = DateTime.UtcNow };
        try
        {
            FileInfo info = new(path);
            track.Size = info.Length;
            track.Modified = info.LastWriteTimeUtc.Ticks;
        }
        catch { /* gone or unreadable: the tags will fail too */ }

        try
        {
            using TL.File f = TL.File.Create(path);
            ReadInto(f, track);
        }
        catch (Exception ex)
        {
            CrashLog.Mark("tags: não consegui ler " + path + ": " + ex.Message);
        }
        if (track.Tag("title").Length == 0) track.SetTag("title", Path.GetFileNameWithoutExtension(path));
        return track;
    }

    /// <summary>Reads the tags again into an existing entry (the library's own values: rating, love, counts, stay).</summary>
    public static void Refresh(StoredTrack track)
    {
        StoredTrack fresh = Read(track.Path);
        track.Tags = fresh.Tags;
        track.DurationMs = fresh.DurationMs;
        track.Bitrate = fresh.Bitrate;
        track.SampleRate = fresh.SampleRate;
        track.Channels = fresh.Channels;
        track.Codec = fresh.Codec;
        track.Size = fresh.Size;
        track.Modified = fresh.Modified;
    }

    private static void ReadInto(TL.File f, StoredTrack t)
    {
        TL.Tag tag = f.Tag;
        t.SetTag("title", tag.Title);
        t.SetTag("artist", Join(tag.Performers));
        t.SetTag("album", tag.Album);
        t.SetTag("album_artist", Join(tag.AlbumArtists));
        t.SetTag("year", ReadYear(f));
        t.SetTag("genre", Join(tag.Genres));
        t.SetTag("track_no", tag.Track > 0 ? tag.Track.ToString(CultureInfo.InvariantCulture) : "");
        t.SetTag("track_count", tag.TrackCount > 0 ? tag.TrackCount.ToString(CultureInfo.InvariantCulture) : "");
        t.SetTag("disc_no", tag.Disc > 0 ? tag.Disc.ToString(CultureInfo.InvariantCulture) : "");
        t.SetTag("disc_count", tag.DiscCount > 0 ? tag.DiscCount.ToString(CultureInfo.InvariantCulture) : "");
        t.SetTag("composer", Join(tag.Composers));
        t.SetTag("conductor", tag.Conductor);
        t.SetTag("grouping", tag.Grouping);
        t.SetTag("bpm", tag.BeatsPerMinute > 0 ? tag.BeatsPerMinute.ToString(CultureInfo.InvariantCulture) : "");
        t.SetTag("comment", tag.Comment);
        t.SetTag("artist_sort", Join(tag.PerformersSort));
        t.SetTag("album_artist_sort", Join(tag.AlbumArtistsSort));
        t.SetTag("title_sort", tag.TitleSort);
        t.SetTag("album_sort", tag.AlbumSort);
        foreach (string key in Extra.Keys.ToArray()) t.SetTag(key, ReadExtra(f, key));

        // A rating kept in the file (MP3 "popularimeter"; Ogg/FLAC "RATING") counts until the library has its own
        if (t.Rating <= 0)
        {
            if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
            {
                foreach (TL.Id3v2.PopularimeterFrame p in id3.GetFrames<TL.Id3v2.PopularimeterFrame>())
                {
                    if (p.Rating > 0) { t.Rating = Stars(p.Rating); break; }
                }
            }
            else if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment x
                     && double.TryParse(x.GetFirstField("RATING"), NumberStyles.Float, CultureInfo.InvariantCulture, out double r) && r > 0)
            {
                t.Rating = r <= 5 ? r : Math.Round(Math.Min(r, 100) / 10.0) / 2.0;
            }
        }

        TL.Properties? p2 = f.Properties;
        if (p2 != null)
        {
            t.DurationMs = (long)p2.Duration.TotalMilliseconds;
            t.Bitrate = p2.AudioBitrate;
            t.SampleRate = p2.AudioSampleRate;
            t.Channels = p2.AudioChannels;
            t.Codec = (p2.Description ?? "").Trim();
        }
    }

    private static double Stars(byte popm) => popm switch
    {
        0 => 0,
        < 32 => 1,
        < 96 => 2,
        < 160 => 3,
        < 224 => 4,
        _ => 5,
    };

    private static byte Popm(double stars) => (byte)(stars switch
    {
        <= 0 => 0,
        < 1.5 => 1,
        < 2.5 => 64,
        < 3.5 => 128,
        < 4.5 => 196,
        _ => 255,
    });

    private static string Join(string[]? values) =>
        values == null ? "" : string.Join("; ", values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()));

    private static string[] Split(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string ReadYear(TL.File f)
    {
        try
        {
            if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
            {
                string? date = id3.GetTextAsString("TDRC");
                if (!string.IsNullOrWhiteSpace(date)) return date.Trim();
            }
            if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment x)
            {
                string? date = x.GetFirstField("DATE");
                if (!string.IsNullOrWhiteSpace(date)) return date.Trim();
            }
        }
        catch { /* the plain year below */ }
        return f.Tag.Year > 0 ? f.Tag.Year.ToString(CultureInfo.InvariantCulture) : "";
    }

    private static IEnumerable<string> Names(string key, string[] defaults)
    {
        if (NameOverrides.TryGetValue(key, out string? own) && !string.IsNullOrWhiteSpace(own)) yield return own.Trim();
        foreach (string d in defaults) yield return d;
    }

    /// <summary>
    /// Every tag name a file actually has, as written in it (TXXX names in MP3s, the field names in FLACs and MP4s…) —
    /// so the library can offer them all, not only the fields Lyra knows.
    /// </summary>
    public static IEnumerable<string> NamesIn(string path)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using TL.File f = TL.File.Create(path);
            if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
                foreach (TL.Id3v2.Frame frame in id3.GetFrames())
                {
                    if (frame is TL.Id3v2.UserTextInformationFrame user && !string.IsNullOrWhiteSpace(user.Description)) names.Add(user.Description.Trim());
                    else if (frame is TL.Id3v2.TextInformationFrame text) names.Add(text.FrameId.ToString());
                }
            if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment xiph)
                foreach (string field in xiph) names.Add(field);
            if (f.GetTag(TL.TagTypes.Apple, false) is TL.Mpeg4.AppleTag apple)
                foreach (TL.Mpeg4.Box box in apple)
                    if (box.BoxType.ToString() is { Length: > 0 } type) names.Add(type.Trim('\u00A9', ' '));
            if (f.GetTag(TL.TagTypes.Ape, false) is TL.Ape.Tag ape)
                foreach (string field in ape) names.Add(field);
        }
        catch
        {
            // (unreadable: none)
        }
        return names.Where(n => n.Length >= 3 && n.Length <= 40);
    }

    private static string ReadExtra(TL.File f, string key)
    {
        Spec s = Extra[key];
        try
        {
            if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
            {
                foreach (string name in Names(key, s.Txxx))
                {
                    string v = Txxx(id3, name);
                    if (v.Length > 0) return v;
                }
                foreach (string frame in s.Id3Frames)
                {
                    string? v = id3.GetTextAsString(frame);
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
            if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment x)
            {
                foreach (string name in Names(key, s.Xiph))
                {
                    string? v = x.GetFirstField(name);
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
            if (f.GetTag(TL.TagTypes.Apple, false) is TL.Mpeg4.AppleTag apple)
            {
                foreach (string name in Names(key, s.Apple))
                {
                    string? v = apple.GetDashBox("com.apple.iTunes", name);
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
            if (f.GetTag(TL.TagTypes.Ape, false) is TL.Ape.Tag ape)
            {
                foreach (string name in Names(key, s.Ape))
                {
                    string? v = ape.GetItem(name)?.ToString();
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
            if (f.GetTag(TL.TagTypes.Asf, false) is TL.Asf.Tag asf)
            {
                foreach (string name in Names(key, s.Asf))
                {
                    string? v = asf.GetDescriptorString(name);
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
            }
        }
        catch { /* an odd tag: no value */ }
        return "";
    }

    private static TL.Id3v2.UserTextInformationFrame? FindTxxx(TL.Id3v2.Tag id3, string description) =>
        id3.GetFrames<TL.Id3v2.UserTextInformationFrame>()
            .FirstOrDefault(fr => string.Equals(fr.Description, description, StringComparison.OrdinalIgnoreCase));

    private static string Txxx(TL.Id3v2.Tag id3, string description)
    {
        TL.Id3v2.UserTextInformationFrame? frame = FindTxxx(id3, description);
        return frame?.Text is { Length: > 0 } text ? string.Join("; ", text.Where(x => !string.IsNullOrWhiteSpace(x))).Trim() : "";
    }

    /// <summary>All the tags for the tag editor (the library's values for what it keeps itself).</summary>
    public static Dictionary<string, string> ReadForEditor(StoredTrack track)
    {
        Dictionary<string, string> tags = new();
        foreach (string key in TagKeys) tags[key] = track.Tag(key);
        foreach (string key in CustomKeys) tags[key] = track.Tag(key);
        tags["lyrics"] = ReadLyricsTag(track.Path) ?? "";
        tags["rating"] = track.RatingText;
        tags["love"] = track.LoveText;
        return tags;
    }

    // ================================================================ pictures and lyrics

    /// <summary>The picture inside the file (the front cover first). Null: none.</summary>
    public static byte[]? ReadPicture(string path)
    {
        try
        {
            using TL.File f = TL.File.Create(path);
            TL.IPicture[] pictures = f.Tag.Pictures ?? Array.Empty<TL.IPicture>();
            TL.IPicture? best = pictures.FirstOrDefault(p => p.Type == TL.PictureType.FrontCover) ?? pictures.FirstOrDefault();
            byte[]? data = best?.Data?.Data;
            return data is { Length: > 0 } ? data : null;
        }
        catch
        {
            return null;
        }
    }

    public static string? ReadLyricsTag(string path)
    {
        try
        {
            using TL.File f = TL.File.Create(path);
            string? text = f.Tag.Lyrics;
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Lyrics with times kept inside an MP3 (SYLT), written as an LRC text. Null: none.</summary>
    public static string? ReadSyncedLyrics(string path)
    {
        try
        {
            if (KindOf(path) != Kind.Id3) return null;
            using TL.File f = TL.File.Create(path);
            if (f.GetTag(TL.TagTypes.Id3v2, false) is not TL.Id3v2.Tag id3) return null;
            foreach (TL.Id3v2.SynchronisedLyricsFrame frame in id3.GetFrames<TL.Id3v2.SynchronisedLyricsFrame>())
            {
                if (frame.Format != TL.Id3v2.TimestampFormat.AbsoluteMilliseconds || frame.Text == null || frame.Text.Length == 0) continue;
                StringBuilder sb = new();
                foreach (TL.Id3v2.SynchedText line in frame.Text)
                {
                    TimeSpan at = TimeSpan.FromMilliseconds(line.Time);
                    sb.Append('[').Append((int)at.TotalMinutes).Append(':').Append(at.Seconds.ToString("00")).Append('.')
                      .Append((at.Milliseconds / 10).ToString("00")).Append(']').AppendLine((line.Text ?? "").Trim());
                }
                return sb.ToString();
            }
        }
        catch { /* none */ }
        return null;
    }

    // ================================================================ writing

    /// <summary>Writes the changed fields (and the cover, when given) into the file. Throws when the file cannot be written.</summary>
    public static void Write(string path, IReadOnlyDictionary<string, string> changes, byte[]? cover)
    {
        using TL.File f = TL.File.Create(path);
        Kind kind = KindOf(path);
        // MP3 and the like: make sure there is an ID3v2 tag to write the extra fields to
        if (kind == Kind.Id3) f.GetTag(TL.TagTypes.Id3v2, true);
        TL.Tag tag = f.Tag;

        foreach ((string key, string raw) in changes)
        {
            string value = (raw ?? "").Trim();
            switch (key)
            {
                case "title": tag.Title = Null(value); break;
                case "artist": tag.Performers = Split(value); break;
                case "album": tag.Album = Null(value); break;
                case "album_artist": tag.AlbumArtists = Split(value); break;
                case "genre": tag.Genres = Split(value); break;
                case "composer": tag.Composers = Split(value); break;
                case "conductor": tag.Conductor = Null(value); break;
                case "grouping": tag.Grouping = Null(value); break;
                case "comment": tag.Comment = Null(value); break;
                case "artist_sort": tag.PerformersSort = Split(value); break;
                case "album_artist_sort": tag.AlbumArtistsSort = Split(value); break;
                case "title_sort": tag.TitleSort = Null(value); break;
                case "album_sort": tag.AlbumSort = Null(value); break;
                case "lyrics": tag.Lyrics = Null(value); break;
                case "synced_lyrics":
                    // the old embedded synced lyrics (SYLT) go: edited lyrics saved elsewhere would never show over them
                    if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3Synced) id3Synced.RemoveFrames("SYLT");
                    break;
                case "track_no": tag.Track = Number(value); break;
                case "track_count": tag.TrackCount = Number(value); break;
                case "disc_no": tag.Disc = Number(value); break;
                case "disc_count": tag.DiscCount = Number(value); break;
                case "bpm": tag.BeatsPerMinute = Number(value); break;
                case "year": WriteYear(f, kind, value); break;
                case "rating": WriteRating(f, value); break;
                case "mb_release_id": tag.MusicBrainzReleaseId = Null(value); break;
                case "mb_recording_id": tag.MusicBrainzTrackId = Null(value); break;
                case "mb_artist_id": tag.MusicBrainzArtistId = Null(value); break;
                case "mb_album_artist_id": tag.MusicBrainzReleaseArtistId = Null(value); break;
                case "mb_release_group_id": tag.MusicBrainzReleaseGroupId = Null(value); break;
                default:
                    if (Extra.ContainsKey(key)) WriteExtra(f, kind, key, value);
                    break;
            }
        }

        if (cover != null)
        {
                        // (an empty cover: the pictures taken out)
            tag.Pictures = cover.Length == 0 ? Array.Empty<TL.IPicture>() : new TL.IPicture[] { new TL.Picture(new TL.ByteVector(cover)) { Type = TL.PictureType.FrontCover } };
        }
        f.Save();
    }

    private static string? Null(string value) => value.Length == 0 ? null : value;

    /// <summary>"3", "3/12", "03": the first number (0 = none).</summary>
    private static uint Number(string value)
    {
        int end = 0;
        while (end < value.Length && char.IsAsciiDigit(value[end])) end++;
        return end > 0 && uint.TryParse(value.AsSpan(0, end), NumberStyles.None, CultureInfo.InvariantCulture, out uint n) ? n : 0;
    }

    private static void WriteYear(TL.File f, Kind kind, string value)
    {
        bool plain = value.Length == 0 || (value.Length == 4 && value.All(char.IsAsciiDigit));
        if (!plain && kind == Kind.Id3 && f.GetTag(TL.TagTypes.Id3v2, true) is TL.Id3v2.Tag id3)
        {
            id3.SetTextFrame("TDRC", value);
            return;
        }
        if (!plain && kind == Kind.Xiph && f.GetTag(TL.TagTypes.Xiph, true) is TL.Ogg.XiphComment x)
        {
            x.SetField("DATE", value);
            return;
        }
        f.Tag.Year = Number(value);
    }

    private static void WriteRating(TL.File f, string value)
    {
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double stars);
        if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
        {
            TL.Id3v2.PopularimeterFrame frame = id3.GetFrames<TL.Id3v2.PopularimeterFrame>().FirstOrDefault()
                                                ?? TL.Id3v2.PopularimeterFrame.Get(id3, "MusicBee", true);
            frame.Rating = Popm(stars);
        }
        else if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment x)
        {
            if (stars <= 0) x.RemoveField("RATING");
            else x.SetField("RATING", ((int)Math.Round(stars * 20)).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void WriteExtra(TL.File f, Kind kind, string key, string value)
    {
        Spec s = Extra[key];
        switch (kind)
        {
            case Kind.Id3:
                {
                    if (f.GetTag(TL.TagTypes.Id3v2, true) is not TL.Id3v2.Tag id3) return;
                    List<string> txxx = Names(key, s.Txxx).ToList();
                    if (value.Length == 0)
                    {
                        foreach (string name in txxx)
                            if (FindTxxx(id3, name) is TL.Id3v2.UserTextInformationFrame old) id3.RemoveFrame(old);
                        foreach (string frame in s.Id3Frames) id3.RemoveFrames(frame);
                        return;
                    }
                    // the place the file already uses; otherwise the standard frame, otherwise a user text (TXXX) frame
                    foreach (string name in txxx)
                    {
                        if (FindTxxx(id3, name) is TL.Id3v2.UserTextInformationFrame existing)
                        {
                            existing.Text = new[] { value };
                            return;
                        }
                    }
                    bool own = NameOverrides.ContainsKey(key);
                    foreach (string frame in s.Id3Frames)
                    {
                        if (!string.IsNullOrWhiteSpace(id3.GetTextAsString(frame)) || (!own && frame == s.Id3Frames[0]))
                        {
                            id3.SetTextFrame(frame, value);
                            return;
                        }
                    }
                    TL.Id3v2.UserTextInformationFrame added = new(txxx[0]) { Text = new[] { value } };
                    id3.AddFrame(added);
                    return;
                }
            case Kind.Xiph:
                {
                    if (f.GetTag(TL.TagTypes.Xiph, true) is not TL.Ogg.XiphComment x) return;
                    List<string> names = Names(key, s.Xiph).ToList();
                    if (value.Length == 0) { foreach (string n in names) x.RemoveField(n); return; }
                    string target = names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(x.GetFirstField(n))) ?? names[0];
                    x.SetField(target, value);
                    return;
                }
            case Kind.Apple:
                {
                    if (f.GetTag(TL.TagTypes.Apple, true) is not TL.Mpeg4.AppleTag apple) return;
                    List<string> names = Names(key, s.Apple).ToList();
                    string target = names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(apple.GetDashBox("com.apple.iTunes", n))) ?? names[0];
                    apple.SetDashBox("com.apple.iTunes", target, value);
                    return;
                }
            case Kind.Ape:
                {
                    if (f.GetTag(TL.TagTypes.Ape, true) is not TL.Ape.Tag ape) return;
                    List<string> names = Names(key, s.Ape).ToList();
                    if (value.Length == 0) { foreach (string n in names) ape.RemoveItem(n); return; }
                    string target = names.FirstOrDefault(n => ape.GetItem(n) != null) ?? names[0];
                    ape.SetValue(target, value);
                    return;
                }
            case Kind.Asf:
                {
                    if (f.GetTag(TL.TagTypes.Asf, true) is not TL.Asf.Tag asf) return;
                    List<string> names = Names(key, s.Asf).ToList();
                    if (value.Length == 0) { foreach (string n in names) asf.RemoveDescriptors(n); return; }
                    string target = names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(asf.GetDescriptorString(n))) ?? names[0];
                    asf.SetDescriptorString(value, target);
                    return;
                }
        }
    }
}
