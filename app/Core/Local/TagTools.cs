using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TL = TagLib;

namespace HtpcPlayer.Core.Local;

/// <summary>
/// Music Player's tag tools, in the spirit of Mp3tag's actions:
/// <list type="bullet">
/// <item>removing unwanted tag fields (any name the user lists, in every tag format);</item>
/// <item>tidy-ups (the year as 4 digits, "_" and "%20" as spaces, "Feat" → "feat", the publisher as the label...);</item>
/// <item>naming files from a pattern (<c>%albumartist%\%album%\$num(%track%,2). %title%</c>), for renaming and moving them into place.</item>
/// </list>
/// Nothing here touches the library: it works on files and returns what changed.
/// </summary>
public static class TagTools
{
    // ================================================================ unwanted fields

    /// <summary>Fields offered in the settings (the usual junk left by rippers, stores and taggers), in a friendly order.</summary>
    public static readonly string[] CommonFields =
    {
        "COMMENT", "DESCRIPTION", "ENCODER", "ENCODEDBY", "ENCODERSETTINGS", "ENCODED BY", "TOOL", "SOURCE", "DATABASE", "DISCID", "CDTOC",
        "ITUNSMPB", "ITUNNORM", "ITUNESCATALOGID", "ITUNESGAPLESS", "GAPLESS_PLAYBACK", "COMPATIBLE_BRANDS", "MAJOR_BRAND", "MINOR_VERSION",
        "PROVIDER", "RETAIL DATE", "PURCHASE DATE", "RATE", "CONTENTRATING", "DISCLAIMERS", "INFORMATION", "URL", "WWW", "WWWAUDIOFILE",
        "COPYRIGHT", "ISRC", "BARCODE", "UPC", "ASIN", "CATALOGNUMBER", "LABELNO", "MEDIATYPE", "FORMAT", "SCRIPT", "LANGUAGE",
        "RELEASECOUNTRY", "RELEASESTATUS", "MUSICBRAINZ ALBUM RELEASE COUNTRY", "MUSICBRAINZ ALBUM STATUS", "ACOUSTID ID", "ACOUSTID FINGERPRINT",
        "AUTHOR", "BAND", "ENSEMBLE", "PERFORMER", "FEATURING", "ARTISTENGLISH", "INVOLVEDPEOPLE", "INVOLVED PEOPLE", "ENGINEER", "MIXER",
        "ARRANGER", "LYRICIST", "WRITER", "DISPLAY COMPOSER", "CONDUCTOR", "CONTENTGROUP", "STYLE", "KEY", "INITIALKEY", "BPM", "MOOD",
        "ALBUMRATING", "SETSUBTITLE", "SET SUBTITLE", "PART OF A SET", "BONUSTRACK", "RELATED", "ORIGYEAR", "ORIGINALDATE", "ORIGINAL DATE",
        "ORIGREFERENCE", "RELEASE DATE", "RELEASEDATE", "DATE", "TRACKTOTAL", "DISCTOTAL", "COMPILATION", "USLT", "UNSYNCEDLYRICS",
        "SORT_NAME", "SORT_ARTIST", "SORT_ALBUM", "SORT_ALBUM_ARTIST",
    };

    /// <summary>What is ticked at first: only what no player shows (the rest is the user's choice).</summary>
    public static readonly string[] DefaultUnwanted =
    {
        "COMMENT", "DESCRIPTION", "ENCODER", "ENCODEDBY", "ENCODERSETTINGS", "ENCODED BY", "TOOL", "SOURCE", "DATABASE", "DISCID", "CDTOC",
        "ITUNSMPB", "ITUNNORM", "ITUNESCATALOGID", "ITUNESGAPLESS", "GAPLESS_PLAYBACK", "COMPATIBLE_BRANDS", "MAJOR_BRAND", "MINOR_VERSION",
        "PROVIDER", "RETAIL DATE", "PURCHASE DATE", "RATE", "DISCLAIMERS", "INFORMATION", "URL", "WWW", "WWWAUDIOFILE",
    };

    /// <summary>Fields classical music uses: never in the classical list of unwanted tags unless ticked there.</summary>
    public static readonly string[] ClassicalKeep =
    {
        "COMPOSER", "CONDUCTOR", "ENSEMBLE", "PERFORMER", "ORCHESTRA", "SOLOISTS", "ARRANGER", "LYRICIST", "WRITER", "WORK", "SECTION", "WORKPART", "MOVEMENT",
        "MOVEMENTNAME", "MOVEMENT NAME", "MOVEMENTTOTAL", "OPUS", "CATALOGNUMBER", "CONTENTGROUP", "PART OF A SET", "SETSUBTITLE", "SET SUBTITLE",
        "INVOLVEDPEOPLE", "INVOLVED PEOPLE", "DISPLAY COMPOSER", "ORIGYEAR", "ORIGINALDATE", "ORIGINAL DATE", "BAND", "CATEGORY",
    };

    /// <summary>ID3v2 frames a field name stands for (beside a TXXX user field of the same name).</summary>
    private static readonly Dictionary<string, string[]> Id3Frames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COMMENT"] = new[] { "COMM" },
        ["ENCODEDBY"] = new[] { "TENC" }, ["ENCODED BY"] = new[] { "TENC" },
        ["ENCODERSETTINGS"] = new[] { "TSSE" }, ["ENCODER"] = new[] { "TSSE" },
        ["COPYRIGHT"] = new[] { "TCOP" }, ["ISRC"] = new[] { "TSRC" }, ["BPM"] = new[] { "TBPM" },
        ["MEDIATYPE"] = new[] { "TMED" }, ["MEDIA"] = new[] { "TMED" }, ["LYRICIST"] = new[] { "TEXT" },
        ["INVOLVEDPEOPLE"] = new[] { "TIPL", "IPLS" }, ["INVOLVED PEOPLE"] = new[] { "TIPL", "IPLS" },
        ["ORIGYEAR"] = new[] { "TDOR", "TORY" }, ["ORIGINALDATE"] = new[] { "TDOR", "TORY" }, ["ORIGINAL DATE"] = new[] { "TDOR", "TORY" },
        ["KEY"] = new[] { "TKEY" }, ["INITIALKEY"] = new[] { "TKEY" }, ["CONTENTGROUP"] = new[] { "TIT1" },
        ["PART OF A SET"] = new[] { "TPOS" }, ["SETSUBTITLE"] = new[] { "TSST" }, ["SET SUBTITLE"] = new[] { "TSST" },
        ["DATE"] = new[] { "TDAT" }, ["RELEASE DATE"] = new[] { "TDRL" }, ["RELEASEDATE"] = new[] { "TDRL" },
        ["LANGUAGE"] = new[] { "TLAN" }, ["PUBLISHER"] = new[] { "TPUB" }, ["CONDUCTOR"] = new[] { "TPE3" }, ["MOOD"] = new[] { "TMOO" },
        ["COMPILATION"] = new[] { "TCMP" }, ["USLT"] = new[] { "USLT" }, ["UNSYNCEDLYRICS"] = new[] { "USLT" }, ["LYRICS"] = new[] { "USLT" },
        ["URL"] = new[] { "WXXX" }, ["WWW"] = new[] { "WXXX" }, ["WWWAUDIOFILE"] = new[] { "WOAF" },
        ["SORT_NAME"] = new[] { "TSOT" }, ["SORT_ARTIST"] = new[] { "TSOP" }, ["SORT_ALBUM"] = new[] { "TSOA" }, ["SORT_ALBUM_ARTIST"] = new[] { "TSO2" },
        ["CONTENTRATING"] = Array.Empty<string>(),
    };

    /// <summary>MP4 atoms a field name stands for (beside an iTunes "----" field of the same name).</summary>
    private static readonly Dictionary<string, string[]> AppleAtoms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["COMMENT"] = new[] { "©cmt" }, ["DESCRIPTION"] = new[] { "desc", "ldes" }, ["ENCODER"] = new[] { "©too" },
        ["ENCODEDBY"] = new[] { "©enc" }, ["ENCODED BY"] = new[] { "©enc" }, ["TOOL"] = new[] { "©too" },
        ["COPYRIGHT"] = new[] { "cprt" }, ["COMPILATION"] = new[] { "cpil" }, ["BPM"] = new[] { "tmpo" }, ["CONTENTGROUP"] = new[] { "©grp" },
        ["GAPLESS_PLAYBACK"] = new[] { "pgap" }, ["ITUNESGAPLESS"] = new[] { "pgap" }, ["CONTENTRATING"] = new[] { "rtng" },
        ["PURCHASE DATE"] = new[] { "purd" }, ["ITUNESCATALOGID"] = new[] { "cnID" }, ["PROVIDER"] = new[] { "ownr", "apID" },
        ["USLT"] = new[] { "©lyr" }, ["UNSYNCEDLYRICS"] = new[] { "©lyr" }, ["LYRICS"] = new[] { "©lyr" },
        ["SORT_NAME"] = new[] { "sonm" }, ["SORT_ARTIST"] = new[] { "soar" }, ["SORT_ALBUM"] = new[] { "soal" }, ["SORT_ALBUM_ARTIST"] = new[] { "soaa" },
    };

    /// <summary>
    /// Removes the named fields from every tag in the file (ID3v2 frames and user fields, Vorbis comments, MP4 atoms and
    /// iTunes fields, APE and ASF items). TRACKTOTAL and DISCTOTAL clear the "of" part of the track and disc numbers.
    /// <paramref name="id3v1"/>: the old ID3v1 tag goes too. Returns how many were removed (the file is saved only then).
    /// </summary>
    public static int RemoveFields(string path, IReadOnlyCollection<string> names, bool id3v1)
    {
        if (names.Count == 0 && !id3v1) return 0;
        using TL.File f = TL.File.Create(path);
        int removed = 0;
        HashSet<string> wanted = new(names.SelectMany(Variants), StringComparer.OrdinalIgnoreCase);

        if (f.GetTag(TL.TagTypes.Id3v2, false) is TL.Id3v2.Tag id3)
        {
            foreach (TL.Id3v2.UserTextInformationFrame txxx in id3.GetFrames<TL.Id3v2.UserTextInformationFrame>().ToList())
                if (txxx.Description != null && wanted.Contains(txxx.Description)) { id3.RemoveFrame(txxx); removed++; }
            foreach (string name in names)
            {
                if (!Id3Frames.TryGetValue(name, out string[]? frames)) continue;
                foreach (string frame in frames)
                {
                    int before = id3.GetFrames(frame).Count();
                    if (before == 0) continue;
                    id3.RemoveFrames(frame);
                    removed += before;
                }
            }
        }
        if (f.GetTag(TL.TagTypes.Xiph, false) is TL.Ogg.XiphComment xiph)
        {
            foreach (string field in xiph.ToList())
                if (wanted.Contains(field)) { xiph.RemoveField(field); removed++; }
            if (names.Contains("TRACKTOTAL", StringComparer.OrdinalIgnoreCase) && xiph.GetFirstField("TOTALTRACKS") != null) { xiph.RemoveField("TOTALTRACKS"); removed++; }
            if (names.Contains("DISCTOTAL", StringComparer.OrdinalIgnoreCase) && xiph.GetFirstField("TOTALDISCS") != null) { xiph.RemoveField("TOTALDISCS"); removed++; }
        }
        if (f.GetTag(TL.TagTypes.Apple, false) is TL.Mpeg4.AppleTag apple)
        {
            foreach (string name in names)
            {
                foreach (string variant in Variants(name))
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(apple.GetDashBox("com.apple.iTunes", variant)))
                        {
                            apple.SetDashBox("com.apple.iTunes", variant, string.Empty);
                            removed++;
                        }
                    }
                    catch { /* a box TagLib cannot read */ }
                }
                if (AppleAtoms.TryGetValue(name, out string[]? atoms))
                    foreach (string atom in atoms)
                    {
                        TL.ByteVector type = Atom(atom);
                        if (apple.DataBoxes(type).Any())
                        {
                            apple.ClearData(type);
                            removed++;
                        }
                    }
            }
        }
        if (f.GetTag(TL.TagTypes.Ape, false) is TL.Ape.Tag ape)
        {
            foreach (string key in ape.ToList())
                if (wanted.Contains(key)) { ape.RemoveItem(key); removed++; }
        }
        if (f.GetTag(TL.TagTypes.Asf, false) is TL.Asf.Tag asf)
        {
            foreach (string name in names)
                foreach (string variant in new[] { name, "WM/" + name.Replace(" ", "") })
                    if (asf.GetDescriptors(variant).Any()) { asf.RemoveDescriptors(variant); removed++; }
        }

        // "of" counts: the track and disc numbers stay, without "/12"
        if (names.Contains("TRACKTOTAL", StringComparer.OrdinalIgnoreCase) && f.Tag.TrackCount > 0) { f.Tag.TrackCount = 0; removed++; }
        if (names.Contains("DISCTOTAL", StringComparer.OrdinalIgnoreCase) && f.Tag.DiscCount > 0) { f.Tag.DiscCount = 0; removed++; }

        if (id3v1 && (f.TagTypesOnDisk & TL.TagTypes.Id3v1) != 0)
        {
            f.RemoveTags(TL.TagTypes.Id3v1);
            removed++;
        }
        if (removed > 0) f.Save();
        return removed;
    }

    /// <summary>A field's name as taggers write it: "ENCODED BY", "ENCODED_BY", "ENCODEDBY".</summary>
    private static IEnumerable<string> Variants(string name)
    {
        string n = name.Trim();
        yield return n;
        if (n.Contains(' ')) { yield return n.Replace(' ', '_'); yield return n.Replace(" ", ""); }
        if (n.Contains('_')) { yield return n.Replace('_', ' '); yield return n.Replace("_", ""); }
    }

    private static TL.ByteVector Atom(string name)
    {
        byte[] bytes = name.Select(c => (byte)c).ToArray();   // © is 0xA9, the rest is plain ASCII
        return new TL.ByteVector(bytes);
    }

    /// <summary>The field names of an Mp3tag action file (.mta): its "Remove fields" actions (type 9).</summary>
    public static List<string> FieldsFromMp3tagAction(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        string text;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        else if (bytes.Length > 1 && bytes[1] == 0) text = Encoding.Unicode.GetString(bytes);
        else text = Encoding.UTF8.GetString(bytes);

        List<string> fields = new();
        string? type = null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('[')) { type = null; continue; }
            if (line.StartsWith("T=", StringComparison.Ordinal)) type = line[2..];
            else if (line.StartsWith("F=", StringComparison.Ordinal) && type == "9")
                fields.AddRange(line[2..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return fields.Select(f => f.ToUpperInvariant()).Distinct().ToList();
    }

    // ================================================================ names in other forms

    /// <summary>The romanization of a name (set by the app: its <c>Romanizer</c>, with the user's edits). Null = none.</summary>
    public static Func<string, CancellationToken, Task<string?>>? Romanize { get; set; }

    /// <summary>The translation of a name (set by the app: its <c>NameTranslator</c>, in the chosen language). Null = none.</summary>
    public static Func<string, CancellationToken, Task<string?>>? Translate { get; set; }

    /// <summary>After a batch of lookups (the app saves its translations).</summary>
    public static Action? FormsDone { get; set; }

    /// <summary>What "Clean the tags" does with names: keep, romanized or translated forms, sort tags, the title's forms.</summary>
    public sealed record NameOptions(string Artist, string Title, string Album, bool AlbumArtistOriginal, bool Sort, bool KeepInTags, bool TranslateLatin)
    {
        public bool Active => Artist != "keep" || Title != "keep" || Album != "keep" || Sort || KeepInTags;
    }

    /// <summary>
    /// The name changes for one song (its current tags, after the tidy-ups): the artist, title and album in the chosen
    /// form; the album artist kept in the original (or set to it, when empty and the artist changed); the sort tags as the
    /// Latin forms of the artist and album artist; the title's romanization and translation in ROMANIZED / TRANSLATED.
    /// </summary>
    public static async Task<Dictionary<string, string>> NameChanges(IReadOnlyDictionary<string, string> tags, NameOptions o, NameForms forms, CancellationToken token)
    {
        string Tag(string key) => tags.TryGetValue(key, out string? v) ? v ?? "" : "";
        Dictionary<string, string> changes = new();
        void Set(string key, string value)
        {
            if (!string.Equals(Tag(key), value, StringComparison.Ordinal)) changes[key] = value;
        }
        async Task<string> As(string text, string mode) => mode == "keep" || text.Length == 0 ? text : await forms.Get(text, mode, token).ConfigureAwait(false);

        string artist = Tag("artist"), albumArtist = Tag("album_artist"), title = Tag("title"), album = Tag("album");
        string newArtist = await As(artist, o.Artist).ConfigureAwait(false);
        string newAlbumArtist = albumArtist;
        if (o.AlbumArtistOriginal && albumArtist.Length == 0 && newArtist != artist) newAlbumArtist = MusicBrainzLookup.MainArtist(artist);
        Set("artist", newArtist);
        Set("album_artist", newAlbumArtist);
        Set("title", await As(title, o.Title).ConfigureAwait(false));
        Set("album", await As(album, o.Album).ConfigureAwait(false));

        if (o.KeepInTags && title.Length > 0)
        {
            string romanized = await forms.Get(title, "romanized", token).ConfigureAwait(false);
            string translated = await forms.Get(title, "translated", token).ConfigureAwait(false);
            if (romanized != title) Set("romanized", romanized);
            if (translated != title && translated != romanized) Set("translated", translated);
        }
        if (o.Sort)
        {
            string latin = o.Artist == "translated" ? "translated" : "romanized";
            if (newArtist.Length > 0) Set("artist_sort", await As(newArtist, latin).ConfigureAwait(false));
            if (newAlbumArtist.Length > 0) Set("album_artist_sort", await As(newAlbumArtist, latin).ConfigureAwait(false));
        }
        return changes;
    }

    // ================================================================ tidy-ups

    public sealed record TidyOptions(bool YearOnly, bool Spaces, bool CaseWords, bool PublisherToLabel, bool TrimSpaces, bool TrackNumbers, bool ReleaseType = true);

    /// <summary>MusicBrainz's release types as they are written (Picard writes them in small letters: "album; live").</summary>
    private static readonly Dictionary<string, string> ReleaseTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["album"] = "Album", ["ep"] = "EP", ["single"] = "Single", ["broadcast"] = "Broadcast", ["other"] = "Other",
        ["compilation"] = "Compilation", ["soundtrack"] = "Soundtrack", ["live"] = "Live", ["remix"] = "Remix", ["dj-mix"] = "DJ-mix",
        ["mixtape/street"] = "Mixtape/Street", ["mixtape"] = "Mixtape", ["spokenword"] = "Spokenword", ["interview"] = "Interview",
        ["audiobook"] = "Audiobook", ["audio drama"] = "Audio drama", ["demo"] = "Demo", ["field recording"] = "Field recording",
        ["lp"] = "LP", ["cd"] = "CD",
    };

    /// <summary>"album; live" → "Album; Live", "ep" → "EP": each part capitalized, the separators kept.</summary>
    public static string NiceReleaseType(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value ?? "";
        if (ReleaseTypeNames.TryGetValue(value.Trim(), out string? whole)) return whole;
        return Regex.Replace(value, @"[^;,/|]+", m =>
        {
            string part = m.Value.Trim();
            if (part.Length == 0) return m.Value;
            string nice = ReleaseTypeNames.TryGetValue(part, out string? known) ? known
                        : part == part.ToLowerInvariant() || part == part.ToUpperInvariant() ? char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant() : part;
            return m.Value.Replace(part, nice);
        });
    }

    private static readonly (Regex Find, string Replace)[] CaseFixes =
    {
        (new Regex(@"\bFeat\b", RegexOptions.Compiled), "feat"),
        (new Regex(@"\bFt\.", RegexOptions.Compiled), "ft."),
        (new Regex(@"\bVs\b", RegexOptions.Compiled), "vs"),
        (new Regex(@"\bDj\b", RegexOptions.Compiled), "DJ"),
        (new Regex(@"\bMc\b", RegexOptions.Compiled), "MC"),
    };

    private static readonly string[] NameFields = { "title", "artist", "album", "album_artist", "composer", "disc_name" };

    /// <summary>What the tidy-ups would change in a song (the library's field names → new values; empty when nothing).</summary>
    public static Dictionary<string, string> Tidy(StoredTrack t, TidyOptions o)
    {
        Dictionary<string, string> changes = new();
        void Set(string key, string value)
        {
            if (value != t.Tag(key)) changes[key] = value;
        }

        foreach (string key in NameFields)
        {
            string value = t.Tag(key);
            if (value.Length == 0) continue;
            string v = value;
            if (o.Spaces) v = v.Replace("%20", " ").Replace('_', ' ');
            if (o.CaseWords) foreach ((Regex find, string replace) in CaseFixes) v = find.Replace(v, replace);
            if (o.TrimSpaces) v = Regex.Replace(v, @"\s{2,}", " ").Trim();
            Set(key, v);
        }
        if (o.YearOnly && Regex.Match(t.Tag("year"), @"\d{4}") is { Success: true } year) Set("year", year.Value);
        if (o.ReleaseType && t.Tag("release_type").Length > 0) Set("release_type", NiceReleaseType(t.Tag("release_type")));
        if (o.PublisherToLabel && t.Tag("label").Length == 0 && t.Tag("publisher").Length > 0)
        {
            changes["label"] = t.Tag("publisher");
            changes["publisher"] = "";
        }
        if (o.TrackNumbers)
            foreach (string key in new[] { "track_no", "disc_no" })
                if (Regex.Match(t.Tag(key), @"\d+") is { Success: true } number && number.Value.TrimStart('0') is { Length: > 0 } plain && plain != t.Tag(key))
                    changes[key] = plain;
        return changes;
    }

    // ================================================================ names from a pattern

    /// <summary>Patterns offered in the settings (Mp3tag's syntax). The first is the default.</summary>
    public static readonly string[] Patterns =
    {
        @"%albumartist%\%album%\$num(%track%,2). %title%",
        @"%albumartist%\%album% (%year%)\$num(%track%,2). %title%",
        @"%albumartist%\[%year% - ]%album%\[$num(%discnumber%,1)-]$num(%track%,2) - %title%",
        @"%albumartist%\%releasetype%\%album%\$num(%track%,2). %title%",
        @"%albumartist%\%album%\$num(%track%,2). %title%[ (%romanized%)]",
        @"%albumartist_romanized%\%album_romanized%\$num(%track%,2). %title_romanized%",
        @"%albumartist%\%releasetype%\%album%\$num(%track%,2). %title%[ (%translated%)]",
        @"%artist% - %title%",
    };

    /// <summary>
    /// A song's place from a pattern, Mp3tag style: %field% (title, artist, album, albumartist, year, genre, track,
    /// tracktotal, discnumber, disctotal, releasetype, label, publisher, media, composer, discsubtitle, grouping...),
    /// $num(x,n) zero-padded numbers, $if2(a,b) the first not empty, $upper(x), $lower(x), $left(x,n), $replace(x,a,b),
    /// [optional parts] (left out when a field in them is empty), "\" for folders. Each folder and file name is made safe
    /// for Windows. The extension is not included.
    /// </summary>
    public static string Format(string pattern, StoredTrack t, PatternContext? context = null)
    {
        string text = new Evaluator(pattern, t, context ?? PatternContext.Plain).Run();
        IEnumerable<string> parts = text.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(SafeName);
        return string.Join(Path.DirectorySeparatorChar, parts);
    }

    /// <summary>The full new path of a song: the root folder, the pattern, its own extension.</summary>
    public static string TargetPath(string root, string pattern, StoredTrack t, PatternContext? context = null) =>
        Path.Combine(root, Format(pattern, t, context)) + Path.GetExtension(t.Path).ToLowerInvariant();

    /// <summary>A file or folder name Windows accepts: no \ / : * ? " &lt; &gt; |, no dots or spaces at the end, not too long.</summary>
    public static string SafeName(string name)
    {
        StringBuilder sb = new(name.Length);
        foreach (char c in name)
        {
            sb.Append(c switch
            {
                ':' => " -",
                '"' => "'",
                '*' or '?' => "",
                '<' or '>' or '|' => "_",
                _ when c < 32 => "",
                _ => c.ToString(),
            });
        }
        string s = Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim().TrimEnd('.', ' ');
        if (s.Length > 120) s = s[..120].TrimEnd('.', ' ');
        if (s.Length == 0) s = "_";
        if (Regex.IsMatch(s, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$", RegexOptions.IgnoreCase)) s = "_" + s;
        return s;
    }

    /// <summary>What a pattern uses beside the song: the names' other forms (looked up first) and the field extras.</summary>
    public sealed record PatternContext(NameForms Forms, IReadOnlyList<FieldRule> Rules)
    {
        public static readonly PatternContext Plain = new(new NameForms(), Array.Empty<FieldRule>());
    }

    private static string Normal(string name) => name.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");

    /// <summary>
    /// A field of a song by its Mp3tag name, with its extras. "_romanized" / "_translated" after a name give that form
    /// (or the original when there is none: always a usable name); the bare %romanized% / %translated% are the title's,
    /// from the ROMANIZED / TRANSLATED tags or looked up, and empty when they would only repeat the title (for [optional] parts).
    /// </summary>
    public static string Field(StoredTrack t, string name, PatternContext? context = null)
    {
        PatternContext c = context ?? PatternContext.Plain;
        string n = Normal(name);
        string value;
        string ruleName = n;
        if (n is "romanized" or "translated")
        {
            string title = t.Tag("title");
            string own = t.Tag(n);
            value = own.Length > 0 ? own : c.Forms.Known(title, n);
            if (string.Equals(value, title, StringComparison.OrdinalIgnoreCase)) value = "";
        }
        else if (FormOf(n, out string baseName, out string form))
        {
            ruleName = baseName;
            string original = BaseField(t, baseName);
            string own = baseName == "title" ? t.Tag(form) : "";   // the file's ROMANIZED / TRANSLATED are the title's
            value = own.Length > 0 ? own : c.Forms.Known(original, form);
        }
        else value = BaseField(t, n);
        return ApplyRules(ruleName, value, c.Rules);
    }

    /// <summary>"artistromanized" → ("artist", "romanized").</summary>
    private static bool FormOf(string n, out string baseName, out string form)
    {
        foreach (string f in new[] { "romanized", "translated" })
            if (n.Length > f.Length && n.EndsWith(f, StringComparison.Ordinal))
            {
                baseName = n[..^f.Length];
                form = f;
                return true;
            }
        baseName = form = "";
        return false;
    }

    /// <summary>The first extra that fits the field and its value, or the value as it is.</summary>
    public static string ApplyRules(string field, string value, IReadOnlyList<FieldRule> rules)
    {
        if (value.Length == 0) return value;
        string n = Normal(field);
        foreach (FieldRule rule in rules)
        {
            if (Normal(rule.Field) != n) continue;
            string when = (rule.When ?? "").Trim();
            if (when.Length > 0 && when != "*" && !string.Equals(when, value.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
            return Dress(rule.Becomes ?? "{value}", value);
        }
        return value;
    }

    /// <summary>A rule's text with {value}, {plural}, {upper}, {lower} and {caps} filled in.</summary>
    public static string Dress(string template, string value) => template
        .Replace("{value}", value, StringComparison.OrdinalIgnoreCase)
        .Replace("{plural}", Plural(value), StringComparison.OrdinalIgnoreCase)
        .Replace("{upper}", value.ToUpper(CultureInfo.CurrentCulture), StringComparison.OrdinalIgnoreCase)
        .Replace("{lower}", value.ToLower(CultureInfo.CurrentCulture), StringComparison.OrdinalIgnoreCase)
        .Replace("{caps}", CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value.ToLower(CultureInfo.CurrentCulture)), StringComparison.OrdinalIgnoreCase)
        .Trim();

    /// <summary>The English plural of the last word: Album → Albums, EP → EPs, Remix → Remixes, Story → Stories, Live → Live.</summary>
    public static string Plural(string text)
    {
        string t = text.TrimEnd();
        if (t.Length == 0) return t;
        Match last = Regex.Match(t, @"[\p{L}]+$");
        if (!last.Success) return t;
        string word = last.Value, lower = word.ToLowerInvariant();
        if (lower is "live" or "other" or "music" or "media" or "audio" or "spokenword" or "series" or "data") return t;
        bool caps = word.Length > 3 && word == word.ToUpperInvariant();   // "ALBUM" → "ALBUMS"; short ones (EP, LP) → "EPs"
        string ending;
        if (Regex.IsMatch(lower, "(s|x|z|ch|sh)$")) ending = "es";
        else if (Regex.IsMatch(lower, "[^aeiou]y$")) { t = t[..^1]; ending = "ies"; }
        else ending = "s";
        return t + (caps ? ending.ToUpperInvariant() : ending);
    }

    /// <summary>The name forms a pattern will ask for: looked up (online when needed) before the songs are named.</summary>
    public static async Task Prepare(string pattern, IEnumerable<StoredTrack> songs, PatternContext context, CancellationToken token)
    {
        List<(string Base, string Form)> wanted = new();
        foreach (Match m in Regex.Matches(pattern, "%([^%]+)%"))
        {
            string n = Normal(m.Groups[1].Value);
            if (n is "romanized" or "translated") wanted.Add(("title", n));
            else if (FormOf(n, out string b, out string f)) wanted.Add((b, f));
        }
        if (wanted.Count == 0) return;
        foreach (StoredTrack song in songs)
            foreach ((string b, string f) in wanted.Distinct())
            {
                string original = BaseField(song, b);
                if (original.Length > 0) await context.Forms.Get(original, f, token).ConfigureAwait(false);
            }
        FormsDone?.Invoke();
    }

    /// <summary>An album of another release version (Japanese, Deluxe…) goes to a folder of its own: the name and
    /// " - Version" (Settings › Library › Version folders). The plain versions (Normal, Standard…) keep the name.</summary>
    public static bool VersionFolders { get; set; } = true;

    private static string AlbumWithVersion(StoredTrack t)
    {
        string album = t.Tag("album");
        string version = t.Tag("release_version").Trim();
        if (!VersionFolders || version.Length == 0 || album.Length == 0) return album;
        if (version.ToLowerInvariant() is "normal" or "standard" or "original" or "regular") return album;
        return album + " - " + version;
    }

    private static string BaseField(StoredTrack t, string name)
    {
        string n = Normal(name);
        return n switch
        {
            "title" => t.Tag("title"),
            "artist" => t.Tag("artist"),
            "album" => AlbumWithVersion(t),
            "albumartist" or "band" => t.Tag("album_artist").Length > 0 ? t.Tag("album_artist") : t.Tag("artist"),
            "year" or "date" => t.Tag("year"),
            "genre" => FirstOf(t.Tag("genre")),
            "track" or "tracknumber" => t.Tag("track_no"),
            "tracktotal" or "totaltracks" => t.Tag("track_count"),
            "discnumber" or "disc" => t.Tag("disc_no"),
            "disctotal" or "totaldiscs" => t.Tag("disc_count"),
            "releaseversion" or "version" => t.Tag("release_version"),
            "releasetype" => NiceReleaseType(t.Tag("release_type")),
            "label" => t.Tag("label"),
            "publisher" => t.Tag("publisher"),
            "media" or "mediatype" => t.Tag("media_type"),
            "composer" => t.Tag("composer"),
            "conductor" => t.Tag("conductor"),
            "discsubtitle" or "setsubtitle" or "discname" => t.Tag("disc_name"),
            "grouping" or "contentgroup" => t.Tag("grouping"),
            "work" => t.Tag("work"),
            "movement" or "movementnumber" => t.Tag("movement"),
            "movementname" => t.Tag("movement_name"),
            "section" or "part" or "act" => t.Tag("section"),
            "franchise" or "series" => t.Tag("franchise"),
            "soundtracktype" => t.Tag("st_type"),
            "soundtrackfor" => t.Tag("st_title").Length > 0 ? t.Tag("st_title") : t.Tag("album"),
            // the kind as a folder name (Games, Movies, TV Shows, Anime; "" unknown) and the title alone (no album fallback)
            "soundtrackkind" => (t.Tag("st_type").Trim().ToLowerInvariant()) switch
            {
                "game" or "games" or "video game" => "Games",
                "movie" or "movies" or "film" => "Movies",
                "tv" or "show" or "shows" or "series" or "tv show" => "TV Shows",
                "anime" => "Anime",
                "" => "",
                string other => char.ToUpperInvariant(other[0]) + other[1..],
            },
            "soundtracktitle" => t.Tag("st_title"),
            "category" => t.Tag("category"),
            "mood" => t.Tag("mood"),
            "bpm" => t.Tag("bpm"),
            "filename" => Path.GetFileNameWithoutExtension(t.Path),
            "extension" => Path.GetExtension(t.Path).TrimStart('.'),
            "codec" => t.Codec,
            _ => "",
        };
    }

    private static string FirstOf(string multi)
    {
        int cut = multi.IndexOfAny(new[] { ';', '\\' });
        return (cut >= 0 ? multi[..cut] : multi).Trim();
    }

    /// <summary>Reads a pattern once, left to right (fields, functions, optional parts).</summary>
    private sealed class Evaluator
    {
        private readonly string s;
        private readonly StoredTrack track;
        private readonly PatternContext context;
        private int i;

        public Evaluator(string pattern, StoredTrack track, PatternContext context)
        {
            s = pattern;
            this.track = track;
            this.context = context;
        }

        public string Run() => Sequence(stopAt: '\0', out _);

        /// <summary>Text up to <paramref name="stopAt"/> (or a top-level comma inside a function); empty = a field in it was empty.</summary>
        private string Sequence(char stopAt, out bool empty, bool inArgs = false)
        {
            StringBuilder sb = new();
            empty = false;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == stopAt || (inArgs && (c == ',' || c == ')'))) break;
                if (c == '%')
                {
                    int end = s.IndexOf('%', i + 1);
                    if (end < 0) { sb.Append(s[i..]); i = s.Length; break; }
                    string value = Field(track, s[(i + 1)..end], context).Replace('\\', '_').Replace('/', '_');   // "AC/DC" is one folder, not two
                    if (value.Length == 0) empty = true;
                    sb.Append(value);
                    i = end + 1;
                }
                else if (c == '[')
                {
                    i++;
                    string inner = Sequence(']', out bool innerEmpty);
                    if (i < s.Length && s[i] == ']') i++;
                    if (!innerEmpty) sb.Append(inner);
                }
                else if (c == '$' && Regex.Match(s[(i + 1)..], @"^([a-z0-9_]+)\(", RegexOptions.IgnoreCase) is { Success: true } fn)
                {
                    i += 1 + fn.Length;
                    List<string> args = new();
                    bool anyEmpty = false;
                    while (i < s.Length)
                    {
                        args.Add(Sequence('\0', out bool argEmpty, inArgs: true));
                        anyEmpty |= argEmpty;
                        if (i < s.Length && s[i] == ',') { i++; continue; }
                        if (i < s.Length && s[i] == ')') { i++; break; }
                    }
                    string result = Call(fn.Groups[1].Value.ToLowerInvariant(), args);
                    if (result.Length == 0 && anyEmpty) empty = true;
                    sb.Append(result);
                }
                else if (c == '\'' && s.IndexOf('\'', i + 1) is int q and > 0)
                {
                    sb.Append(s, i + 1, q - i - 1);   // 'quoted text' as it is
                    i = q + 1;
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
            return sb.ToString();
        }

        private static string Call(string name, List<string> a)
        {
            string A(int n) => n < a.Count ? a[n] : "";
            int N(int n) => int.TryParse(A(n).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
            switch (name)
            {
                case "num":
                    {
                        Match m = Regex.Match(A(0), @"\d+");
                        if (!m.Success) return "";
                        string digits = m.Value.TrimStart('0');
                        if (digits.Length == 0) digits = "0";
                        return digits.PadLeft(Math.Max(1, N(1)), '0');
                    }
                case "if2": return A(0).Length > 0 ? A(0) : A(1);
                case "if3": return a.FirstOrDefault(x => x.Length > 0) ?? "";
                case "upper": return A(0).ToUpper(CultureInfo.CurrentCulture);
                case "lower": return A(0).ToLower(CultureInfo.CurrentCulture);
                case "caps": return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(A(0).ToLower(CultureInfo.CurrentCulture));
                case "left": return A(0).Length <= N(1) ? A(0) : A(0)[..Math.Max(0, N(1))];
                case "right": return A(0).Length <= N(1) ? A(0) : A(0)[^Math.Max(0, N(1))..];
                case "replace":
                    {
                        string v = A(0);
                        for (int k = 1; k + 1 < a.Count; k += 2) if (a[k].Length > 0) v = v.Replace(a[k], a[k + 1]);
                        return v;
                    }
                case "trim": return A(0).Trim();
                case "regexp":
                    try { return Regex.Replace(A(0), A(1), A(2)); }
                    catch { return A(0); }
                default: return string.Join(",", a);
            }
        }
    }

    // ================================================================ moving files

    /// <summary>Picture files that belong to an album's folder (moved or copied along with its songs).</summary>
    public static bool IsFolderPicture(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp"
               && (name is "cover" or "folder" or "front" or "album" or "albumart" or "albumartsmall" or "back" or "disc" or "cd" or "artist" or "thumb"
                   || name.StartsWith("albumart", StringComparison.Ordinal) || name.StartsWith("cover", StringComparison.Ordinal));
    }

    /// <summary>A free path: the same name, or "name (2)", "name (3)"... when it is taken by another file.</summary>
    public static string FreePath(string wanted, string? itself = null)
    {
        if (!File.Exists(wanted) || string.Equals(wanted, itself, StringComparison.OrdinalIgnoreCase)) return wanted;
        string dir = Path.GetDirectoryName(wanted) ?? "";
        string name = Path.GetFileNameWithoutExtension(wanted);
        string ext = Path.GetExtension(wanted);
        for (int n = 2; n < 1000; n++)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, name + " " + Guid.NewGuid().ToString("N")[..6] + ext);
    }

    /// <summary>
    /// Moves (or copies) one file to its new place, with its lyrics (.lrc, .txt of the same name). A change of case only
    /// (Windows sees the same file) goes through a temporary name. Returns the path it ended at.
    /// </summary>
    public static string MoveFile(string from, string to, bool copy)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        bool sameFile = string.Equals(Path.GetFullPath(from), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase);
        if (sameFile && from == to) return from;
        string target = sameFile ? to : FreePath(to);
        // (a file still held a moment by someone — the copy that just put it in the new-music folder, a tag reader,
        // the antivirus — is tried again a few times before giving up)
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (copy) File.Copy(from, target, overwrite: false);
                else if (sameFile)
                {
                    string temp = target + ".moving";
                    File.Move(from, temp);
                    File.Move(temp, target);
                }
                else File.Move(from, target);
                break;
            }
            catch (IOException ex) when (attempt < 6 && ex is not FileNotFoundException and not DirectoryNotFoundException && File.Exists(from) && !File.Exists(target))
            {
                Thread.Sleep(400 + attempt * 300);
            }
        }

        // the lyrics next to it, renamed the same way
        foreach (string ext in new[] { ".lrc", ".txt" })
        {
            string side = Path.ChangeExtension(from, ext);
            if (!File.Exists(side)) continue;
            string sideTarget = FreePath(Path.ChangeExtension(target, ext));
            try
            {
                if (copy) File.Copy(side, sideTarget);
                else File.Move(side, sideTarget);
            }
            catch { /* the song moved; its lyrics stay where they were */ }
        }
        return target;
    }

    /// <summary>Files that go with an album's folder but aren't songs: its pictures (any name), a soundtrack.json, PDF
    /// booklets. They follow the songs when the folder is emptied.</summary>
    private static bool IsAlbumExtra(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string name = Path.GetFileName(path).ToLowerInvariant();
        return IsFolderPicture(path) || ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".pdf"
               || name == "soundtrack.json";
    }

    /// <summary>Files left in a folder that nobody needs once its songs are gone.</summary>
    private static bool IsLeftover(string path)
    {
        string name = Path.GetFileName(path);
        return Path.GetExtension(path).ToLowerInvariant() is ".m3u" or ".m3u8" or ".cue" or ".log" or ".nfo" or ".sfv" or ".accurip" or ".ffp" or ".md5" or ".url" or ".db"
               || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// After the songs of a folder moved: what goes with the album (its pictures, a soundtrack.json and its pictures,
    /// PDF and booklet folders) goes to where they went (copied when copying; moved when the old folder is to be emptied),
    /// and a folder left with nothing but leftovers (.m3u, .cue, .log, .nfo, .sfv, desktop.ini) is deleted, then its
    /// empty parents (never past <paramref name="stopAt"/>).
    /// </summary>
    public static void CarryPicturesAndClean(string oldFolder, string newFolder, bool copy, bool deleteEmpty, IEnumerable<string> stopAt)
    {
        try
        {
            if (!Directory.Exists(oldFolder)) return;
            bool songsLeft = Directory.EnumerateFiles(oldFolder).Any(f => TagIO.IsAudio(f));
            bool move = !copy && deleteEmpty && !songsLeft;   // (the folder is being emptied: its extras go, not copies of them)
            if (!string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase))
            {
                foreach (string extra in Directory.EnumerateFiles(oldFolder).Where(f => move ? IsAlbumExtra(f) : IsFolderPicture(f)).ToList())
                {
                    string target = Path.Combine(newFolder, Path.GetFileName(extra));
                    Directory.CreateDirectory(newFolder);
                    if (File.Exists(target))
                    {
                        if (move) File.Delete(extra);   // (the same picture already there)
                        continue;
                    }
                    if (move) File.Move(extra, target);
                    else File.Copy(extra, target);
                }
                // the booklet's own folder (Booklet, Scans, Artwork...) goes along
                if (move)
                    foreach (string sub in Directory.EnumerateDirectories(oldFolder).Where(Booklets.IsBookletFolder).ToList())
                    {
                        string target = Path.Combine(newFolder, Path.GetFileName(sub));
                        if (Directory.Exists(target)) continue;
                        Directory.Move(sub, target);
                    }
            }
            if (copy || !deleteEmpty) return;
            string[] keep = stopAt.Select(s => Path.GetFullPath(s).TrimEnd('\\')).ToArray();
            string? dir = oldFolder;
            while (dir != null && Directory.Exists(dir) && !keep.Contains(Path.GetFullPath(dir).TrimEnd('\\'), StringComparer.OrdinalIgnoreCase))
            {
                string[] files = Directory.GetFiles(dir);
                bool leftovers = files.All(f => IsFolderPicture(f) || IsLeftover(f));
                if (!leftovers || Directory.GetDirectories(dir).Length > 0) break;
                foreach (string f in files) File.Delete(f);
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Mark("organizar: pasta " + oldFolder + ": " + ex.Message);
        }
    }
}

/// <summary>
/// Names in other forms for one batch: the romanized and translated forms of each name, looked up once. A name already in
/// Latin letters is its own romanization (and its own translation, unless Latin names are translated too); a name with
/// no translation falls back to its romanization, so a "translated" name is always readable.
/// </summary>
public sealed class NameForms
{
    private readonly Dictionary<string, string> known = new();
    private readonly bool translateLatin;

    public NameForms(bool translateLatin = false)
    {
        this.translateLatin = translateLatin;
    }

    /// <summary>A form already looked up in this batch (the name itself when not).</summary>
    public string Known(string text, string form) => known.TryGetValue(form + "|" + text, out string? v) ? v : text;

    /// <summary>The form of a name ("romanized" or "translated"), looked up the first time.</summary>
    public async Task<string> Get(string text, string form, CancellationToken token)
    {
        if (text.Length == 0) return text;
        string key = form + "|" + text;
        if (known.TryGetValue(key, out string? hit)) return hit;
        bool foreign = Romanizer.NeedsRomanization(text);
        string result = text;
        try
        {
            if (form == "translated" && (foreign || translateLatin) && TagTools.Translate != null)
                result = await TagTools.Translate(text, token).ConfigureAwait(false) ?? "";
            if ((form == "romanized" || result.Length == 0 || result == text) && foreign && TagTools.Romanize != null)
                result = await TagTools.Romanize(text, token).ConfigureAwait(false) ?? "";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CrashLog.Mark("nomes (" + text + "): " + ex.Message);
            result = "";
        }
        if (string.IsNullOrWhiteSpace(result)) result = text;
        known[key] = result.Trim();
        return known[key];
    }
}
