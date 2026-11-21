# ClickTo: Speech — Technical Specification

**Project naming:** `ClickToSpeech.*`, following ClickTo: Slideshow. `Img2PDF` (now ClickToPDF) was the only app
to use an internal codename, and it stays the exception (decided 2026-10-02).
**Product name:** ClickTo: Speech
**Target:** Windows 11 (22H2+), Windows 10 20H1+ as secondary
**Distribution:** Microsoft Store
**Status:** greenfield; Store name reserved in Partner Center. Shared app chrome (About dialog,
diagnostics, theme, title bar, rating prompt, cross-promo panel) comes from the `Bureau.Common`
library as a git submodule. Moderate source-level reuse of app logic from ClickTo: Slideshow
(`ClickToSlideshow`, the newer and preferred source) and ClickTo: PDF
(`ClickToPDF`).
**Start here:** §0 — how this app sits on the shared repo, and the family behaviour it inherits.

---

## 0. Building on the family

This app joins two shipped siblings. Most of what is not in this spec is already decided in
**`Bureau.Common`**, the shared repo, and this spec deliberately does not repeat it.

### Read these first, in this order

| Document | What it settles |
|---|---|
| `external/Bureau.Common/docs/new-app-checklist.md` | Every step from empty repo to first working window, in order. Follow it literally |
| `external/Bureau.Common/docs/app-conventions.md` | Window layout, theme, About dialog, behaviour, shell extension, localization, release notes |
| `external/Bureau.Common/docs/lessons.md` | Build toolchain, MSIX, WinUI traps, **testing the running app safely**, Store submission |
| `external/Bureau.Common/docs/family-guide.md` | Store identities (§0), listing copy, icons, screenshots |
| `external/Bureau.Common/CLAUDE.md` | The shared library's own rules, before changing anything in it |

`family-context.md` is imported into this repo's `CLAUDE.md`, so every session already has the
one-page family overview.

**Where this spec and `app-conventions.md` disagree, the conventions win** — unless §0.4 below
says explicitly why this app differs. Raise a conflict rather than quietly diverging.

### 0.1 How the shared repo is consumed

- `Bureau.Common` is a **git submodule at `external/Bureau.Common`, pinned to one commit.** The
  pin is the point: an old Store build can be rebuilt exactly, chrome included.
- `git clone --recurse-submodules`. After a pull that moves the pin, run
  `git submodule update --init` — without it `external/Bureau.Common` is empty and the build
  fails on a missing project.
- Add the project to the `.sln`; only `<Name>.App` carries the `ProjectReference`.
- **Shared chrome changes happen in `Bureau.Common`:** commit and push there first, then bump
  this repo's pin. Never edit files under `external/` as if they belonged to this repo.
- Its rules that bite most often:
  - **no network calls, ever** — the cross-promo list is hardcoded for exactly that reason;
  - strings in that library use **its own** resource map (`Strings.Get`); a parameterless
    `ResourceLoader` would read the app's map instead;
  - its XAML `x:Uid` keys need the property suffix (`.Text`, `.Content`) or they render blank
    with no error;
  - `AppVersion` reads the **entry assembly**, so it reports this app's version, not the
    library's;
  - WindowsAppSDK stays at the family version (2.3.1), in step with the apps.

### 0.2 What comes from where

| Layer | Source | Note |
|---|---|---|
| About dialog, cross-promo panel, rating prompt, title-bar theme, `AppVersion`, `Palette.xaml`, `Styles.xaml` | `Bureau.Common` | Use them; do not build a second one |
| Shell extension, save flow, logging, settings, undo, sort comparers, data folders | **Written in this app**, ported from `ClickToSlideshow` | Deliberately *not* shared. `app-conventions.md` is what keeps them consistent |
| This app's engine (`.Core`) | New work | §4 |

Copy csproj, vcxproj and wapproj settings from **`ClickToSlideshow`** — the newest app — not
from `ClickToPDF`. Same for the shell extension: start from `ClickToSlideshow.ShellExtension`.

### 0.3 Standard behaviour required from day one

All of this is in `app-conventions.md`; it is listed here so nothing is missed. The starred
items exist **only in ClickTo: PDF today**, so they will not appear in a port from Slideshow:

- **Toolbar**: working tools left; status text, then the primary action, then the ⓘ About button
  on the right. The primary action is the only accent control on the surface.
- **Options panel** collapsed by default, hand-rolled (a `Button` header with chevron `E70D` and
  a `Border` body), not an `Expander`.
- **Empty state** centred: a 48 px glyph, one line of secondary text, one accent button.
- **Floating bottom stack** overlaid on the content — skipped-files Warning `InfoBar`, success
  `InfoBar` with Open / Show in folder, error text — so the content never shifts.
- ★ **Enter** anywhere in the window runs the primary action.
- ★ **Closing with unsaved changes** asks Save / Don't save / Cancel: handle `AppWindow.Closing`,
  cancel it, show the dialog, then close.
- ★ **Window title leads with the source folder** — "Holiday — ClickTo: Images" — because every
  right-click opens a new window.
- ★ **Saving writes a sibling temp file, then moves it over the target**, and deletes the empty
  placeholder the Save picker creates when a save fails.
- **Data folders are package-aware from day one** (`LocalState` / `TempState` when packaged),
  copied from Slideshow's `AppDataFolders`. Never raw `%LOCALAPPDATA%`: it is not redirected for
  a packaged full-trust app and survives uninstall. ClickTo: PDF had to ship a migration for
  precisely this.
- **Undo**: 20 steps; a sort, append or multi-item edit counts as one step.
- **Keyboard**: Ctrl+Z, Delete, R / Shift+R, Ctrl+←/→, Ctrl+A; ←/→ and Esc in the preview
  overlay. Wire with `AddHandler(KeyDownEvent, …, handledEventsToo: true)` — `GridView` eats
  some keys first.
- **Pickers**: a distinct `SettingsIdentifier` each, and never a suggested filename derived from
  a folder name (the Save dialog then opens that folder instead of saving).
- **Bad files** become error items with a reason, never a crash. A missing codec names what to
  install and links to `ms-windows-store://assoc/?FileExt=<ext>`.
- **Diagnostics**: a daily log, newest 14 kept, never sent anywhere; an unhandled-exception
  handler that keeps the window alive; About → Open logs folder.
- **Rating prompt**: `RatingPrompt.RequestOnceAsync` only after a save the user started, and
  only in a session with no errors. A skipped file of a type the app doesn't read is not an error
  (Gavin 2026-10-31, replacing the 2026-10-29 rule that counted it), and nor is one skipped as
  already added. A document of a supported type that couldn't be read, or a voice that failed
  while reading aloud, holds the prompt back for the rest of the session
  (`MainViewModel.HadProblemsThisSession`). A dropped item with no path on disk counts only if it
  is a supported type. The voice failure and the dropped-item rule were confirmed by Gavin on
  2026-10-31.
- **Localization from the first button**: every user-facing string — tooltips and
  `AutomationProperties.Name` included — in `Strings/en-us/Resources.resw`, with
  `<PRIResource Include="Strings\**\*.resw" />` in the csproj, which is not there by default.
- **`RELEASE_NOTES.md`** at the repo root, with the entry added **in the same commit as the
  change**, not at release time.
- **Extension-list sync test**: the C++ and C# supported-extension lists must match, enforced by
  a unit test (`SupportedExtensionsSyncTests` in ClickTo: PDF is the model).
- **Never force-kill the app while testing, and never screenshot the screen.** Graceful close and
  `PrintWindow(hwnd, hdc, 2)`; `lessons.md` → "Testing the running app safely" has the method.

### 0.4 Where this app deliberately differs

| Difference | Why |
|---|---|
| **The document list does reorder** | Unlike ClickTo: Images. Slideshow's reorder and undo code ports directly |
| **A second large surface in the window** — the read-only extraction preview | It is the user's only chance to catch a bad extraction (§4.5). Still one window |
| **The merged two-engine voice list is wholly new** | Neither sibling enumerates anything comparable. §4.3 has no code to port |
| **M0 is a gate and needs a packaged build** | So the scaffold comes first, stays minimal, and the gate runs before any other work (§6) |
| **Temp audio goes through the package-aware temp folder**, not a literal `%LOCALAPPDATA%` path | §0.3. 100 minutes of audio cannot be held in memory, so this path matters here more than in either sibling |

### 0.5 Before the first Store release

- **`BureauApps`**: add this app to the list in `Bureau.Common` — **shipped apps only, so this
  happens at release, not during the build** — then move *every* app's submodule pin so all of
  them list it. It is a four-repo change. **Done**, checked 2026-11-19: Bureau.Common `6bfb754`
  lists ClickTo: Speech (added in `83c0cac`, Store ID 9N37B96CS0P5) and all four apps are pinned
  there.
- **Privacy policy**: a folder in the public `privacy-policies` repo at
  `<App>/privacy-policy/index.html`, served at
  `https://the-bureau-of-stuff.github.io/privacy-policies/<App>/privacy-policy/`. That URL is
  submitted to Partner Center and **must never be renamed afterwards**.
- **Version** goes to `1.0.0` in **both** `Directory.Build.props` and the manifest; they must
  move together.
- **Store identity**: the name is reserved in Partner Center. Read the real Package Name,
  Publisher, PublisherDisplayName, Package Family Name and Store ID from there and copy them
  into `family-guide.md` §0 and this app's listing file — never construct them by hand.
- **`RELEASE_NOTES.md`**: a `1.0.0` "First release on the Microsoft Store" entry, worded to match
  the listing, dated once the app is live.

---

## 1. Problem statement

Windows has had good-enough offline text-to-speech for a decade, and every mainstream app that
uses it deliberately withholds the one thing people want: **a file.**

- **Edge Read Aloud** — reads a PDF or web page nicely. Cannot save.
- **Word Read Aloud** — same. Cannot save.
- **Narrator** — an accessibility tool, not a converter. Cannot save.
- **Third-party converters** — overwhelmingly subscription, cloud, or both. You upload the
  document, they charge per character.

So the actual task — *"turn this 40-page report into an MP3 so I can listen to it on the
drive"* — has no path on Windows at all, despite the machine being entirely capable of it
offline. The synthesiser is right there; nothing exposes it to a file.

## 2. Product definition

Select one or more documents in File Explorer → right-click → **Convert to audio or read aloud** →
a window opens listing them in order with estimated durations and a voice picker → listen to them
read aloud in the window, or save them as MP3, M4A or WAV.

**The honest divergence from the family:** text documents have no meaningful thumbnails, so
this app's main surface is an **ordered list with a text preview pane**, not the photo grid
that ClickTo: PDF and ClickTo: Slideshow share. Ordering, culling and the options expander are
still the shape of the thing; the tiles are not. Do not force a grid where a list is correct.

### Explicit non-goals for v1

- No cloud voices, no accounts, no network. Offline is the product
- No voice cloning or custom voice training
- No text editing — extraction is read-only; if the text is wrong, fix the source
- No translation
- No transcription (audio → text is the opposite app)
- No playback library, playlist management, or podcast feed

---

## 3. Architecture

```
ClickToSpeech.sln
├── ClickToSpeech.Core/             C# / .NET 8 — extraction, voices, synthesis, encoding
├── ClickToSpeech.Cli/              C# console — headless convert, the M1 proving ground
├── ClickToSpeech.App/              C# / .NET 8 / WinUI 3 — document list and save flow
├── ClickToSpeech.ShellExtension/   C++ (WRL) DLL — IExplorerCommand, launches the app
└── ClickToSpeech.Package/          Windows Application Packaging Project → MSIX
```

### 3.1 Technology choices

| Concern | Choice | Licence | Rationale |
|---|---|---|---|
| Shell extension | Native C++ (WRL), `IExplorerCommand` | — | Ports ~95% from ClickTo: Slideshow's |
| Shared chrome | `Bureau.Common` (git submodule) | — | About, diagnostics, theme, title bar, rating prompt, cross-promo |
| App UI | WinUI 3 (WindowsAppSDK 2.3.1), .NET 8 | — | Same as siblings |
| TTS — modern voices | `Windows.Media.SpeechSynthesis` | built in | OneCore voices; works in packaged apps |
| TTS — SAPI5 voices | `System.Speech.Synthesis` | MIT (Microsoft) | **Third-party voices** live here — see §4.3 |
| Audio encoding | `MediaTranscoder` | built in | WAV → MP3 / M4A, hardware where available |
| `.docx` text | `DocumentFormat.OpenXml` 3.5.x | MIT (Microsoft) | Already used by ClickTo: Slideshow (3.5.1) |
| `.pdf` text | `PdfPig` | Apache 2.0 | Pure managed, no native binary, real text extraction |
| Scanned pages | `Windows.Media.Ocr`, pages rendered by `Windows.Data.Pdf` | built in | Offline; as ClickTo: PDF uses |

**Do not** bundle a neural TTS engine (see §8 item 1), and do not add any component that
requires network access — the "works offline, nothing uploaded" property is the whole pitch and
one careless dependency destroys it.

---

## 4. Component specs

### 4.1 Shell extension (`ClickToSpeech.ShellExtension`)

Ported from `ClickToSlideshow.ShellExtension`, not `ClickToPDF.ShellExtension`: new CLSID, new
exe name, new title, new extension table.

**Supported extensions:** `.txt .md .rtf .docx .pdf .epub` *(see §4.2 for which are v1)*

**Title** (`GetTitle`): **Convert to audio or read aloud**, for any selection count, and the
same in `Registration.cpp`'s fallback. Slideshow's extension already uses a fixed title; PDF's
switches between Convert and Combine. It was "Convert to audio" until Read aloud (§4.5) shipped;
Gavin approved the new text on 2026-10-30. One menu item naming both jobs, not a second verb: a
"Read aloud" verb that opens the app and starts playing is deferred (§8).

**Visibility** comes from Slideshow's `FolderMayContainSupportedFile`, a bounded scan of a
folder's first 100 entries. PDF's version shows the verb on *every* folder, which would offer
it on folders with no documents in them. **Invoke** and the `--list` /
`--skipped` temp-file contract are the same in both siblings.

### 4.2 Text extraction (`ClickToSpeech.Core`)

| Format | Method | v1 |
|---|---|---|
| `.txt` | Read with encoding detection (BOM, then UTF-8, then system codepage) | yes |
| `.md` | Read, then strip markup — headings become sentences, links read as their text, code fences skipped | yes |
| `.docx` | `DocumentFormat.OpenXml` — paragraph text in document order, headings retained as structure | yes |
| `.pdf` | `PdfPig` — text with reading order; a paragraph split by a page break is rejoined. A page with no text is read by Windows OCR | yes |
| `.rtf` | Deferred | no |
| `.epub` | Deferred (zip + XHTML; the natural "audiobook" input) | no |

**Extraction is where this app succeeds or fails, not synthesis.** A PDF whose text extracts
with running headers, page numbers and hyphenated line breaks produces audio that says "cus-
tomer" and reads the page number aloud every ninety seconds. Budget real effort for:

- **De-hyphenation** across line breaks
- **Header/footer suppression** — text repeating at the same position across pages
- **Page-number suppression**
- **Column detection**, or at minimum detecting multi-column layout and warning the user
- **Table and figure caption handling** — usually best skipped, with a spoken marker

Show the extracted text in the preview pane **before** conversion. It is the user's only
opportunity to notice the extraction went wrong, and it costs nothing to display.

**Decided at M2, the PDF reader** (`PdfReader` → `PdfLayoutReader` → `RunningTextFilter` →
`PdfParagraphs`, de-hyphenation in `LineJoiner`):

- **Two layout paths.** Typeset text goes through PdfPig's Docstrum blocks and unsupervised
  reading order, which reads two columns in turn whatever order the file wrote them. A scan's
  OCR layer (all text invisible) skips Docstrum, which splits jittered OCR words into blocks by
  size. The OCR engine's content order is trusted there instead, with blocks split where the text
  climbs back up or drops clearly more than the page's usual line spacing. At M2 a scan with no
  text layer gave no text; since 2026-10-25 such pages are OCR'd (below).
- **Lines come from content order** (`page.Letters`, not `GetWords`, which sorts by baseline),
  never Docstrum's lines, which split a skewed line out of order. Subscripts and superscripts
  are placed by position, because typesetters write them after the line: a tight small word is
  glued on (CO2, 21st), and a raised one that isn't an ordinal is a footnote marker and dropped.
- **Running text** is removed only from the top or bottom 12% of a page. It is a page number,
  a short line with a number in it, a line shared with a page number, or margin text repeated on
  two or more pages, ignoring numbers, word order and one- or two-letter words (OCR's misreads
  of page numbers).
- **De-hyphenation uses the document as its dictionary.** A line-end break is joined if the
  whole word appears elsewhere, and kept if the hyphenated form does or both halves are words of
  their own; otherwise it is joined. Fragments either side of a break never count as words.
- **Footnotes, chart labels and captions are skipped silently.** Text under 0.85× the body size
  is dropped line by line; a block starting "Figure n." / "Table n:" is dropped, and so is a block
  with no letter in it (a chart's "0 10 20"; also a table cell of figures, below). The "spoken
  marker" above is not done: a marker per figure was judged worse to listen to than nothing.
- **Page breaks are not kept.** A paragraph cut by a page or column break is joined back into one,
  and `DocumentBlock` carries no page number, so the preview shows none. A pause at every page
  turn would fall mid-sentence.
- **Columns are read in order, not warned about.** Reading order handled the two-column paper,
  so no multi-column warning exists.
- **Not handled: tables.** Docstrum makes each cell a block of its own, so it is read as a paragraph
  of its own, in the order the file wrote the cells: row by row, cell by cell, for a file written a
  row at a time, and a column at a time for one written that way. A cell of figures alone ("1,200",
  "£38") has no letter and is dropped, so a table of amounts reads as its labels only ("Branch,
  Budget, Spent, Bristol, Cardiff…"). Seen at M2 and not rechecked: a paragraph that runs into a
  table can take its first row with it. Detecting and skipping tables is open work; reading figure
  cells is after 1.0.0 (Gavin, 2026-11-02), and Help's "Checking the text" warns that cells holding
  only numbers may be left out. Checked
  2026-11-02 with `--text` on PdfPig-made PDFs
  (one row-by-row table of names, one of amounts with and without rules, one with cells wrapped to
  two lines, and the amounts written a column at a time); not checked on a table from Word or
  another producer.

Validated on 2026-10-06 against an IPCC report (42 pages: running header, page numbers, side
tab, footnotes, infographics), a two-column CVPR paper, and Internet Archive's OCR'd scan of
*The Origin of Species* (568 pages, extracted in about 3 s).

**Decided after M4, scanned pages (2026-10-25)** (`PdfReader` → `ScannedPageReader` →
`OcrPageLayout`). A copier's scanned letter, three pages of pictures with no text layer, gave
"No text found", and the message's advice (OCR it in another app first) is a dead end for most
people.

- **Any PDF page with no text is read by Windows' own OCR** (`Windows.Media.Ocr`, offline, the
  engine ClickTo: PDF uses), page by page, so a typeset document with one scanned page (a signed
  form) is read whole. Text drawn as shapes is caught the same way. The page is rendered by
  `Windows.Data.Pdf` and scaled to exactly 300 dpi (2480 px across A4), shrunk if over the
  engine's limit. The render alone is enlarged by display scaling (asked for 1985 px, it came back
  2778), so the scaling step keeps recognition the same on every display. The engine uses the
  user's profile languages that have recognition installed; with none, the page stays empty and
  the message says how to add one. A page OCR found nothing on gets its own message.
- **A page scanned on its side is turned.** Read as it lies, a sideways page is junk with no word
  of three letters ("o 3 o a: 3 o 3"; 0 of 40 words, against 193 of 301 upright). A page where
  under a quarter of the words with letters in them are three letters or more is read again at the
  other three quarter turns; a turned reading is kept only if it reaches a quarter itself, and the
  best such. Words of figures don't count, so a statement's amounts don't trigger it. A page of
  short words (Chinese or Japanese, which the engine may read a character at a time; not tested)
  costs the three extra readings but is never replaced by turned junk. **An upside-down page is not
  caught:** it reads as letter-runs ("SJÖUO!UPDJd buppng", 108 of 229), and telling those from
  words needs a dictionary.
- **The recognised lines go through M2's paragraph builder and running-text filter**, so headings,
  de-hyphenation, list items and running headers are handled as for a text layer. The engine's
  line order is kept: it reads a column or a letterhead's right-hand block as a region of its own.
- **Pieces of one printed line are joined.** The engine returns some lines in pieces at word gaps,
  not always left to right, and reads a numbered list's numbers as a column before the items. Pieces
  whose middles are within half a line height and at most 1.5 line heights apart (by the shorter of
  the two, so a tall logo never reaches the address beside it) are joined left to right, in the
  place of the widest piece. Before this, 556 of 1 200 sentences of a 40-page test scan came out
  whole; after, 1 159. Of the 41 left, 37 are the engine misreading "11" as "1 1" or "I I", and 4
  a lowercase "page" or a dropped page number, which also breaks the paragraph there.
- **Sizes are relative to the page.** An OCR box is tight around its ink, so a line of short
  letters ("contract.", 33 px against 55) would be dropped as small print, and a page scanned at
  9.6 pt beside 13 pt pages was dropped whole. Each line is sized against its own page's usual line
  height, never below it, and that height is given the document's body size (12 pt with no text
  layer at all): a much larger line can still be a heading. A line is dropped for being small only
  when the usual line on its page is not the prose's: where a table's short cells outnumber the
  prose lines, the prose is sized up and becomes the body size, and cells without a tall letter or
  descender fall under M2's 0.85× cut (tables, below).
- **Measured:** about 0.5 s a page (the letter's 3 pages in 2.3 s with start-up; the 40-page scan
  in 20 s), so a 568-page book scan would take about 5 minutes (not run). A document row shows
  "Recognising text: 12 of 40 scanned pages" meanwhile; the count is of scanned pages alone. The M2
  corpus extracts unchanged: its 5 (IPCC) and 12 (*Origin*) pages without text are now OCR'd and
  gave nothing kept.
- **Removing a document stops its OCR** before the next page (CPU went from a full core to none),
  and so does closing the window. Undoing the removal reads it again from the start.
- **Not handled: tables, read differently from a text layer.** The engine returns a table a column
  at a time, and a column's cells form one block, so each column is read as one run-on paragraph
  ("Branch Bristol Cardiff Leeds York", then "Budget 1,200 900 1,500 700"). A row gap taller than
  the rest (a cell wrapped to two lines) splits a column in two, and a part holding only figures is
  dropped as on a text layer: the amounts survive only in the part with the column's heading.
  And where the cells outnumber the prose lines, cells can be dropped as small (above): a table of
  names and roles, 15 cells between two 2-line paragraphs, kept only "Secretary". Help's "Scanned
  PDFs" says a scanned table is read a column at a time and some cells may be left out. Checked
  2026-11-02 with `--text` on the text-layer test PDFs above, each rendered to a picture alone on
  its page. Otherwise
  not handled: a letterhead's
  right-hand block can follow the salutation; a logo's lettering is read ("C CAMERON DESIGN AND
  CONSTRUCTION"); upside-down pages; a scan in a language the user's profile lacks is read with
  the profile's language (not tested).

**Decided before 1.0.0, password-protected PDFs (Gavin 2026-11-09, matching ClickTo: Images)**
(`PdfReader`, `ScannedPageReader`, `MainViewModel.ReadOrAskPasswordAsync`,
`MainWindow.AskPasswordAsync`).

- **A PDF that needs a password prompts once, naming the file:** "Password needed", Open (default,
  so Enter submits) and Skip. The user or the owner password opens it, and it is then a document
  like any other. A permissions-only PDF (empty user password) opens with no prompt.
- **Skip, or a wrong password (no second try), leaves it out.** Its row goes, with no undo step of
  its own, and the message bar's skipped row names it with the reason. Not an error row. It holds
  back the rating prompt for the session, unlike a duplicate or an unsupported file. Undo steps
  recorded while it was listed cope with it being gone: they move documents by identity, not index,
  and a sort's undo doesn't bring it back. Playback waiting on it carries on to the next document.
- **Passwords are never persisted:** not to disk, settings or the log, and no field holds one. The
  password goes to the two PDF libraries for that one read; the PasswordBox is cleared as soon as
  the dialog closes. So a read stopped and restarted by an undo starts again, and asks again.
- **Both libraries need it.** `PdfDocument.Open` takes it through `ParsingOptions.Password`, and
  `Windows.Data.Pdf`'s `LoadFromFileAsync(file, password)` for the OCR step. Each throws its own
  failure; both become `PdfPasswordException`.
- **Prompts and reads.** One prompt at a time (`_promptTurn`). A document gives up its read turn
  while it asks, so others keep reading behind the prompt, and takes one again for the retry. It
  stays `IsLoading` until answered, which keeps Save off. Prompts come in the order the reads find
  the password is needed: list order in practice, though the two reads running at once can swap.
  A stopped document doesn't prompt or act on the answer; that includes one waiting its turn to ask.
- **Dialogs take turns** (`MainWindow.ShowDialogAsync`), since a prompt can come up while a close
  dialog is open and the other way round; About alone is closed to make way. The first load starts
  in the window's constructor, so a dialog also waits for `RootGrid.Loaded`, for the right-click
  case of a locked PDF as the launch file.
- **Encryption, measured 2026-11-09** on PDFs written to ISO 32000 by `EncryptedPdfFixture`:

  | Encryption | PdfPig 0.1.16 | `Windows.Data.Pdf` |
  |---|---|---|
  | RC4-128 (/V 2 /R 3) | user or owner password | user or owner password; otherwise `0x8007052B` |
  | AES-128 (/V 4 /R 4) | user or owner password | user or owner password; otherwise `0x8007052B` |
  | AES-256 (/V 5 /R 6) | user or owner password | `0x80048040` with any password, right ones included |

  Without the password PdfPig throws `PdfDocumentEncryptedException`, as it does for a wrong one.
  Non-ASCII passwords (Latin-1, RC4 and AES-128) open in both.
- **So AES-256 is read, unlike in ClickTo: Images,** which has only Windows' reader. It prompts like
  any other. Its text pages read; its textless pages can't be OCRed and stay empty, and Help says so.
  If it has no text page at all it is skipped as "uses encryption Windows can't open"
  (`PdfEncryptionNotSupportedException`). `0x8007052B` at the OCR step after PdfPig accepted the
  password counts as a wrong password; no fixture could make the two disagree, so that path is
  untested.
- **The command line has no password option.** A protected PDF fails with a message.

### 4.3 Voices — the dual-engine design

**This is the architectural centrepiece and the reason the app is viable.**

Windows has *two independent* speech systems, and each API sees only its own:

| System | Enumerated by | Registry | Contains |
|---|---|---|---|
| **OneCore / "mobile"** | `Windows.Media.SpeechSynthesis` | `HKLM\Software\Microsoft\Speech_OneCore`, `HKCU\...\Speech_Virtual` | Microsoft-signed voices, plus Speech language packs |
| **SAPI 5** | `System.Speech.Synthesis` | `HKLM\Software\Microsoft\Speech` (and `WOW6432Node`) | The classic Microsoft voices **and every third-party voice the user installs** |

Two consequences that decide the product:

1. **Windows 11's good "natural" voices are Narrator-scoped and are not exposed to
   `SpeechSynthesizer.AllVoices`.** An entire community project
   ([NaturalVoiceSAPIAdapter](https://github.com/gexgd0419/NaturalVoiceSAPIAdapter)) exists
   solely to bridge that gap, which is the clearest possible evidence of the limitation. If we
   used only the WinRT API, our quality ceiling would be the older Microsoft David/Zira-class
   voices and reviews would punish us for it.
   **Confirmed 2026-11-04 (Gavin's test pass):** with Aria, Guy and Jenny installed through
   Narrator, none appears in the app. Neither `SpeechSynthesizer.AllVoices` nor SAPI5's
   `GetInstalledVoices()` returns them, and `VoiceList.Merge` filters nothing else out. Decided:
   no adapter or workaround; the voice guide, Help and the listing say plainly that Narrator's
   natural voices can't be used.

2. **Third-party SAPI5 voices are a real, mature ecosystem** — CereProc, Acapela, Ivona,
   eSpeak NG and others install into SAPI5 and appear in the Control Panel's Text-to-Speech
   page. Supporting SAPI5 means *the user's answer to "I don't like these voices" is to install
   a better one, and we pick it up automatically.*

**So `ClickToSpeech.Core` defines one `IVoiceProvider` abstraction with two implementations**,
enumerates both, merges and de-duplicates by name and language, and presents a single list
tagged by engine. The user never has to learn what OneCore or SAPI mean; they just see more
voices than any other app offers them.

We bundle no voices and endorse no vendor. The app is a good citizen of whatever the user has
installed — which also keeps us clear of every TTS licensing question, since a voice the *user*
installed is licensed to the user.

> **Gate closed, 2026-10-04: SAPI5 works from inside the MSIX package.** Measured on the
> installed, signed 0.1.0.0 build launched by app ID from `WindowsApps`, with the reserved
> package identity:
>
> | | OneCore (`Windows.Media.SpeechSynthesis`) | SAPI5 (`System.Speech`) |
> |---|---|---|
> | Voices found | 5 (David, Zira, Mark, Catherine, James) in 262 ms | 2 (David Desktop, Zira Desktop) in 39 ms |
> | One paragraph synthesised | 17.2 s of audio, 16 kHz | 16.5 s of audio, 22.05 kHz |
>
> Both played to the end, and SAPI5 also spoke straight to the output device — the path instant
> preview needs. Merged and de-duplicated, the list came to 5 voices, David and Zira appearing
> in both engines. The spike code and its raw report (`docs/m0-report.txt`) exist only on the
> `m0-voice-spike` branch, which is never merged; neither is on `master`.

**Three constraints the gate established, which §4.4 and §4.5 have to respect:**

- **The two engines return different sample rates** — 16 kHz against 22.05 kHz here. Segments
  from different engines can never be concatenated as-is. **Decided at M1: one voice per output
  file, so every segment shares that voice's rate and nothing is resampled.** SAPI5 is always
  asked for 22.05 kHz 16-bit mono (it converts on request, which covers third-party voices with
  odd native formats); OneCore keeps its voice's own rate. A segment arriving at a different rate
  is a bug and fails the conversion. Resampling only becomes necessary if a file ever mixes
  voices, which v1 does not offer.
- **A 64-bit process sees only 64-bit SAPI5 voice registrations.** The app is 64-bit, so a
  32-bit-only third-party voice will not appear however correctly the user installed it. Worth a
  line in the listing and in whatever the voice panel says when the list looks short.
- **Still unproven: that a *third-party* SAPI5 voice shows up.** Only the two in-box Desktop
  voices were present on the test machine. The whole "install a better voice" promise rests on
  this, so install one real third-party voice and confirm it enumerates before the listing
  claims it.

**Decided at M3, the merged list** (`VoiceList.Merge`, `SpeechEngines`):

- **A duplicate is the same name, less a trailing " Desktop", in the same language**, and the
  OneCore copy is the one kept. On the test machine that hides both SAPI5 voices, so the list
  shows SAPI5 only for voices OneCore doesn't have, which is every third-party voice.
- **Sorted by language, then name.** The first choice is the voice remembered from last time,
  then Windows' own default voice (`SpeechSynthesizer.DefaultVoice`), then the first listed.
- **Engines are tagged "Windows" (OneCore) and "Desktop" (SAPI5)**, after the "Desktop" Microsoft
  puts in its own SAPI5 voice names, so the tag carries no jargon.
- **Calls are serialised per engine.** Read aloud, the estimate's timing run and conversion share
  one synthesiser per engine, and each call sets voice and rate before speaking. So Save stops
  Read aloud before it synthesises (§4.5).

### 4.4 Synthesis pipeline

```
document → extract text → segment → per-segment synthesis → concatenate → encode → tag
```

**Segmentation.** Synthesisers have input length limits and long inputs degrade prosody, so
split on paragraph boundaries, then sentences if a paragraph is still too long. Never split
mid-sentence.

**Structure must survive into the audio:** a pause between paragraphs, a longer one at headings,
and the heading itself spoken at a slightly lower rate. This is the difference between "a
computer reading a wall of text" and something listenable for forty minutes. Text still goes to
both engines as SSML (`SynthesizeSsmlToStreamAsync` / `SpeakSsml`), but **as decided at M1, the
pauses and the heading rate are not SSML elements** — do not add `<break>` or `<prosody>`:

- **Pauses are set at segment joins.** There is one segment per paragraph or heading, so every
  structural pause falls at a join, where the joiner inserts silence up to a target, net of the
  quiet each engine already pads its clips with (measured: OneCore ~250 ms before and ~740 ms
  after, SAPI5 ~120 ms and ~780 ms). Targets: 1.3 s between paragraphs, 1.8 s before a heading,
  1.1 s after one. A paragraph split for length joins with the voice's own sentence pause,
  measured from the piece before it (0.6 s for OneCore Zira, 0.9 s for SAPI5 David). A
  `<break>` would stack on top of these.
- **Heading rate is the engine's own setting** (OneCore `Options.SpeakingRate`, SAPI5 `Rate`),
  0.9× normal. System.Speech ignores every numeric `<prosody rate>` (measured: "-10%", "0.9" and
  "-1" left the duration unchanged), and OneCore reads `rate="90%"` as nearly twice as fast.
- **Pitch is the one `<prosody>` used** (decided at M3), because neither engine has a pitch
  setting the other shares. SAPI5 ignores every numeric pitch (measured: "+30%", "+5st" and
  "-30%" left the voice unchanged) but follows the five keywords, as OneCore does, so the pitch
  control has exactly five steps: x-low, low, medium, high, x-high. Medium writes no element.
  Pitch left a clip's length unchanged in both engines (measured), so the estimate ignores it.
- **Each sentence is marked with `<s>`** (decided after M4, 2026-10-25). Both voices read the full
  stop in "Hyper-V. Hyper-V offers" as an initial's and ran on (Zira 265 ms against 620 ms after
  an ordinary sentence; SAPI5 David 463 against 956); with `<s>` they paused 610 and 907 ms, and
  an ordinary paragraph came out the same length to the millisecond. Because a marked sentence
  overrides the voice, the split leaves a full stop to the voice where it seldom ends a sentence:
  after an initial or dotted abbreviation standing alone ("F.", "U.S.", "e.g."), after a title or
  label ("Dr.", "No."), and before a lowercase word.

**Concatenation.** Each segment returns a `SpeechSynthesisStream` (WAV). Append PCM into one
stream — do **not** encode per segment and join the encoded files, which produces audible seams.

**Encoding.** One `MediaTranscoder` pass over the assembled WAV to MP3, M4A or WAV. Bitrate
preset: Spoken (64 kbps mono) default, Standard (128 kbps), Lossless (WAV).

**Metadata.** Write title from the document filename, artist as the voice name, album as
"ClickTo: Speech". Trivial, and it makes the file behave properly on a phone.

### 4.5 Main app (`ClickToSpeech.App`)

Single window.

**Document list** — ordered, drag-reorder, remove, undo, sort. Per item: filename, detected
format, extracted word count, **estimated duration at the current voice and rate**. Multiple
documents can be converted to one continuous file or one file each.

**Preview pane** (the text pane) — the extracted text of the selected document, scrollable,
read-only. Not decoration: it is the user's only chance to catch a bad extraction before spending
ten minutes on synthesis. While reading aloud it lights the paragraph and the word being read.

**Voice panel** — merged voice list with language and engine tag, rate slider, pitch slider,
and the **Read aloud** player: Play / Pause, Stop, previous and next paragraph, and the time
remaining. It reads the documents in the window with the current settings, and first audio must
be instant (§5); never make someone convert a whole document to find out they dislike the voice.
Until 0.7.15 this was a **Preview** button that spoke the selected document's first paragraph;
Read aloud replaced it (Gavin 2026-10-29), so the app is something to listen with as well as a
converter.

**Runtime estimate** — total estimated audio duration, updating live with rate changes. The
same "make the consequence visible" idea as ClickTo: Slideshow's runtime bar.

**Options expander:** output format, bitrate preset, one-file-vs-one-per-document, output
location, naming pattern.

**Progress** must be per-segment with a running "12 min of 47 min" estimate, and must be
cancellable. A long document takes minutes; a bare spinner is not acceptable at that duration.

**Decided at M3, the window:**

- **Layout:** the document list on the left; on the right the voice panel above the preview
  pane. The total estimate is the toolbar's status text, beside Save. Rows show name, format,
  word count and estimate; a document that can't be read stays in the list as an error row, its
  reason shown in the preview pane.
- **The estimate times the voice on each document's own text** (changed 2026-11-12). Four
  stretches of whole paragraphs, about 500 characters each, from 20, 40, 60 and 80% of the way
  through the document (all of it when shorter) are synthesised one segment at a time at the
  current rate, as the save speaks them, giving seconds per character and the clips' average edge
  quiet. Until 2026-11-12 one sample of about 500 characters from the opening of the first
  document timed every document: a book's title page and contents list read far slower than its
  prose, so Dorian Gray alone was estimated 34% long, and 9% short behind Alice in Wonderland.
  Measured against full renders with David at 1×, each book now on its own timing: Alice −2.7%,
  Frankenstein +2.0%, Monte Cristo +0.2% (.txt) and +2.3% (hard-wrapped .docx), Dorian Gray
  +1.7%, whatever else is in the list. Timing costs 250–430 ms a book (OneCore David, warm),
  against 44–125 ms for the old single clip, once per voice, rate and document. `DurationEstimate` then adds what
  `SegmentJoiner` writes: each segment's speech, headings at 0.9×, and at each join the target
  pause or the clips' own quiet, whichever is longer. **It is timed at the chosen rate, not
  scaled from 1×**: speech shortens by more than the rate, and scaling overestimated by 6–7% at
  1.5×. Against full renders of the 3 000-word test document it ran long by 1.3–1.7% (Zira, both
  engines, 1×) and 3.7–3.8% (David, both engines, 0.7× and 1.5×). Timings are cached per voice,
  rate and document for the session, and a rate change re-times after the slider rests for 250 ms.
- **Preview starts on the first sentence** (changed in 0.7.12; Preview is now Read aloud, which
  starts the paragraph it plays first the same way). Until 0.7.11 it synthesised the
  whole first paragraph, then played it from memory; RHVoice Bdl's first preview then took 919 ms
  to start. Now the first sentence is synthesised alone and plays at once, and the rest of the
  paragraph is synthesised as one piece behind it and streamed to `MediaPlayer` through a
  `MediaStreamSource` (`SpeechPreview`, `PcmQueue`). In the 0.7.12 dev build Bdl started in
  158–465 ms (311 ms the first time) and Zira in 173–200 ms; installed, Bdl's first preview started
  in 232 ms.
- **The preview's one join is the voice's own pause between sentences** (0.7.13, Gavin's call).
  0.7.12 left it to the two clips' padding, as conversion does for a split paragraph: about 0.85 s
  for both Zira and Bdl, against their own sentence pauses of about 0.5 s and 0.13 s. The pause is
  read from the rest of the paragraph (`JoinPauses.SentencePauseSamples`), or is
  `JoinPauses.BetweenSentences` (0.95 s, conversion's own fallback) when the rest is one sentence, and the quiet at the join is cut to it. Measured on the app's audio in the
  0.7.13 dev build: Zira 0.53 s, Bdl 0.13 s. Conversion's joins are unchanged.
- **Rate runs 0.5× to 2×** in steps of 0.1. Keyboard: Delete, Ctrl+A and Ctrl+↑/↓ in the list
  (Ctrl+←/→ too, as in the siblings), Ctrl+Z anywhere. **F1 and a ? button beside About open
  Help** (0.7.22): Bureau.Common's Help window with this app's topics, offline, in its own window
  (Bureau.Common app-conventions.md → Help). F1 is the main window's only; Space in the Help
  window doesn't play or pause (Gavin 2026-10-31).
- **Launched manually with file paths:** without `--list`, the app's arguments are document
  paths, made absolute.

**Decided at M4, the save flow:**

- **Options** (all remembered): Format MP3 / M4A / WAV; Quality Spoken (64 kbps) / Standard
  (128 kbps), disabled for WAV, which is §4.4's Lossless preset; Files One file / One per
  document; Save to Ask each time / Next to the documents; File names Document name /
  "01 Document name", for one file per document only. Numbers are padded to the batch's width so
  a player sorting by name keeps the list's order.
- **Where files go.** Ask: the Save picker for one file (suggesting the document's own name, or
  `Speech_yyyy-MM-dd` for several), a folder picker for one per document. Next to the documents:
  no picker; one file goes in the first document's folder. Without a picker nothing is ever
  replaced: a name already taken gets " (2)", " (3)". With one document the one-file flow is
  used whatever Files says.
- **One file joins the documents** in list order with the ordinary paragraph and heading pauses;
  there is no longer pause between documents. Error rows are not converted, and are listed in the
  skipped-files bar afterwards.
- **Progress** reads "Segment 34 of 210 · 12 min of about 47 min": the bar counts segments, the
  total is the toolbar's estimate, and "Saving <file>…" shows while a file is encoded and placed.
  OneCore Catherine wrote 25 min 36 s of audio (estimate: about 26 min) in under 6 s.
- **Cancel** takes effect within one segment and deletes the temp WAV, the encoded file and the
  Save picker's empty placeholder. In a batch, finished files are complete and stay; the bar
  says "Stopped: 2 of 5 files were saved." Closing mid-conversion asks first, defaulting to
  Keep converting; closing with documents not saved asks Save / Don't save / Cancel.
- **Writing.** Each file is built and tagged in the temp folder, copied to a temp file beside the
  target and renamed over it, so the final step never crosses volumes. The temp folder is pruned
  at launch of anything a day old: every window shares it, and a conversion in progress is never
  that old.
- **Tags:** title is the document's name (for several documents in one file, the file's name),
  artist the voice, album "ClickTo: Speech", and a track number for one file per document. MP3
  and M4A go through Windows' property system, by property key: `MusicProperties.Artist` fills
  only Album artist, leaving the artist players show empty, and its track 0 shows as "0"
  (found on 0.7.0 in Media Player). Windows refuses to write WAV properties and
  ignores an ID3 chunk in a WAV (both measured), so WAV gets a RIFF `LIST/INFO` chunk, which
  Windows reads in the system's ANSI code page: a character outside it is written as "?".
- **Enter saves** from anywhere except a button or combo box, which act on Enter themselves, and
  while a dialog, menu or drop-down is open.
- **A save locks editing for its whole length** (Gavin 2026-11-04, as the other apps do): the
  Documents list (add, remove, reorder, sort, Undo), the voice, speed and pitch, and the options
  can't be changed until it ends, cancelled or failed. The text pane still scrolls and its text can
  still be selected. Play is off too: engine calls are serialised (§4.4), so playing would wait on
  the engine the save is using.

**Decided for Read aloud** (Gavin 2026-10-29 and 2026-10-30, built in 0.7.15–0.7.19):

- **It replaces Preview.** Play starts at the first paragraph of the selected document (or the
  first document with text) and **carries on down the Documents list** in its order, passing over
  rows that can't be read: what a one-file save would hold. The list selection follows into each
  document, so the text pane shows what is read. The app never plays on launch. **A later
  document still being read** (a scan in OCR) is waited for: playback pauses silently at the end
  of what is ready, then carries on into it once read, or past it if it can't be read or is
  removed (Gavin 2026-10-31; before 0.7.21 playback ended there).
- **Play / Pause / Stop.** Pause is the resume; Stop cancels synthesis as well as the sound, and
  Play after it starts again (no resume point). **Space** plays and pauses from anywhere except a
  control that uses Space itself (a button, a combo box, the list, a focused paragraph) and while
  a dialog, menu or drop-down is open; the Play button's tooltip names it. No media keys or system
  media controls in 1.0 (§8). **The app stays out of Windows' media controls panel on purpose**
  (Gavin 2026-11-05): `MediaPlayer` joins it by default, and its buttons would drive the player
  past `MainViewModel`, so the app's buttons and word highlight would fall out of step (after Stop
  its Play did nothing). `MediaPlaybackPlayer` turns `CommandManager` off, which also keeps media
  keys away.
- **Previous and next paragraph** count from the paragraph heard and cross from one document to
  the next. No seek bar. **A click on a paragraph**, or Enter or Space on a focused one, plays
  from it at once, playing or not; a double-click to select a word starts it once.
- **The paragraph and the word being read are lit**, the word from the engines' own word timings
  (`docs/read-aloud-word-timings-spike.md`); a voice that reports none lights the paragraph only.
  The pane follows like turning a page: the paragraph read is brought to the top when it isn't all
  in view, and in a paragraph taller than the pane the word's line is brought to the top when the
  word runs off the bottom. Following waits 5 s after the user scrolls the pane, then resumes at
  the next paragraph.
- **Synthesis runs a bounded look-ahead** (`SpeechPlayback.LookAhead`, 3 segments), never the
  whole document, so memory stays flat on a long PDF. The first paragraph played starts on its
  first sentence alone, as Preview did, which keeps first audio inside §5's 800 ms. Joins and the
  rate are the saved file's (`SegmentJoiner`, `SpeechConverter.RateFor`), so listening sounds like
  the file.
- **A voice, speed or pitch change while playing applies from the next paragraph.** A change to a
  voice on the other engine starts a new stream at its sample rate in the pause between
  paragraphs; it is not resampled.
- **Time remaining** ("about 12 min left") is the length estimate over what is left: from the
  paragraph heard to the end of the last document queued.
- **Documents added while playing join the end** of what plays, once read. Reordering, Undo, and
  removing a document that is playing or still to play stop playback; Save stops it and then
  saves (Save is never disabled for it), and Play is off until the save ends. Minimised it plays on; closing the window stops it.
- **Removing a document higher up the list than the one Play started on leaves reading going**:
  it was never going to be read (Gavin 2026-10-31).
- **Space doesn't play or pause** with focus on a button (the Sort split button included), a
  drop-down, the Documents list or a focused paragraph, or while a menu or dialog is open. It does
  only from places known not to use Space, the sliders and the text pane among them: a control
  the window doesn't list keeps Space (Gavin 2026-10-31).
- **A playback failure that isn't a voice's** (the media player, say) is logged and stops
  playback cleanly, without naming a voice (Gavin 2026-10-31).
- **A voice that fails while playing** is named in the message bar's error row ("Bdl couldn't
  speak. Try another voice; …") as soon as it fails; the audio already made plays to its end and
  playback stops. The session goes on and another voice can be picked. Closing mid-synthesis says
  nothing.

---

## 5. Performance requirements

Test set: **a 40-page PDF (~15 000 words)** and a 3 000-word `.docx`.

| Metric | Target |
|---|---|
| Window visible after invoke | < 500 ms |
| Text extracted and previewed, 40-page PDF | < 3 s (with a text layer; a scan takes about 0.5 s a page) |
| Voice list enumerated (both engines) | < 1 s |
| Read aloud: first audio after Play or a click on a paragraph | < 800 ms |
| Full synthesis, 15 000 words (~100 min audio) | ≥ 4× realtime (under 25 min) |
| Peak memory | < 500 MB |

Implementation notes:

- Synthesis is CPU-bound and single-threaded per engine instance. Parallelising across segments
  with several synthesiser instances is possible but risks prosody discontinuities at joins —
  measure before assuming it helps.
- Do not hold the whole assembled WAV in memory; 100 minutes of 22 kHz 16-bit mono is ~250 MB.
  Stream to a temp file in the app's **package-aware** temp folder (`TempState` when packaged),
  centralised as Slideshow does it in `ClickToSlideshow.Core/AppTempFolder.cs`. Not a literal
  `%LOCALAPPDATA%\Temp\…` path — see §0.3.
- Cancellation must stop within one segment, and must delete the temp WAV and any partial output.

---

## 6. Build milestones

**Before M0:** the repo, the five projects, the submodule and an empty window come from
`new-app-checklist.md` §1–§3 (see §0). M0 needs a *packaged* build, so the scaffold has to come
first — keep it minimal and run the gate before any other Speech work.

**M0 — Voice feasibility spike (throwaway). GATE.**
In a **packaged WinUI 3 app**, not a console app:
1. Enumerate `Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices` and print what a
   clean Windows 11 install actually offers.
2. Add the `System.Speech` package, enumerate `System.Speech.Synthesis` voices, and confirm
   SAPI5 works **from inside the MSIX package**.
3. Synthesise one paragraph through each engine and play it.

*Exit: a merged voice list, and audio from both engines, from a packaged build.*
**This is a gate.** If SAPI5 does not work when packaged, the app is limited to OneCore voices
and the "install a better voice" answer disappears — at which point reconsider whether to ship
at all, because voice quality is the axis reviews will judge. Roughly one day.

**M1 — Core pipeline (`ClickToSpeech.Cli`).**
Extraction for `.txt` and `.docx`, segmentation, SSML synthesis, concatenation, encode to MP3.
No UI. *Listen to a full 3 000-word document end to end before building any UI* — seams,
prosody at paragraph joins and heading handling are what will disappoint, and they are cheap to
fix now.

**M2 — PDF extraction.**
`PdfPig` integration plus the de-hyphenation, header/footer and page-number suppression from
§4.2. Validate against a real report, a real book scan and a two-column paper.

**M3 — WinUI 3 shell.**
Document list, preview pane, voice panel with instant preview, runtime estimate. Launched
manually with file paths. (Preview became Read aloud after M4: §4.5's "Decided for Read aloud".)

**M4 — Save flow.**
Options expander, output naming, per-segment progress with time estimate, cancellation,
metadata tagging, success InfoBar.

**M5 — Shell extension.**
Port from `ClickToSlideshow.ShellExtension` (§4.1). HKCU registration for dev testing.

**M6 — MSIX packaging.** **Declare no network capability.** That is hygiene, not proof. The
privacy claim rests on the code containing no networking APIs, because capability declarations
don't sandbox a `runFullTrust` app.

**M7 — Store readiness.** Listing, screenshots, privacy policy, age rating, WACK.

---

## 7. Acceptance criteria

- [x] Selecting supported documents shows **Convert to audio or read aloud** in the Win11 main context menu (installed 0.7.20 passed Gavin's testing, 2026-10-31. Passed as "Convert to audio" on 0.7.7: 4 supported files and a .jpg selected, the 4 loaded and the .jpg shown as skipped, 2026-10-27; shell extension unchanged since 2026-10-21)
- [x] Both voice engines enumerate, merge without duplicates, and are tagged by engine (0.7.11 Core: OneCore 8 voices in 375 ms, SAPI5 3 in 51 ms, merged to 8 with no duplicate, each carrying its engine; every SAPI5 voice here has a OneCore twin, so no "Desktop" row shows, 2026-10-28)
- [x] A user-installed third-party SAPI5 voice appears in the list without app changes (0.7.11: Gavin installed RHVoice 1.18.1, 64- and 32-bit, with voices Bdl, Slt and Clb, and they showed as "English (United States) · Desktop", Microsoft's voices still once each as "Windows", 2026-10-28. RHVoice registers no per-voice token, only a token enumerator, `Speech\Voices\TokenEnums\RHVoice`, a harder case than a static token. In the app, Bdl previewed, and saved a 3 000-word .docx that decoded whole, 24:08, 2026-10-28)
- [ ] Read aloud starts within the §5 budget for Zira and RHVoice Bdl, and reflects rate and pitch changes from the next paragraph (to re-walk against the player, which replaced Preview in 0.7.15. Preview passed: 0.7.11 app: sound on the app's own audio session 158-329 ms after Preview, 5 plays, Zira; the .md's first paragraph played 21.8 s at 0.9x and 11.0 s at 1.8x; pitch change heard by Gavin, 2026-10-28. On 0.7.11 RHVoice Bdl's first preview took 919 ms; 0.7.12 plays from the first sentence, and installed it started in 232 ms, then 163-198 ms, Zira 169-207 ms, 1.8x 504 ms, with Stop and restart working, 2026-10-28)
- [x] Estimated duration is within 10% of the produced audio's actual length (0.7.11 Core, the app's estimate method against Windows' reported length: 3 000-word .docx -0.7% Zira 1x MP3, -0.6% David Desktop 1x MP3, -1.1% Catherine 1.5x M4A, -1.3% Zira Desktop 0.7x WAV; 15 000-word PDF +0.7%; short .md +1.2%; RHVoice -2.8% Bdl 1x, -3.2% Slt 1.5x, 2026-10-28. In the app, Bdl at 0.9x: "about 23 min" against a 24:08 MP3. Failed on books, 1.0.0 (Gavin 2026-11-12): Dorian Gray PDF "about 11 h 40 min" alone and "about 7 h 54 min" behind Alice, against an 8:40:53 MP3; fixed by timing each document on stretches from across its text (§4.5). Core, David 1x WAV, Project Gutenberg books: Alice -2.7%, Frankenstein +2.0%, Monte Cristo +0.2% .txt and +2.3% .docx, Dorian Gray +1.7% (8 h 53 min against 8:44:38); in the Debug app Dorian Gray shows "about 8 h 53 min" alone and fourth of four. Not yet re-checked on the PDFs or from the installed package)
- [x] Extracted text is shown before conversion for every supported format (0.7.11 app: .md checked by Gavin; .txt, .docx and the 41-page PDF each showed their paragraphs and headings in the text pane, the PDF with no header or page number, 2026-10-28)
- [x] PDF extraction de-hyphenates across line breaks (0.7.11 Core, generated 41-page PDF: all 326 hyphenated line breaks came back as whole words, no "x- y" left, no false compounds, 2026-10-28; real corpus at M2)
- [x] PDF extraction does not read running headers or page numbers aloud (0.7.11 Core, same PDF: header on all 41 pages and "Page n" footers, 0 left in the text, word count exactly the body's 15 073, 2026-10-28)
- [x] Paragraph and heading breaks are audible as pauses, not run together (0.7.11: Gavin listened to the test .md read by Zira and to two documents joined in one file, 2026-10-28)
- [x] Concatenated output has no audible seam at segment joins (0.7.11: Gavin listened to the same files, including the join between two documents, 2026-10-28)
- [x] Multiple documents convert to one continuous file or one file each, as chosen (0.7.11 app, a .md and a .txt saved next to the documents: One file gave `Speech_2026-10-28.mp3`, 2:07.7; One per document with numbered names gave `01 …` 1:34.9 and `02 …` 0:31.7, 2026-10-28)
- [x] Output metadata (title, artist, album) is populated and shows correctly on a phone (0.7.2 MP3 on Android, 2026-10-25)
- [x] Conversion is cancellable within one segment and leaves no temp or partial files (0.7.11 app, 41-page PDF: Cancel at segment 3 of 248 cleared the progress row in 29-39 ms; saving next to the document, no file appeared; through the Save picker, its 0-byte file existed during conversion and was gone after; the package's TempState was empty after these cancels (checked by the hub), 2026-10-28)
- [x] Source documents are byte-identical after every operation (re-walked with Read aloud in place of the previews: installed 0.7.20 passed Gavin's testing, 2026-10-31. Passed on 0.7.11: .md, .txt, .docx, .pdf hashed before and after Core extraction, estimates, 7 conversions and 4 cancels, and the installed app's previews, 4 saves and 3 cancels, identical, 2026-10-28)
- [x] A document with no extractable text is reported clearly, not as a silent audio file (0.7.11 app, whitespace-only .txt: row reads "Can't be read aloud", text pane "This document has no text to read aloud.", and both saves listed it as skipped and wrote no file for it, 2026-10-28)
- [x] Package declares no network capability, and the code calls no networking API (0.7.11 manifest: `runFullTrust` only; no System.Net, sockets, WinHTTP/WinINet or Windows.Web in the source, Bureau.Common or shell extension; packages are PdfPig, OpenXml, System.Speech, MVVM Toolkit, WindowsAppSDK, WIL; URIs are handed to Windows only (ms-settings, Store page, mailto); Store rating dialog only when installed from the Store, 2026-10-28)
- [x] Help opens from the ? button and F1, works offline, and doesn't stop or start Read aloud (installed 0.7.22: the ? button, F1, every topic and the theme switch, Gavin, installed package, 2026-11-02; in the dev build F1 during Read aloud left it playing, 2026-10-31)
- [ ] Passes Windows App Certification Kit

---

## 8. Deliberately deferred

1. **Local neural voices (Piper and similar).** The obvious answer to voice quality, and the
   tempting one. Deferred for two reasons: it means shipping or downloading ONNX models —
   tens to hundreds of MB, which changes the app from "a utility" to "a download" — and
   **Piper's current repository is GPL-licensed**, which is incompatible with a closed-source
   Store app. If revisited, check the licence of the specific engine and model set carefully,
   and treat "bring your own model directory" as more likely viable than bundling.
2. **M4B audiobook output with chapter marks.** The natural end state for `.epub` and long
   PDFs, but it needs an MP4 chapter-atom writer that `MediaTranscoder` does not provide.
3. **`.epub` input.** Zip plus XHTML extraction; the best possible input format for this app
   and a strong v1.1 candidate.
4. **`.rtf` input.**
5. **Per-section voice assignment** — a different voice for quoted passages or headings.
6. **Pronunciation dictionary** — user-defined SSML `<phoneme>` overrides for names and jargon
   the synthesiser mangles. Small, and disproportionately appreciated by heavy users.
7. **Resume an interrupted conversion.**
8. **PDF text hidden under artwork.** Designed reports can keep a template's placeholder text
   under a cover image: the Hays Salary Guide FY26/27 (2026-10-25) has "Page title first line",
   "H2 Sub Header" and Latin filler painted beneath its cover photo, invisible in a viewer but
   extracted by PdfPig and Poppler alike. Dropping it means knowing which images are drawn after
   which text and whether they are opaque; a soft-masked or semi-transparent overlay judged
   wrongly would delete real text, so it needs measuring against the M2 corpus. The same cover
   shows two smaller faults: its visible title is dropped because it repeats as every page's
   running header, and its tagline is merged into the hidden text. Until then the preview pane
   is where the user sees it.
9. **More ways into Read aloud** (Gavin 2026-10-29): a second right-click verb "Read aloud" that
   opens the app and starts playing (1.0 has the one item "Convert to audio or read aloud", and
   the app never plays on launch); media keys and the System Media Transport Controls.

---

## 9. Store submission notes

- Use ClickTo: Slideshow's `docs/store/` as the template: listing, submission checklist, hero
  art source. Privacy policies live in the separate `privacy-policies` repo, not in `docs/store/`.
  Shared conventions and the family identity table are in `Bureau.Common/docs/family-guide.md`.
- **Lead the listing on offline and free**: no subscription, no account, no upload, no
  per-character charge. That is the entire competitive frame in this category
- Say plainly in the listing that voice quality depends on the voices installed in Windows, and
  link Microsoft's instructions for adding Speech language packs. Setting this expectation up
  front is the single highest-leverage thing available for avoiding one-star "sounds robotic"
  reviews
- Screenshots should show the voice list with several voices visible — choice is the selling point
- About-box third-party list: System.Speech (MIT), DocumentFormat.OpenXml (MIT), PdfPig
  (Apache 2.0), plus CommunityToolkit.Mvvm and WIL from the ported app layer and anything
  `Bureau.Common` brings. Credit what the build actually contains. **Done 2026-11-05**
  (`MainWindow.xaml`, `AboutDialog.ThirdPartyNotices`): the five packages, one shared MIT
  notice, and for PdfPig its NOTICES text and its whole LICENSE (Apache 2.0 plus the EXTERNAL
  COMPONENTS licences), checked against the packages and repos on 2026-11-05. `Bureau.Common` brings nothing beyond the
  Windows App SDK, which is a framework package Windows installs and isn't credited
- Age rating answers carry over unchanged

---

## 10. Constraints and cautions

- **Never modify source files.** Documents are opened read-only, always.
- **Passwords are never persisted.** A PDF's password goes to the two PDF libraries for one read
  and is dropped: never to disk, settings or the log, and no field holds it (§4.2).
- **Explorer stability.** Wrap everything in the shell extension; fail to no-menu-entry.
- **No telemetry, no network calls, no auto-update.** Here it is also the product's main claim,
  and a single network-touching dependency invalidates it.
- **Voice quality is not fully in our control.** It is set by what the user has installed. Say so
  in the UI as well as the listing, and make "get more voices" a visible, helpful action rather
  than something users have to discover.
- **Bundle no voices.** A voice the user installed is licensed to the user; a voice we ship is
  our licensing problem.
- **Extraction quality matters more than synthesis quality.** Most bad output will be bad text,
  not bad speech. The preview pane exists for exactly this reason — never hide it.
- **Temp file hygiene.** Assembled WAVs are large. Clean up on cancel, on error, and prune on
  launch. The closest precedent is Slideshow's `OggAudioTranscoder.PruneStaleCache(TimeSpan)`,
  an age-based temp-cache prune called from `App.xaml.cs`. `AppLog.PruneOldLogs` only keeps the
  newest N log files.
- **Long operations need honest progress.** Minutes of work behind an indeterminate spinner is
  the most common reason a user kills a process and leaves a bad review.
