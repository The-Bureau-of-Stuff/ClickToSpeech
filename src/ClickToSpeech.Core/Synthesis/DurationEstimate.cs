using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;

namespace ClickToSpeech.Core.Synthesis;

// How fast one voice reads at one rate: seconds of speech per character of text, and the quiet
// the engine pads each clip with. Measure it at the rate being estimated for, not at 1x and
// scaled: speech shortens by more than the rate (measured over 3 000 words, David at 1.5x: a 1x
// measurement scaled by the rate overestimated by 6-7%, one taken at 1.5x by 3.7%).
public sealed record VoiceTiming(double SecondsPerCharacter, TimeSpan LeadingQuiet, TimeSpan TrailingQuiet)
{
    public static VoiceTiming Measure(MonoPcm clip, int characterCount)
    {
        int leading = JoinPauses.LeadingQuietSamples(clip.Samples);
        ReadOnlySpan<short> audio = JoinPauses.WithoutTrailingZeros(clip.Samples);
        int trailing = JoinPauses.TrailingQuietSamples(audio);
        int speech = Math.Max(0, audio.Length - leading - trailing);
        return new VoiceTiming(
            speech / (double)clip.SampleRate / characterCount,
            TimeSpan.FromSeconds(leading / (double)clip.SampleRate),
            TimeSpan.FromSeconds(Math.Min(trailing, audio.Length - leading) / (double)clip.SampleRate));
    }
}

// Spec §4.5's runtime estimate, which §7 holds to within 10% of the audio produced. It adds what
// SegmentJoiner writes: each segment's speech, and at each join the pause it sets, or the quiet
// the clips already have where that is longer. Against full renders of a 3 000-word document it
// ran 1.3-1.7% long (Zira, both engines, 1x) and 3.7-3.8% long (David, both engines, 0.7x, 1.5x).
public static class DurationEstimate
{
    public const int SampleCharacters = 500;

    // Whole paragraphs from the start of the document, until there are SampleCharacters: the
    // voice is timed reading the user's own text, in its own language, rather than a fixed
    // English sample a French voice would read at the wrong speed. Null with no paragraph at all.
    public static string? SampleText(IEnumerable<SpeechSegment> segments)
    {
        string sample = "";
        foreach (SpeechSegment segment in segments.Where(segment => segment.Kind == BlockKind.Paragraph))
        {
            sample = sample.Length == 0 ? segment.Text : $"{sample} {segment.Text}";
            if (sample.Length >= SampleCharacters)
            {
                break;
            }
        }

        return sample.Length > 0 ? sample : null;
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
