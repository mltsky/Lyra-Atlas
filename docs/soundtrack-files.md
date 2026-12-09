---
title: Soundtrack files
---
# Soundtrack files (`soundtrack.json`)

What the player finds out about a soundtrack is kept in the album's own folder. That covers the game, movie or show it is for, what kind it is, its year, studio, description and art, and its franchise. This is a small JSON file with pictures beside it, not the songs' tags. The player reads these files back, and any other program (a launcher, a media server, a script) can read them or import them.

This is the default (*Settings › Tags and files › Categories › Soundtracks › Keep details in: Album folders*). The other choices are *This app only* (nothing next to your music) and *Song tags* (FRANCHISE, SOUNDTRACK FOR and SOUNDTRACK TYPE).

## What is in the folder

```
Final Fantasy VII Original Soundtrack/
├── 01. Prelude.flac
├── …
├── soundtrack.json
├── soundtrack-cover.jpg         the game's cover
├── soundtrack-background.jpg    a wide picture of the game (artwork, hero or backdrop)
├── franchise-cover.jpg          the franchise's picture
└── franchise-background.jpg     the franchise's wide picture
```

An album split into disc folders (`CD1`, `Disc 2`) gets one file, in the folder above them. Pictures are written only when *Download art* is on and one was found. A missing picture simply has no file, and its field is `""`.

## The format

```json
{
  "format": "htpc-soundtrack/1",
  "album": "Final Fantasy VII Original Soundtrack",
  "edited": false,
  "for": {
    "title": "Final Fantasy VII",
    "kind": "Game",
    "year": "1997",
    "studio": "Square",
    "description": "Final Fantasy VII is a 1997 role-playing video game…",
    "cover": "soundtrack-cover.jpg",
    "background": "soundtrack-background.jpg",
    "source": "IGDB",
    "standalone": false
  },
  "franchise": {
    "name": "Final Fantasy",
    "since": "1987",
    "description": "Final Fantasy is a Japanese fantasy media franchise…",
    "cover": "franchise-cover.jpg",
    "background": "franchise-background.jpg",
    "source": "Wikipedia, IGDB"
  }
}
```

| Field | What it is |
| --- | --- |
| `format` | Always `htpc-soundtrack/1` for this version. A later version that changes a field's meaning gets a new number; new fields may be added without one, so ignore the ones you don't know. |
| `album` | The album's name (its ALBUM tag) when the file was written. |
| `edited` | `true` when something was changed by hand in the player (*Edit details…*, *It's a…*, *Find the right game…*). The player then lets these values win over the songs' tags. |
| `for.title` | The game, movie, show or anime the album is for. This is what the SOUNDTRACK FOR tag would hold. |
| `for.kind` | `Game`, `Movie`, `TV` or `Anime` (the SOUNDTRACK TYPE tag). Empty when unknown. |
| `for.year` | Its release year, as text (`"1997"`). |
| `for.studio` | The developer, studio or network. |
| `for.description` | A few lines about it, in the language it was found in. |
| `for.cover`, `for.background` | File names, relative to this folder (`""` when none). |
| `for.source` | Where it was found: `IGDB`, `Steam`, `AniList`, `TVmaze`, `TMDB`, `Wikipedia`… |
| `for.standalone` | `true` when it was marked *Not part of a franchise*: it has no franchise, whatever its FRANCHISE tag says, and the player won't give it one. Older files don't have it (`false`). |
| `franchise` | Only when the album has one. `name` is what the FRANCHISE tag would hold, `since` is its first year, and the rest is as above. |

All text is UTF-8, and every value is a string except `edited` and `for.standalone`.

## How the player uses it

- **Reading** (with *Album folders*). For each soundtrack album, the player first looks for `soundtrack.json` in its folder. If there is one, the player uses it and looks nothing up online. That works on another computer, after a reinstall, or with a file you wrote by hand. *Find the right game…* (album options) ignores the file and writes a new one with the result you choose.
- **Writing.** The file is written when something is found online, when the franchise's details arrive later (every album of that franchise gets them), when you change a detail by hand, and when you pick new pictures (*Change pictures…* or *Change franchise pictures…*, from a source of your choice).
- **Tags still count.** A song's own FRANCHISE, SOUNDTRACK FOR and SOUNDTRACK TYPE tags win over the file, unless the file says `"edited": true`. *Write the details into the tags…* copies the file's values into the tags.
- **Writing by hand.** Only `format` and `for.title` (or `franchise.name`) are needed. Leave out what you don't know. Picture names can be any file in the folder (`"cover": "folder.jpg"`).

## Reading it from other programs

**Python**

```python
import json, pathlib

def soundtrack(folder):
    path = pathlib.Path(folder) / "soundtrack.json"
    if not path.exists():
        return None
    data = json.loads(path.read_text(encoding="utf-8"))
    if not data.get("format", "").startswith("htpc-soundtrack/"):
        return None
    info = data.get("for", {})
    cover = info.get("cover")
    return {
        "title": info.get("title", ""),
        "kind": info.get("kind", ""),
        "year": info.get("year", ""),
        "franchise": data.get("franchise", {}).get("name", ""),
        "cover": str(path.parent / cover) if cover else None,
    }

# every soundtrack under a music folder
for f in pathlib.Path(r"D:\Music\Soundtracks").rglob("soundtrack.json"):
    print(soundtrack(f.parent))
```

**PowerShell** (a CSV of every soundtrack in a folder):

```powershell
Get-ChildItem 'D:\Music\Soundtracks' -Recurse -Filter soundtrack.json | ForEach-Object {
    $s = Get-Content $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    [pscustomobject]@{
        Folder    = $_.DirectoryName
        Title     = $s.for.title
        Kind      = $s.for.kind
        Year      = $s.for.year
        Franchise = $s.franchise.name
    }
} | Export-Csv soundtracks.csv -NoTypeInformation -Encoding UTF8
```

**C#** (`System.Text.Json`):

```csharp
using System.Text.Json;

record For(string title, string kind, string year, string studio, string description, string cover, string background, string source);
record Franchise(string name, string since, string description, string cover, string background, string source);
record Soundtrack(string format, string album, bool edited, For @for, Franchise? franchise);

Soundtrack? Read(string folder)
{
    string file = Path.Combine(folder, "soundtrack.json");
    if (!File.Exists(file)) return null;
    Soundtrack? s = JsonSerializer.Deserialize<Soundtrack>(File.ReadAllText(file));
    return s?.format?.StartsWith("htpc-soundtrack/") == true ? s : null;
}
```

## Importing into other apps

- **Tags.** To put the details into the songs (for apps that only read tags), use *Write the details into the tags…* in the player, or a script that writes `for.title` into SOUNDTRACK FOR, `for.kind` into SOUNDTRACK TYPE and `franchise.name` into FRANCHISE (for example with Mutagen or TagLib).
- **Picture formats.** The pictures are always JPEG (`.jpg`), or PNG (`.png`) when they have transparency; pictures sites send as WebP or AVIF are converted first. Read the name from `soundtrack.json` rather than assuming `.jpg`.
- **Artwork.** Media servers and launchers that look for a picture in the album's folder can be pointed at `soundtrack-cover.jpg`, or the file can be copied to the name they expect (`folder.jpg`, `cover.jpg`, `fanart.jpg` for the background).
- **Game launchers** (Playnite and others): `for.title`, `for.year` and `franchise.name` match a game in the launcher's library by name. Then `soundtrack-cover.jpg` and `soundtrack-background.jpg` can be its cover and background, and the album's folder can be linked as its soundtrack.

## Where else things are kept

The player also keeps everything it found in `%AppData%\HtpcPlayer\library` (`soundtracks.json`, `franchises.json`, and the pictures in `soundtrack_art`). That is so it works with *This app only*, and for albums in folders it can't write to (a read-only share, for instance). Deleting a folder's `soundtrack.json` doesn't delete the app's copy. *Find the right game…* replaces both.
