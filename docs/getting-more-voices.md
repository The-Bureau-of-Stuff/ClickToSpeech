# ClickTo: Speech — getting more voices

ClickTo: Speech comes with no voices of its own. It reads with the voices already installed in
Windows, and every voice you add to Windows appears in its voice list. This guide covers the two
kinds of voice the app can use, how to add each, and what to check when a voice doesn't appear.

The short version is in the app: press **?** (or F1) and open **Getting more voices**.

## The two kinds of voice

Each voice in the list under **VOICE** shows its language and a tag, for example
"English (United States) · Windows".

- **Windows**: Windows' own voices, the ones you add in Windows' speech settings.
- **Desktop**: the classic kind of Windows voice, often called a SAPI 5 voice. This is where
  voices from other makers install.

Both kinds work the same way in the app: Play, Speed, Pitch and Save are the same for each.

Microsoft installs some of its voices in both forms (for example "Microsoft David" and
"Microsoft David Desktop"). The app lists such a voice once, tagged Windows.

## Adding Microsoft voices

1. In the app, press **Get more voices**, below the Play and Stop buttons. It opens Windows'
   speech settings. (You can also open **Settings > Time & language > Speech** yourself.)
2. Add the voices you want there. Windows downloads them; this is Windows doing it, not the app,
   which never goes online.
3. Close ClickTo: Speech and open it again. The new voices appear tagged **Windows**.

Windows offers voices for many languages. A voice reads best in its own language, so for a
document in French choose a French voice.

## Adding voices from other makers

Any voice made for Windows desktop programs (SAPI 5) should appear, tagged **Desktop**, as long as
it is a 64-bit voice (see below). Install it with its own installer, then close ClickTo: Speech and
open it again.

### Worked example: RHVoice (free)

RHVoice is a free, open-source voice for Windows, with English voices among others. It is the
third-party voice this app has been tested with.

1. Go to RHVoice's download page. **The downloads listed first are for NVDA, the screen reader,
   and are the wrong ones for this app.** Further down, choose **Download the voice for other
   Windows programs**.
2. Pick a voice. The English voices are named after the speakers of the CMU ARCTIC recordings
   they were built from, by their initials:
   - **Bdl**: US English, male
   - **Slt**: US English, female
   - **Clb**: US English, female
3. Run the voice's installer. Each voice's installer is complete on its own: you don't need to
   install RHVoice itself, or anything else, first.
4. Close ClickTo: Speech and open it again. The voice appears under its name, followed by
   "English (United States) · Desktop".
5. Press Play to hear it on your document before you save.

### Other makers

Other companies sell voices for Windows. Before you buy, check that the voice is described as
working with Windows desktop programs (SAPI 5) and that it includes a 64-bit version. Only RHVoice
has been tried with this app so far.

A voice is licensed to you by its maker. If you plan to share or publish the audio you make,
check the voice's licence first: some paid voices limit what their recordings may be used for.

## When a voice doesn't appear

- **Open the app again.** The voice list is read when the app opens, so a voice installed while
  it was open isn't listed until next time.
- **It may be a 32-bit voice.** ClickTo: Speech is a 64-bit program and sees only 64-bit voices.
  A voice that installs for 32-bit programs only isn't listed, even though older 32-bit programs
  can use it. Look for a 64-bit version from the voice's maker.
- **It may be made for one program only.** RHVoice's NVDA version, for example, is installed into
  NVDA, not into Windows, so other programs can't use it. Install the version for other Windows
  programs instead.

## When a voice doesn't speak

If a voice fails while reading, what it had already read plays to the end, then reading stops and
the message at the bottom of the window names the voice: "*voice* couldn't speak. Try another voice; if this one never works, reinstalling it may
help." Nothing else is affected: choose another voice and carry on. If the same voice always
fails, uninstall it and install it again from its maker.
