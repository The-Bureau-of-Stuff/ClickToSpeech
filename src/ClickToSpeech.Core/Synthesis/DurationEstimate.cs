using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;

namespace ClickToSpeech.Core.Synthesis;

// How fast one voice reads at one rate: seconds of speech per character of text, and the quiet
// the engine pads each clip with. Measure it at the rate being estimated for, not at 1x and
// scaled: speech shortens by more than the rate (measured over 3 000 words, David at 1.5x: a 1x
// measurement scaled by the rate overestimated by 6-7%, one taken at 1.5x by 3.7%).
public sealed record VoiceTiming(double SecondsPerCharacter, TimeSpan LeadingQuiet, TimeSpan TrailingQuiet)
{
    // sample comes from DurationEstimate.SampleSegments and must not be empty.
    public static async Task<VoiceTiming> MeasureAsync(
        IVoiceProvider provider, Voice voice, double rate, IReadOnlyList<SpeechSegment> sample)
    {
        var clips = new List<(MonoPcm Clip, int CharacterCount)>(sample.Count);
        foreach (SpeechSegment segment in sample)
        {
            SpokenClip clip = await provider.SynthesizeSsmlAsync(
                voice, Ssml.ForText(segment.Text, voice.Language), rate, CancellationToken.None);
            clips.Add((clip.Audio, segment.Text.Length));
        }

        return Measure(clips);
    }

    // Each clip is one segment spoken on its own, as the save speaks it, so the pause between two
    // of them is the joiner's and only the pauses inside a segment count as speech. The quiet at the
    // ends is each clip's average.
    public static VoiceTiming Measure(IReadOnlyList<(MonoPcm Clip, int CharacterCount)> clips)
    {
        double speechSeconds = 0;
        double leadingSeconds = 0;
        double trailingSeconds = 0;
        foreach ((MonoPcm clip, _) in clips)
        {
            int leading = JoinPauses.LeadingQuietSamples(clip.Samples);
            ReadOnlySpan<short> audio = JoinPauses.WithoutTrailingZeros(clip.Samples);
            int trailing = JoinPauses.TrailingQuietSamples(audio);
            speechSeconds += Math.Max(0, audio.Length - leading - trailing) / (double)clip.SampleRate;
            leadingSeconds += leading / (double)clip.SampleRate;
            trailingSeconds += Math.Min(trailing, audio.Length - leading) / (double)clip.SampleRate;
        }

        return new VoiceTiming(
            speechSeconds / clips.Sum(clip => clip.CharacterCount),
            TimeSpan.FromSeconds(leadingSeconds / clips.Count),
            TimeSpan.FromSeconds(trailingSeconds / clips.Count));
    }
}

// Spec §4.5's runtime estimate, which §7 holds to within 10% of the audio produced. It adds what
// SegmentJoiner writes: each segment's speech, and at each join the pause it sets, or the quiet
// the clips already have where that is longer. Against full renders of a 3 000-word document it
// ran 1.3-1.7% long (Zira, both engines, 1x) and 3.7-3.8% long (David, both engines, 0.7x, 1.5x);
// of four Project Gutenberg books, each timed on its own SampleSegments, -2.7% to +2.3% (David 1x,
// Gavin 2026-11-12).
public static class DurationEstimate
{
    public const int SampleStretches = 4;
    public const int StretchCharacters = 500;

    // The paragraph segments the voice is timed on: the document's own text, in its own language,
    // rather than a fixed English sample a French voice would read at the wrong speed. Whole
    // segments from 20, 40, 60 and 80% of the way through, until each stretch has
    // StretchCharacters, and every paragraph of a document shorter than that. Never the opening
    // alone: a book's title page and contents list read at a rate its prose doesn't (David, 1x:
    // Dorian Gray's opening 90 ms a character against 67 ms for its prose, Frankenstein's 102
    // against 65), which put a 500-character opening sample 34-57% long (Gavin 2026-11-12). Nor
    // the last tenth, where a Project Gutenberg book has its licence. Empty with no paragraph at all.
    public static IReadOnlyList<SpeechSegment> SampleSegments(IEnumerable<SpeechSegment> segments)
    {
        List<SpeechSegment> paragraphs = segments.Where(segment => segment.Kind == BlockKind.Paragraph).ToList();
        long characters = paragraphs.Sum(segment => (long)segment.Text.Length);
        if (characters <= SampleStretches * StretchCharacters)
        {
            return paragraphs;
        }

        var sample = new List<SpeechSegment>();
        int index = 0;
        long passed = 0;
        for (int stretch = 1; stretch <= SampleStretches; stretch++)
        {
            long stretchStart = characters * stretch / (SampleStretches + 1);
            while (index < paragraphs.Count && passed < stretchStart)
            {
                passed += paragraphs[index].Text.Length;
                index++;
            }

            int taken = 0;
            while (index < paragraphs.Count && taken < StretchCharacters)
            {
                sample.Add(paragraphs[index]);
                taken += paragraphs[index].Text.Length;
                passed += paragraphs[index].Text.Length;
                index++;
            }
        }

        return sample;
    }

    public static TimeSpan Of(IReadOnlyList<SpeechSegment> segments, VoiceTiming timing)
    {
        if (segments.Count == 0)
        {
            return TimeSpan.Zero;
        }

        TimeSpan quietAtJoin = timing.TrailingQuiet + timing.LeadingQuiet;
        TimeSpan total = quietAtJoin;
        for (int index = 0; index < segments.Count; index++)
        {
            SpeechSegment segment = segments[index];

            // Headings are read at SpeechConverter.HeadingRate times the rate the timing was taken at.
            double rateFactor = segment.Kind == BlockKind.Heading ? 1 / SpeechConverter.HeadingRate : 1;
            total += TimeSpan.FromSeconds(segment.Text.Length * timing.SecondsPerCharacter * rateFactor);

            if (index > 0)
            {
                // SegmentJoiner matches a split paragraph to the voice's own sentence pause, which only
                // the clip shows; BetweenSentences is its fallback and a fair middle.
                TimeSpan target = segment.ContinuesParagraph
                    ? JoinPauses.BetweenSentences
                    : JoinPauses.Target(segments[index - 1], segment);
                total += target > quietAtJoin ? target : quietAtJoin;
            }
        }

        return total;
    }
}
