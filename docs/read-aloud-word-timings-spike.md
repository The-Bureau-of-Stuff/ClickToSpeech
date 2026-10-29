# Read aloud spike: word timings from both engines

Run on 2026-10-29 on Gavin's machine, headless: synthesis to memory only, nothing played. The check is
`tools/WordTimingSpike`, a console project outside `ClickToSpeech.sln`, so the normal build and test
pass never run it. Run it from the repo root with `dotnet run --project tools/WordTimingSpike`, plus:

- no argument: every installed voice of both engines, three paragraphs, rate 1x and 1.8x, pitch Medium
  (no `<prosody>`) and High (with it). Every cue is printed for the two short paragraphs at 1x, pitch High.
- `--probe`: short texts that isolate one thing each (an accent, an emoji, `&`, quotes), on Zira and
  Bdl, every cue printed.
- `--sapi-formats`: SAPI's AudioPosition against the output sample rate, and the end-mark correction.
- `--sapi-context`: whether SpeakProgress needs a context to arrive (it doesn't).
- `--pipeline`: the app's own providers, after "Word timings through the pipeline" (section 5).

The SSML is the app's own `Ssml.ForText`. The test paragraphs:

1. `Smith & Jones said "the gap is < 4 mm" and didn't argue. Dr. Brown's well-known reply cost $1,234.50 on 3 May.`
2. `Café owners 👍 liked it; the U.S. team (e.g. 'the A-list') scored 7-3 at 10:45 p.m. Then it ended.`
3. Five ordinary sentences with an `&`, a number and hyphenated words, repeated to 2,351 characters.
   Synthesised whole, not split at 1,500 as `Segmenter` would, to see whether positions hold that far in.

## Voices found

| Engine | Voices |
|---|---|
| OneCore | Microsoft David, George, Hazel, Susan, Catherine, Zira, Mark, James |
| SAPI5 (64-bit) | Microsoft David Desktop, Hazel Desktop, Zira Desktop; RHVoice Bdl, Clb, Slt |

Every voice behaved the same as the others on its engine, so the answers are per engine. The three
RHVoice voices (the only third-party ones) behave alike, and differently from Microsoft's Desktop
voices in two ways noted below.

## 1. Are word boundaries reported, and for every word?

Yes, by every voice. A voice that reports none was not found, so the paragraph-only fallback is
still unexercised.

- **OneCore** (`Options.IncludeWordBoundaryMetadata`): the stream's `TimedMetadataTracks` holds a
  track with Id `SpeechWord` (and `SpeechSentence` when sentence metadata is on), of `SpeechCue`s.
  **One cue per spoken word, not per written token**: `$1,234.50` gave 11 cues, `4 mm` and `3 May`
  2 each, `7-3` 3, `10:45 p.m.` 5, all sharing the token's range. Two tokens can share one range
  (`4 mm`, `3 May`, `10:45 p.m.`). Punctuation has no cue and is never inside a range. A symbol the
  voice doesn't speak has no cue: Zira, David and the rest skip `<` (no gap in the times either).
  The en-GB and en-AU voices gave 33 cues on paragraph 1 where the en-US ones gave 31, so the count
  varies by voice.
- **SAPI, Microsoft Desktop voices** (`SpeakProgress`): the same one-per-spoken-word pattern as
  OneCore (the same Microsoft front end): 11 events for `$1,234.50`, 2 for `4 mm`. `Text` is the
  word without trailing punctuation (`argue`, `e.g.`).
- **SAPI, RHVoice**: exactly one event per whitespace-separated token (22 of 22, 19 of 19, 423 of
  423), `<`, `&` and the emoji included. `Text` is the whole token, punctuation and all (`it.`,
  `'A-list')`, `(e.g.`).

## 2. SSML or plain text, and the mapping back

Both engines give positions into the **SSML string**, never the plain text (0 cues matched as
plain-text offsets on any voice), but not the same way.

**OneCore: a UTF-16 index into the whole SSML string, markup included, entities at full length.**
`StartPositionInInput` is the first character and `EndPositionInInput` the last (inclusive), so a
cue's `Text` is just that slice of the SSML (`&amp;`, `didn&apos;t`). With no `<prosody>`, the first
word sits at 85 (the length of the `<speak ...>` tag plus `<s>`); with `pitch='high'` it sits at
107, the 22 characters of `<prosody pitch='high'>` later. Back to plain text: walk the SSML, skip
tags, count each entity as one plain character, and skip the plain whitespace between sentences
that `Ssml.ForText` leaves out (`Segmenter.SplitSentences` drops it, so `</s><s>` has no space).
The spike's `MapSsmlToPlain` does this. Every cue on every OneCore voice lands on its word that way,
apart from the non-BMP case below.

**SAPI: the SSML index where the enclosing `<s>` element's text starts, plus an index into that
sentence's text with its entities decoded.** Inside a sentence, each entity counts as one character,
so the raw SSML offset runs ahead by 4 per `&amp;`, 5 per `&quot;` or `&apos;` and 3 per `&lt;`, and
the offset snaps back at the next element. Example from paragraph 1: `&` reports 113 (right), `Jones`
reports 115 (raw 119), `gap` 131 (raw 140), and `Dr.` in the next `<s>` reports 192 (right again).
The prosody wrapper moves the sentence start like any other markup and changes nothing else. Back to
plain text: find the last `<s>` at or before the position; plain start = that sentence's start in the
paragraph + (position − index just after that `<s>`). The spike's `SapiPlainStart` does this, and
checked against the word SAPI names in `Text`, it lands on it for **every** cue on all six SAPI voices,
at both rates and both pitches (31/31, 24/24, 426/426 and so on).

**SAPI's `CharacterCount` is unusable**: values like 9 for `Smith` or 33 for `didn't` match neither
the raw nor the decoded text. Take the word's length from `Text` instead, or from the plain token at
the start position. RHVoice's `Text` includes punctuation; the Desktop voices' doesn't.

## 3. Timing, from the numbers

"Keeps pace by ear" can't be checked headless. It **moves to the build-and-check task** ("Version bump
and build and install and check in the app" under Read aloud), whose note already lists the ear check
at 1x and 1.8x on Zira and Bdl.

**OneCore: plausible on every voice.**
- First cue at 0.101 s at 1x and about 0.05 s at 1.8x; the audio's first sound (|sample| > 300)
  falls at 0.10 to 0.27 s. The first `SpeechSentence` cue is at 0.001 s.
- Cue times rise monotonically, and so do positions.
- The last word cue falls before the end of the sound on every clip: on the 2,351-character
  paragraph, Zira's last word starts at 132.90 s and the sound ends at 133.25 s of a 134.00 s clip.
- 1.8x scales as expected: last-word time 1.8x over 1x = 0.558 (1/1.8 = 0.556) on seven voices, and
  0.535 on David (the voice itself speeds up a little more).
- `Duration` is always 0: a word's end has to be the next cue's start.

**SAPI: the times are on the wrong scale, and that is a real finding.** `AudioPosition` acts as if
the audio were at the voice's own sample rate, not at the 22,050 Hz the app asks for:

| Voice | Output 16,000 Hz | Output 22,050 Hz (the app's) | Output 24,000 Hz |
|---|---|---|---|
| Zira Desktop: last word / end of sound | 0.997 | 1.375 | 1.496 |
| Bdl: last word / end of sound | 0.664 | 0.916 | 0.996 |

So the Desktop voices' native rate is 16 kHz and RHVoice's 24 kHz, and the true time is
`AudioPosition × native rate / 22,050`. At the app's 22,050 Hz, Desktop voices report 37.5% late (the
last word of a 140 s clip at 192 s, past the clip's end) and RHVoice 8.4% early (11 s early by the end
of the long paragraph). The error grows through the clip, so over a short paragraph it's small but
still there. The native rate can't be read: `VoiceInfo.SupportedAudioFormats` is empty for all six
voices, and `SetOutputToWaveStream` with no format writes 22,050 Hz for all of them.

**The fix that works: put `<mark name='end'/>` before `</speak>`.** Its `BookmarkReached.AudioPosition` is
on the same skewed scale, so real clip length ÷ mark position gives the factor: 0.727 for David Desktop
(16,000/22,050 = 0.726), 1.088 for Bdl (24,000/22,050 = 1.088). Snapping that to the nearest
common-rate ratio (8, 11.025, 16, 22.05, 24, 44.1, 48 kHz over 22.05) makes it exact. The mark
changed the clip length by 0.2 s on David Desktop and not at all on the others; the join trims
quiet at the ends anyway. The mark goes into the SAPI provider's SSML only, not into `Ssml.ForText`.

With the scale corrected, SAPI is plausible too: the first cue is at 0.000 s (RHVoice, sound from
0.04 to 0.08 s) or 0.137 s × 16/22.05 = 0.099 s (Desktop), times and positions rise monotonically,
and the corrected last word falls just before the end of the sound. 1.8x maps to SAPI rate 5, which is
3^0.5 = 1.73x (as for saving today), and the last-word ratio 1.8x/1x is 0.575 on RHVoice (expected
0.577) and 0.552 to 0.578 on the Desktop voices.

## 4. Surprises

- **SAPI's time scale** (above). Without the correction, the word highlight would drift off the
  speech on every SAPI voice, badly on the Microsoft Desktop ones.
- **OneCore and non-BMP characters (emoji).** From the sentence that holds one, every OneCore
  position is one character short per such character, **including the words before it in that
  sentence** and every later sentence (`Owners 👍 liked it.` reports `>Owner` for `Owners`). In
  paragraph 2, a second character of drift turned up mid-sentence after `A-list')`, which the probes
  didn't reproduce without the emoji (the same text without it was exact). Not fully pinned down.
  Accented BMP letters (`Café`, `naïve`, `résumé`) are exact, so the unit is UTF-16 except around
  surrogate pairs. SAPI handles the emoji exactly (`👍` at its right offset, length 2). Suggested
  handling: snap each cue's mapped start to the plain token it falls in or, if it falls on
  whitespace, the one after; that fixes the one-short case. Emoji in documents are rare; a wrong
  word highlighted in such a paragraph is the cost if snapping misses.
- **Repeated cues for one range** (OneCore and Desktop SAPI: numbers, `4 mm`, dates). The highlight
  should keep the first cue of a range and drop the rest, or it'll re-light the same word.
- **OneCore sentence cues are unreliable**: the `SpeechSentence` cue for `Then it ended.` started at
  `0:45 p.m. Then`. Use the word track only. No other cue types appeared (two tracks, `SpeechWord`
  and `SpeechSentence`, both kind `Speech`).
- **SAPI events**: `SpeakCompleted` never fires for the synchronous `SpeakSsml` (it's for
  `SpeakAsync`), but every `SpeakProgress` has arrived, in time order, by the time `SpeakSsml`
  returns. That holds when the synthesiser was created under a `SynchronizationContext`, as the
  app's is (`SpeechEngines` is built on the UI thread), and spoken on a pool thread, as
  `SapiVoiceProvider` does: no callback was posted to the context. Microsoft Desktop voices also raise
  phoneme and viseme events (Hazel only visemes); RHVoice raises neither.
- **Long input is fine**: positions stay exact 2,351 characters in on both engines, so the 1,500
  limit isn't needed for timings. The app's split stays for its own reasons.

## 5. Through the pipeline (2026-10-29, `--pipeline`)

Run after "Word timings through the pipeline" landed, on the same machine, to memory only.

- **Words**: on OneCore Zira, SAPI Zira Desktop and Bdl, at 1x and 1.8x, pitch Medium and High, the
  providers' word starts (mapped back to the text by `Ssml.WordsInText`) equal this spike's own
  mapping of the raw cues on every paragraph (19/19, 18/18, 423/423 and so on), none starts on a
  space, times rise, and the last word falls before the end of the sound. The SAPI times now land
  inside the clip (Zira Desktop's last word at 137.1 s of 138.2 s, where uncorrected it was past
  the end).
- **Audio unchanged**: OneCore's word metadata leaves every voice's clip identical, sample for
  sample. SAPI's end mark leaves Zira Desktop, Bdl, Clb and Slt identical; on David and Hazel
  Desktop it adds exact-zero padding at the end (0.2 s at 1x) and nothing else. Saving, the
  estimate and playback all drop that padding (`JoinPauses.WithoutTrailingZeros`), so saved files
  don't change.
- **Emoji, pinned down further by new `--probe` texts**: the one-short drift starts at the emoji's
  own sentence, or at the next one when an entity comes before the emoji in that sentence
  (`Tom & Jerry 👍 ran.` came back exact, then one short from `Then`). Both cases are corrected.
  An **entity after an emoji** breaks the positions by varying amounts (-2, +2, -9, -10
  characters in one sentence), which is the "second character of drift" in paragraph 2. A OneCore
  clip like that reports no words, so its paragraph is highlighted alone
  (`OneCoreVoiceProvider.PositionsCanBeMapped`).
