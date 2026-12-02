# ClickToSpeech

## Project Overview
A single-purpose Windows utility: select documents (`.txt`, `.md`, `.docx`, `.pdf`) in File
Explorer, right-click **Convert to audio or read aloud**, check the extracted text, pick a voice
from every voice installed in Windows (OneCore *and* SAPI5), listen in the window (Read aloud),
then save MP3, M4A or WAV. Offline, always. `docs/clickto-speech-spec.md` is the authoritative spec; start at its §0.

## The ClickTo family
This app is one of a family. The family context below is loaded from the submodule, as of its
pinned commit. It says where the shared conventions and lessons live; family-wide lessons go
there, not into this repo's notes.

@external/Bureau.Common/docs/family-context.md

**Naming:** repo, solution (`ClickToSpeech.sln`), all projects
(`ClickToSpeech.App`/`.Core`/`.Cli`/`.ShellExtension`/`.Package`) and namespaces are
`ClickToSpeech.*`. The product and Store name is **ClickTo: Speech**: window title, manifest
`DisplayName`, and all `../bureau-internal/ClickToSpeech/store/*` copy.

**Port, don't invent.** Copy from `ClickToSlideshow` (the newer sibling) before
writing anything from scratch, and from `ClickToPDF` for the behaviours only it
has (spec §0.3, the starred items). A near-duplicate written from scratch is a defect.

## Shared code: Bureau.Common (git submodule)
The About dialog, cross-promo panel, rating prompt, title-bar theming, surface palette and
`IconButtonStyle` come from the shared
[Bureau.Common](https://github.com/The-Bureau-of-Stuff/Bureau.Common) repo, mounted
at `external/Bureau.Common` and pinned to one commit.
- Clone with `git clone --recurse-submodules`. After a pull that moves the pin, run
  `git submodule update --init`. Without it, `external/Bureau.Common` is empty and the build
  fails on the missing project.
- Change shared chrome **in Bureau.Common**: commit and push there first, then bump the pin
  here (`git -C external/Bureau.Common pull`, then commit the submodule change). Don't edit
  the files under `external/` as if they were this repo's.
- Read `external/Bureau.Common/CLAUDE.md` before touching it. Its rules include: no network
  calls, its own resource map for strings, and the WindowsAppSDK version kept in step with
  this app's.
- App-specific resources stay in this app's `App.xaml` (so far the read-aloud highlight brushes).
- **Pinned to `fd5b4ec`**, moved on 2026-10-31 to pick up the shared Help window (`Help/`). Before
  that `839f5f3` (2026-10-27) brought the code style in family-context.md. `75e48ca` (2026-10-25) is the floor: it holds the
  rating-prompt fix (the Store rating API crashed the sideloaded 0.7.0 package after a clean save).
  Other pin moves happen in every app at once (`../bureau-internal/Bureau.Common/parallel-build-plan.md` (private) §5).

## Build
```
ClickToSpeech.sln
├── ClickToSpeech.Core/             C# / .NET 8 — extraction, voices, synthesis, encoding
├── ClickToSpeech.Cli/              C# console — headless convert, the M1 proving ground
├── ClickToSpeech.App/              C# / .NET 8 / WinUI 3 — document list and save flow
├── ClickToSpeech.ShellExtension/   C++ (WRL) DLL — IExplorerCommand, launches the app
└── ClickToSpeech.Package/          Windows Application Packaging Project → MSIX
```

- `.Core` / `.Cli` / `.App` (csproj): `dotnet build` / `dotnet run`. `.App` needs `-r win-x64`.
- Headless convert: `dotnet run --project src/ClickToSpeech.Cli -- --input <doc.txt|.docx|.pdf> --output
  <out.mp3|.m4a|.wav> [--voice "<name>"]`, the format following the extension; `--list-voices`
  lists both engines. It prints where every segment starts, so the joins can be listened to
  directly. `--input <doc> --text` prints only the extracted text, as the preview will show it:
  the way to check PDF extraction (spec §4.2).
- `.ShellExtension` (vcxproj) and `.Package` (wapproj): VS2022's own MSBuild, through
  `powershell -ExecutionPolicy Bypass -File ./build.ps1 [-Configuration Release]
  [-CertificateThumbprint <thumbprint>]`. The MSIX lands in `src/ClickToSpeech.Package/AppPackages/`.
- **Shell extension CLSID: `{C04F5BA5-F164-4831-9300-A7D0CBCDBA70}`**, assigned by hand. It lives
  in `Guid.h` (both forms), `ExplorerCommand.h`'s `__declspec(uuid(...))`, and the manifest's
  `com:Class Id` and both `desktop5:Verb Clsid` values. Never change it.
- Signing: a per-machine dev cert, `src/ClickToSpeech.Package/ClickToSpeech.Package_TemporaryKey.pfx`
  (gitignored), Subject matching the manifest Publisher, trusted in `LocalMachine\TrustedPeople`.
  This one has a password, which stays out of the repo; pass `-CertificateThumbprint` to sign
  with a matching-Subject cert from `CurrentUser\My` instead.

## Tests
`dotnet test` over the xunit projects under `tests/` (`ClickToSpeech.Core.Tests`,
`ClickToSpeech.App.Tests`). Build `.App` for `win-x64` first or the App tests fail restore.

## Milestones
Spec §6. **M0, the voice feasibility gate, passed on 2026-10-04.** From the installed 0.1.0.0 MSIX,
`System.Speech` (SAPI5) enumerated its voices, synthesised a paragraph to WAV and spoke straight
to the speakers, alongside `Windows.Media.SpeechSynthesis` (OneCore). The spike and its raw
report (`docs/m0-report.txt`) live on the `m0-voice-spike` branch, never on `master`.
**M2, PDF extraction, built on 2026-10-06.** Spec §4.2's "Decided at M2" lists what it does and
doesn't do (tables are not handled).
**M3, the window, built on 2026-10-21.** Document list, preview pane, voice panel, live estimate;
spec §4.3 and §4.5's "Decided at M3". Run it on documents with
`dotnet run --project src/ClickToSpeech.App -r win-x64 -- <doc> [<doc>...]`.
**M4, the save flow, built on 2026-10-22.** Options panel, MP3/M4A/WAV with tags, one file or one
per document, progress with Cancel, close prompts; spec §4.5's "Decided at M4".
**Scanned PDFs, added on 2026-10-25.** A PDF page with no text is read by Windows' own offline OCR;
spec §4.2's "Decided after M4, scanned pages". Needs a Windows language with recognition installed.
**Password-protected PDFs, added on 2026-11-09** for 1.0.0, with the encryption measurements; spec
§4.2's "Decided before 1.0.0".

What M0 did not prove, and M1–M3 must keep in mind:
- **No third-party SAPI5 voice was installed** on the test machine, only Microsoft's David and
  Zira. That a vendor voice appears is still unverified (spec §7).
- **The app is a 64-bit process, so SAPI5 sees only 64-bit voice registrations.** A third-party
  voice that installs only under `WOW6432Node` (32-bit) will not appear.
- **The engines output different formats:** OneCore 16 kHz and SAPI5 22.05 kHz, both 16-bit mono.
  The PCM concatenation in spec §4.4 has to handle the voice's own format.

## Progress

Milestones and tasks are tracked in `../bureau-internal/ClickToSpeech/PROGRESS.md` (private) (format:
`~/.claude/init-shared/progress-format.md`). Keep it current as you work: mark the task you
start `status: active`, tick finished tasks and add `done:` with today's date, and add tasks
you discover.

## Code standards

General code standards (naming, function splitting, comments, tests, etc.) load from user scope
(`~/.claude/CLAUDE.md`). This section holds only what is specific to this repo.

**Search before you write.** Grep for an existing helper, type, constant, or utility that
already does this before adding a new one — including in the sibling `ClickToSlideshow` and
`ClickToPDF` repos. Adding a near-duplicate is a defect, not a neutral choice. If you looked and
found nothing, that is worth one line in your summary.

**Copy-paste duplication:** `npx jscpd .` uses this repo's `.jscpd.json`.

## Notes
- Never modify, move or delete the user's documents — read-only access only.
- Passwords are never persisted: not to disk, settings or the log, and no field holds one. A PDF's
  password goes to the two PDF libraries for one read and is dropped (spec §4.2).
- No telemetry, no network calls, no cloud, no accounts, no auto-updater. Here it is also the
  product's main claim (spec §10), so no dependency that touches the network, ever.
- Bundle no voices (spec §10). A voice the user installed is licensed to the user.
- Temp audio goes through `AppDataFolders.TempRoot` (TempState when packaged), never a literal
  `%LOCALAPPDATA%` path. The one exception is the shell extension's `.list`/`.skipped` launch
  files: they go to a fixed `%LOCALAPPDATA%\Temp\ClickToSpeech`, which survives an uninstall. The
  app deletes each after reading it; nothing else sweeps that folder. Don't copy that path for
  anything else.
- Full acceptance criteria: `docs/clickto-speech-spec.md` §7.

## GUI tests

Anything that shows a window on the desktop (the app under test, a GUI test run) must be launched through
`powershell -NoProfile -File "run-gui-test.ps1" -Project ClickToSpeech -Command "<command>"`.
It holds the desktop lock while the command runs, and waits if a hub worker is using the desktop.
