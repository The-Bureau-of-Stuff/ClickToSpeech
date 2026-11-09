# ClickTo: Speech — release notes

What changed in each release, written for the people who use the app. Newest first. Each entry is
added in the same commit as the change it describes.

## 1.0.0 — not yet released

First release on the Microsoft Store.

### New

- Select documents in File Explorer, right-click and choose **Convert to audio or read aloud**. You can also drag documents or a folder onto the window, or add them with the round + button. A document already in the list isn't added twice.
- Reads plain text, Markdown, Word documents and PDFs. Scanned PDF pages are read with Windows' own text recognition, on your PC.
- Password-protected PDFs ask for their password once, showing which PDF it is for. The password is never saved. A PDF whose password is wrong, or that you skip, is listed as skipped and the other documents carry on. Windows' text recognition can't open a PDF with AES-256 encryption, so its text is read but its scanned pages aren't, and one with nothing but scanned pages is listed as skipped.
- Check the text first: the text pane shows exactly what will be read, with the running headers, page numbers and broken hyphenation of PDFs cleaned up and Markdown's symbols left out. In a PDF table, cells holding only numbers may be left out, so it's worth a look before saving.
- Every voice Windows lets other apps use, from both of its speech systems, in one list. Adjust speed and pitch. Narrator's natural voices (such as Aria, Guy and Jenny) are kept by Windows for Narrator and can't be used.
- Listen in the app: Play reads aloud from the start of the selected document, or from any paragraph you click, and carries on down the list. The paragraph and the word being read are highlighted. Pause, Stop, and next and previous paragraph; Space plays and pauses.
- See about how long the audio will be before you save it.
- Save as MP3, M4A or WAV, tagged with title and voice, as one file for all the documents or one file each, with progress and a Cancel that works. While it saves, the list and the options are locked and Play is off, so what's saved is what you see.
- Reorder or remove documents, and undo with Ctrl+Z.
- Help: press F1, or the ? button beside About. It covers getting started, checking the text, listening, voices, saving, troubleshooting and the keyboard shortcuts.
- Works entirely offline: no account, no upload, no network connections of any kind. Your documents are only ever read, never changed.
