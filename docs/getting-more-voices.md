# ClickTo: Speech — getting more voices

ClickTo: Speech comes with no voices of its own. It reads with the voices already installed in
Windows that Windows lets other programs use. This guide covers how to add Microsoft's voices,
which voices can't be used, and what to check when a voice doesn't appear.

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
2. Under **Manage voices**, choose **Add voices**, then pick the languages you want. Windows
   downloads them; this is Windows doing it, not the app, which never goes online.
3. Close ClickTo: Speech and open it again. The new voices appear tagged **Windows**.

This adds Microsoft's standard voices for each language you choose: for example Hazel, George
and Susan for English (United Kingdom), or Catherine and James for English (Australia). They are
clear and easy to follow, but they do sound synthetic.

A voice reads best in its own language, so for a document in French choose a French voice.

## Narrator's natural voices can't be used

Windows 11 also offers natural voices (such as Aria, Guy and Jenny), added from Narrator's
settings. **ClickTo: Speech can't use them, and they don't appear in its voice list.** Windows
makes them available to Narrator only, not to other programs, so no app that uses Windows' own
voices can read or save with them. Installing them does no harm, but it adds nothing to
ClickTo: Speech.

## Voices from other makers

A voice from another maker that is made for Windows desktop programs (SAPI 5) appears tagged
**Desktop**, as long as it is a 64-bit voice (see below). Install it with its own installer, then
close ClickTo: Speech and open it again.

A voice is licensed to you by its maker. If you plan to share or publish the audio you make,
check the voice's licence first: some paid voices limit what their recordings may be used for.

## When a voice doesn't appear

- **Open the app again.** The voice list is read when the app opens, so a voice installed while
  it was open isn't listed until next time.
- **It may be one of Narrator's natural voices.** These can't be used (see above).
- **It may be a 32-bit voice.** ClickTo: Speech is a 64-bit program and sees only 64-bit voices.
  A voice that installs for 32-bit programs only isn't listed, even though older 32-bit programs
  can use it. Look for a 64-bit version from the voice's maker.
- **It may be made for one program only.** A voice installed into a screen reader, for example,
  is often for that program alone, so other programs can't use it. Look for a version for other
  Windows programs.

## When a voice doesn't speak

If a voice fails while reading, what it had already read plays to the end, then reading stops and
the message at the bottom of the window names the voice: "*voice* couldn't speak. Try another voice; if this one never works, reinstalling it may
help." Nothing else is affected: choose another voice and carry on. If the same voice always
fails, uninstall it and install it again from its maker.
