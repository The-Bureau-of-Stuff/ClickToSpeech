# ClickTo: Speech — release notes

What changed in each release, written for the people who use the app. Newest first. Each entry is
added in the same commit as the change it describes.

## 0.7.23 — unreleased

### Improvements

- Help now warns that in a PDF table, cells holding only numbers may be left out, and that a scanned table is read a column at a time, so it's worth checking the text before saving.

## 0.7.22 — unreleased

### New

- Help: press F1, or the ? button beside About, to open Help in its own window. It covers getting started, checking the text, listening, voices, saving, troubleshooting and the keyboard shortcuts, and works offline like the rest of the app.

### Fixes

- Changing voice while reading no longer stops reading, now and then, with a message that the previous voice couldn't speak.

## 0.7.21 — unreleased

### Fixes

- Reading aloud no longer stops early when the next document is still being read, such as a scanned PDF still being recognised: it waits for it, then carries on.
- If playback itself fails (not a voice), reading now stops cleanly instead of showing Pause with nothing playing.
- Space no longer plays or pauses from a control the app doesn't know, so it can't also do that control's own Space action.

## 0.7.20 — unreleased

### Improvements

- Selecting a file the app doesn't read, such as a picture, no longer stops the app from asking for a rating after a save. A document it couldn't read, or a voice that failed, still does.

## 0.7.19 — unreleased

### Improvements

- Reading aloud carries on down the Documents list, one document after another in the list's order, and selects each as it reaches it. Next and previous paragraph cross from one document to the next. Documents added while reading are read after the others; reordering the list, Undo, or removing a document still to be read stops reading.
- Space plays and pauses, except where Space already does something (a button, a list, a drop-down). The Play button's tooltip says so.
- In a paragraph taller than the text pane, the word being read stays in view.
- A voice that fails while reading is named in the message bar, and the right voice is named even if you changed voice while reading.
- The right-click menu now reads "Convert to audio or read aloud".

## 0.7.18 — unreleased

### Improvements

- Clicking a paragraph in the text pane reads from it at once again. A double-click to select a word starts reading once, not twice.

## 0.7.17 — unreleased

### Improvements

- Pause pressed before the first words are heard, or while the voice switches between Windows and Desktop voices, now holds instead of being ignored. Removing the document being read, or undoing its add, stops reading it. Double-click a word in the text pane to select it without starting or restarting reading; a single click still reads from that paragraph.

## 0.7.16 — unreleased

### Improvements

- While reading aloud, the text pane highlights the paragraph being read and the word being spoken, and keeps it in view. Click a paragraph, or press Enter on it, to start reading from there.

## 0.7.15 — unreleased

### Improvements

- Listen in the app: Play reads the selected document aloud from the start, with Pause, Stop, and next and previous paragraph, and shows about how long is left. A change of voice, speed or pitch is heard from the next paragraph. Saving stops playback first. Play replaces the Preview button.

## 0.7.14 — unreleased

### Improvements

- Drag documents or a folder from File Explorer onto the window to add them; a folder adds the documents directly inside it, as the right-click menu does. The round + at the bottom of the document list replaces the Add button.
- A document that is already in the list isn't added again, and the message says so ("already added: report.docx").
- Saved, skipped and error messages now appear in one bar at the bottom of the window, with Open and Show in folder after a save.

## 0.7.11 — unreleased

### Improvements

- Markdown files now read without stray symbols from quotes, tables, images, rules, HTML comments and HTML tags; list items read as separate sentences. Reference-style images and mid-line HTML comments handled correctly.

## 0.7.7 — unreleased

### Improvements

- Markdown (`.md`) files can now be opened and read aloud.

## 0.7.6 — unreleased
