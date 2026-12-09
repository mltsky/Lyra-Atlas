# Design conventions

The rules every screen, menu and feature follows, so that something new looks and works like what is already there. Check new work against this page before delivering it, and add a rule here when a new pattern appears.

## Visual

**Colors**

- Text has three levels from the theme: **text** (titles, names), **secondary** (the line under a name, meta) and **dim** (counts, hints, empty states). Never hard-code white or grey text.
- The **selection color** (the theme's accent, or the cover's when *highlight colour from the album* is on) marks only the controller's cursor. That means rows (through the *Selection highlight* style), the ring around tiles, cards and covers, the ring on a focused button, and the playing song.
- The **category color** marks *where you are*, never the cursor:
  - **Classical:** gold `#E0A84A`.
  - **Soundtracks:** violet `#A68BFF`.
  - **Modern:** blue `#3AA0FF`.

  Where it appears:
  - the category pill shown;
  - the current tab's underline;
  - the counts on composer cards;
  - a work's facts;
  - a recording's year;
  - a shelf's "GAME / MOVIE" label;
  - the release's MusicBrainz line in the review.

  In Modern, those places use the secondary color.
- Quiet surfaces are white at low opacity: about `0x12`–`0x18` at rest and `0x24`–`0x2A` when chosen. Don't use opaque greys; the background shows through.

**Shapes and type**

- **Rows** use the theme's row radius and get their selection from `ScreenTheme.Mark.Apply(row, null, …)`: the row draws the side bar itself, so its left corners are rounded like the menus' and the settings' (never a separate bar element, never a custom highlight).
- **Covers** use the library cover radius (`Look.CoverRadius`).
- **Artist pictures** use the chosen artist shape (`ShapedImage`).
- **Pills** are fully round (999). Cards use 12–14.
- Tabs, page titles and pill labels use the **title font** (`Style.TitleFont`). Everything else uses the menu font.
- **Headings inside lists** (disc, form, composer) look the same everywhere:
  - semibold;
  - in the selection color;
  - uppercase when *UPPERCASE tabs* is on;
  - skipped by the cursor.

**Choice buttons (categories, periods, the review's buttons)**

- No pill shapes, no cards behind a row of buttons. They draw through `PillLook`, which uses the lists' own selection marks (`SelectionMark`). By default that is *exactly* the selection highlight chosen in the settings; any other selection style, or text only, can be picked.
- The exception is the desktop mode's settings card: its switches and choices are round on purpose (a round track and knob, round choice buttons), to match the mouse-oriented window.
- The chosen one is marked in its color (the category's by default). The cursor on a button is the normal selection highlight.
- A new group of choice buttons gets its own *look* and *color* settings.
- Controller buttons shown on screen (LT/RT beside the categories, LB/RB beside the tabs) are the real glyphs of the controller style chosen (`Host.HintGlyph`), never hand-drawn boxes.
- Nothing sits under the tabs: counts and the search go at the top right, and the tabs shrink when they don't fit.

**Alternative looks (home styles, settings styles)**

- A screen that has styles keeps one set of entries, rows and actions: the styles only arrange them. A new setting or menu entry appears in every style without extra work.
- Tiles and cards use the same fills (white at 9% / 15% when chosen), a 3 px accent ring for the chosen tile, and 14–16 px corners. Rows inside them still use the theme's SelectionMark.
- Every style is complete with a controller (D-pad moves, A opens, B goes back, LB / RB for tabs) and with the mouse (hover chooses, click opens).

**Pages**

- A person's page (an artist, composer or performer) has the side panel with the photo and biography.
- A page about a thing (a work, a franchise, a game) gets its pictures from sources made for that thing (IGDB for games, TMDB for movies, AniList for anime), never from the artist picture choosers. It has its name across the top instead, with "‹ where Back goes" above it (clickable), a line of facts under it, and the cover as the background. It never shows a person's photo.

**Pictures**

Pictures of things (games, shows, franchises) have a **shape** setting per tab (their own shape, or square, 2:3, 3:4, 4:3, 16:9); people keep the artist shape.

Every list can also be shown as **Cards in a list** (`DetailCard`): one card per row, with the picture, the name, a line about it, a line in the category's color, and a few lines of description. Every list view that shows pictures can hide them. A "names only" view exists wherever pictures do. A missing picture falls back to the cover of the first album, then to an empty translucent square, never to a broken image.

## Layout and navigation (controller first)

**Controller**

- Everything can be reached and used with the d-pad and A/B alone. The mouse and keyboard are extras.
- **↑ at the top of a list reaches the buttons above it.** That means the work's recordings, the period buttons, then the category switch. **↓** comes back to the list, and **B** leaves the buttons.
- While buttons above the list are chosen, the list dims to 70%.
- **LB / RB** move between siblings. In the library that is the tabs; on a work's page it is the recordings. **LT / RT** switch category (or jump by letter, by setting).
- **← →** move inside a row of choices: shelves, recordings, pills. Past the first item, ← reaches the button on the left of the page (the artist's videos).
- **A** opens or plays. **B** goes up one level, and the first B clears a search. **Y** goes to Now Playing.
- The cursor never stops on a heading.

**Mouse**

- Every button can be clicked, and hovering a list item selects it (when *select on hover* is on).
- A click inside a row on a smaller target (an album on a shelf, a recording card) acts on that target and doesn't fall through to the row.

**Hints**

The hints at the bottom show only the buttons that do something now. Their wording follows the page: "Composer options", "Other recording".

## Menus

**View options vs. item options**

There are two menus everywhere:
- **View options** (Select / O): how the list looks. That includes search, sort, filters, view, size, pictures and *Reset this tab's view*. Shortcuts to other screens go last.
- **Item options** (X / T): actions on what is selected. They are grouped with `MenuGroups`:
  - Track/Movement
  - Queue
  - Playlists
  - Favorites & rating
  - Tags
  - Artist/Composer/Performer/Franchise
  - Plugins

  A group with one item shows it directly.

**View options** are grouped too: *Search* first, then **Look** (view, size, pictures, reset), **Sort**, **Show** (filters), and the shortcuts to other screens last.

**Group order**

Item options always come in the same order:
1. the track (or movement);
2. play and queue;
3. the work or album;
4. the composer, performer, franchise or artist;
5. favorites and rating;
6. tags and files;
7. playlists;
8. plugins.

The thing's own details (a work's details, a composer's years, pictures) go in its group, and anything that writes tags goes in *Tags and files*.

**Words follow the tab**

Use a composer, performer or franchise rather than "artist", a work rather than "album", a movement rather than "track". Add the noun's keys (`library.opt_play_<noun>`, `hint.<noun>_options`, `menu.kind_<noun>`…) and use `Named(prefix, noun, fallback)`. A missing key falls back to the general word. This also covers filters (`library.<noun>_filter`), toasts (`toast.<noun>_favorited`) and empty names (`library.unknown_<noun>`). Things that only make sense for a person (the artist's videos, a biography) are hidden on franchises and titles.

**Item conventions**

- Items that open a text entry or another menu end with "…".
- Toggles and choices show their value on the right and change with ← → without closing the menu (`KeepOpen`).
- Every sub-menu ends with **‹ Back** (`IsBack`), which returns to the menu it came from.
- A yes/no question puts the safe answer first.

**Per-tab settings**

Each library tab keeps its own view, in each category. That covers the view, size, pictures and sort, and the pages under the tab have their own too (`AppConfig.TabViews`, keyed `category/tab[/page]`). Until a tab is changed, it uses the general setting or the theme's.

## Features

**Languages**

Every visible text is a key in `app/Languages/en.json`, `pt-BR.json` and `es.json`, added in all three at once. Keep the wording short and plain, and keep labels in sentence case.

**Every setting explains itself:** besides its short label, it has a `<label key>.help` text (one or two sentences: what it does, what the choices mean, what the default is). It shows under the settings list when the row is chosen.

**Settings**

- A new setting goes in the closest existing group, with a sensible default.
- Labels are short nouns or verbs ("Download art", "Keep details in", "Tabs…"). Don't use a category name as a prefix ("Soundtracks: …"); put the rows under a header with that name instead. The explanation goes in `.help`.
- It is listed in `docs/settings.md` (and in the feature's page).
- Changing it takes effect at once (`Restyle`, `Relayout`) without a restart, unless it says otherwise.

**Network and privacy**

- Anything new that reaches the internet runs in the engine, in the background, one request at a time, and is cached in `%AppData%\HtpcPlayer`. Examples are `composers.json`, `works.json` and `covers\`.
- It can be turned off, and it gets a row in `docs/privacy.md` saying what is sent.
- What is found about the user's music is kept beside it, in files of its own, when it belongs to an album or folder (`soundtrack.json`). It isn't hidden in the app or forced into tags. The format is documented for other programs (`docs/soundtrack-files.md`), and the app reads the file back before looking anything up.
- No site is scraped against its terms (for that reason Rate Your Music and IGN are not used). A site without an API but with a published database (LaunchBox) is downloaded whole, only when asked, and searched on the computer.
- Several sites for the same thing make an ordered list the user can reorder and switch off (A toggles, ← → move), with the ones missing a key marked. The first one that answers wins; pictures can also be picked by hand from all of them in a gallery.

**Feedback**

- Long work reports its progress and result in a toast.
- Results that arrived by themselves stay quiet unless the user asked for a notice.
- Failures say what to do, for example where to put a token.

**Editing**

Anything the app shows about an item can be corrected from that item's options. That covers tags, composer years and a work's details. Typed-in values are kept and win over what was looked up.

**Every delivery**

1. Bump the version (build.ps1, `MainWindow.BuildId`, `LocalBridge.EngineVersion`, installer, plugin, both `.csproj`).
2. Add the new `CHANGELOG.md` section.
3. Update the docs pages the change touches.
