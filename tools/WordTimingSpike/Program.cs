using System.Speech.AudioFormat;
using System.Text;
using System.Text.RegularExpressions;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;
using Windows.Media.Core;
using OneCore = Windows.Media.SpeechSynthesis;
using Sapi = System.Speech.Synthesis;

// The Read aloud spike (docs/PROGRESS.md, "Spike: word timings from both engines"). Synthesises the
// paragraphs below through the app's own Ssml.ForText on every installed voice of both engines, to
// memory only, and reports what each engine says about word boundaries. Nothing is played.

string emoji = char.ConvertFromUtf32(0x1F44D);
string[] paragraphs =
[
    "Smith & Jones said \"the gap is < 4 mm\" and didn't argue. Dr. Brown's well-known reply cost $1,234.50 on 3 May.",
    $"Café owners {emoji} liked it; the U.S. team (e.g. 'the A-list') scored 7-3 at 10:45 p.m. Then it ended.",
    LongParagraph(),
];

// "--probe" runs short texts that isolate one character each, on Zira and Bdl only, with every cue.
bool probe = args.Contains("--probe");
if (probe)
{
    paragraphs =
    [
        "Cafe owners liked it.",
        "Café owners liked it.",
        $"Owners {emoji} liked it.",
        "Owners liked it.",
        "The 'A-list' team won.",
        "Tom & Jerry ran. Then Tom & Jerry hid.",
        "A naïve résumé, then more words.",
        "Café owners liked it; the U.S. team (e.g. 'the A-list') scored 7-3 at 10:45 p.m. Then it ended.",
        $"Owners liked it. Then {emoji} came. Then it ended.",
        $"Owners {emoji} liked it. Tom said 'the A-list' & 'the B-list' won. Then it ended.",
        $"Owners {emoji} liked it. Tom said the A-list won. Then it ended.",
        $"Tom & Jerry {emoji} ran. Then they hid.",
        $"Tom & Jerry ran. Then {emoji} they hid. And it ended.",
    ];
}

var oneCore = new OneCore.SpeechSynthesizer();
oneCore.Options.IncludeWordBoundaryMetadata = true;
oneCore.Options.IncludeSentenceBoundaryMetadata = true;
var sapi = new Sapi.SpeechSynthesizer();

// "--sapi-context" checks where SpeakProgress goes when the synthesiser is created under a
// SynchronizationContext, as the app's is (SpeechEngines is built on the UI thread), and the speaking
// happens on a pool thread, as SapiVoiceProvider's does.
if (args.Contains("--sapi-context"))
{
    var context = new RecordingContext();
    SynchronizationContext.SetSynchronizationContext(context);
    var underContext = new Sapi.SpeechSynthesizer();
    SynchronizationContext.SetSynchronizationContext(null);
    int raised = 0;
    underContext.SpeakProgress += (_, _) => Interlocked.Increment(ref raised);
    underContext.SelectVoice("Bdl");
    Task.Run(() =>
    {
        using var pcm = new MemoryStream();
        underContext.SetOutputToAudioStream(pcm, new SpeechAudioFormatInfo(22050, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
        underContext.SpeakSsml(Ssml.ForText(paragraphs[0], "en-US"));
        underContext.SetOutputToNull();
    }).Wait();
    Console.WriteLine($"After SpeakSsml returned: {raised} SpeakProgress raised, {context.Posted.Count} callbacks posted to the context");
    while (context.Posted.TryDequeue(out (SendOrPostCallback Callback, object? State) posted))
    {
        posted.Callback(posted.State);
    }

    Console.WriteLine($"After running the posted callbacks: {raised} SpeakProgress raised");
    return;
}

// "--sapi-formats" checks whether SAPI's AudioPosition follows the output rate or the voice's own.
if (args.Contains("--sapi-formats"))
{
    string text = LongParagraph();
    foreach (Sapi.InstalledVoice installed in sapi.GetInstalledVoices().Where(installed => installed.Enabled))
    {
        Sapi.VoiceInfo info = installed.VoiceInfo;
        string formats = string.Join(", ", info.SupportedAudioFormats.Select(format =>
            $"{format.SamplesPerSecond} Hz {format.BitsPerSample}-bit {format.ChannelCount}ch {format.EncodingFormat}"));
        // With no format given, SAPI writes the voice's own: the rate AudioPosition seems to assume.
        sapi.SelectVoice(info.Name);
        using (var native = new MemoryStream())
        {
            sapi.SetOutputToWaveStream(native);
            sapi.Speak("Hello.");
            sapi.SetOutputToNull();
            (_, _, short channels, short bits, int nativeRate) = WavPcm.ParseHeader(native.ToArray());
            Console.WriteLine($"{info.Name}: SupportedAudioFormats [{formats}]; wave stream with no format: {nativeRate} Hz {bits}-bit {channels}ch");
        }

        // A mark at the very end reports its AudioPosition on the same skewed scale as the words, so
        // the clip's real length over that position would undo the skew.
        string marked = Ssml.ForText(text, info.Culture.Name).Replace("</speak>", "<mark name='end'/></speak>");
        Clip markedClip = SpeakSapi(sapi, info.Name, marked, 1.0);
        double clipSeconds = markedClip.Pcm.Samples.Length / 22050.0;
        Console.WriteLine($"  end mark: {markedClip.Note.Trim()}; clip {clipSeconds:0.000}s");
        foreach (int sampleRate in new[] { 16000, 22050, 24000 })
        {
            Clip clip = SpeakSapi(sapi, info.Name, Ssml.ForText(text, info.Culture.Name), 1.0, sampleRate);
            (_, double speechEnd) = SpeechSpan(clip.Pcm);
            Cue last = clip.Cues[^1];
            Console.WriteLine(
                $"  output {sampleRate} Hz: speech ends {speechEnd:0.000}s, last word [{last.Text}] at {last.Start:0.000}s, " +
                $"ratio {last.Start / speechEnd:0.000}");
        }
    }

    return;
}

// "--pipeline" checks the app's own providers (the "Word timings through the pipeline" task): their
// words, mapped back to the text, against this spike's mapping of the raw cues on Zira and Bdl; and
// that the audio is unchanged by OneCore's word metadata and SAPI's end mark, on every voice.
if (args.Contains("--pipeline"))
{
    CheckPipeline(paragraphs, sapi);
    return;
}

var voices = new List<(Voice Voice, Func<string, double, Clip> Speak)>();
foreach (OneCore.VoiceInformation info in OneCore.SpeechSynthesizer.AllVoices)
{
    voices.Add((new Voice(VoiceEngine.OneCore, info.Id, info.DisplayName, info.Language),
        (ssml, rate) => SpeakOneCore(oneCore, info, ssml, rate)));
}

foreach (Sapi.InstalledVoice installed in sapi.GetInstalledVoices().Where(installed => installed.Enabled))
{
    Sapi.VoiceInfo info = installed.VoiceInfo;
    voices.Add((new Voice(VoiceEngine.Sapi5, info.Name, info.Name, info.Culture.Name),
        (ssml, rate) => SpeakSapi(sapi, info.Name, ssml, rate)));
}

Console.WriteLine("Voices found:");
foreach ((Voice voice, _) in voices)
{
    Console.WriteLine($"  {voice.Engine,-8} {voice.Name} ({voice.Language})");
}

Console.WriteLine($"Paragraph lengths: {string.Join(", ", paragraphs.Select(text => text.Length))} UTF-16 units");

foreach ((Voice voice, Func<string, double, Clip> speak) in voices)
{
    if (probe)
    {
        if (voice.Name is "Microsoft Zira" or "Bdl")
        {
            Console.WriteLine();
            Console.WriteLine($"==== probe {voice.Engine} {voice.Name} ====");
            for (int index = 0; index < paragraphs.Length; index++)
            {
                string ssml = Ssml.ForText(paragraphs[index], voice.Language);
                Report(index, paragraphs[index], ssml, 1.0, VoicePitch.Medium, speak(ssml, 1.0), detail: true);
            }
        }

        continue;
    }

    Console.WriteLine();
    Console.WriteLine($"==== {voice.Engine} {voice.Name} ====");
    var lastCueAt = new Dictionary<(int, double, VoicePitch), double>();
    foreach (VoicePitch pitch in new[] { VoicePitch.Medium, VoicePitch.High })
    {
        foreach (double rate in new[] { 1.0, 1.8 })
        {
            for (int index = 0; index < paragraphs.Length; index++)
            {
                string text = paragraphs[index];
                string ssml = Ssml.ForText(text, voice.Language, pitch);
                Clip clip;
                try
                {
                    clip = speak(ssml, rate);
                }
                catch (Exception exception)
                {
                    Console.WriteLine($"  p{index + 1} rate {rate} pitch {pitch}: FAILED {exception.GetType().Name}: {exception.Message}");
                    continue;
                }

                Report(index, text, ssml, rate, pitch, clip, detail: index < 2 && rate == 1.0 && pitch == VoicePitch.High);
                Cue? lastWord = clip.Cues.LastOrDefault(cue => cue.Kind == "word");
                if (lastWord is not null)
                {
                    lastCueAt[(index, rate, pitch)] = lastWord.Start;
                }
            }
        }
    }

    foreach (VoicePitch pitch in new[] { VoicePitch.Medium, VoicePitch.High })
    {
        for (int index = 0; index < paragraphs.Length; index++)
        {
            if (lastCueAt.TryGetValue((index, 1.0, pitch), out double normal)
                && lastCueAt.TryGetValue((index, 1.8, pitch), out double fast) && normal > 0)
            {
                Console.WriteLine($"  scaling p{index + 1} pitch {pitch}: last word cue 1.8x/1x = {fast / normal:0.000}");
            }
        }
    }
}

return;

void Report(int index, string text, string ssml, double rate, VoicePitch pitch, Clip clip, bool detail)
{
    int[] ssmlToPlain = MapSsmlToPlain(ssml, text);
    List<Cue> words = clip.Cues.Where(cue => cue.Kind == "word").ToList();
    double clipLength = clip.Pcm.Samples.Length / (double)clip.Pcm.SampleRate;
    (double speechStart, double speechEnd) = SpeechSpan(clip.Pcm);

    int asSsml = 0;
    int asPlain = 0;
    var covered = new bool[text.Length];
    foreach (Cue cue in words)
    {
        string viaSsml = SliceViaSsml(cue, ssml, text, ssmlToPlain);
        string direct = cue.Position >= 0 && cue.Position + cue.Length <= text.Length
            ? text.Substring(cue.Position, cue.Length) : "";
        if (cue.Text.Length > 0 && viaSsml == cue.Text)
        {
            asSsml++;
        }

        if (cue.Text.Length > 0 && direct == cue.Text)
        {
            asPlain++;
        }

        (int from, int to) = PlainRange(cue, ssmlToPlain);
        for (int at = from; at >= 0 && at < to && at < covered.Length; at++)
        {
            covered[at] = true;
        }
    }

    // The mapping the spike proposes for the pipeline, checked against the word the engine names.
    // OneCore: a UTF-16 index into the whole SSML string. SAPI: the SSML index where the enclosing
    // <s> element's text starts, plus an index into that text with its entities decoded.
    int landed = 0;
    foreach (Cue cue in words)
    {
        int plainStart = clip.IsSapi ? SapiPlainStart(cue.Position, ssml, ssmlToPlain) : ssmlToPlain.ElementAtOrDefault(cue.Position);
        string word = System.Net.WebUtility.HtmlDecode(clip.IsSapi ? cue.Text : SliceRaw(ssml, cue));
        if (plainStart >= 0 && word.Length > 0 && text.AsSpan(plainStart).StartsWith(word))
        {
            landed++;
        }
    }

    var uncovered = Regex.Matches(text, @"\S+")
        .Where(token => !Enumerable.Range(token.Index, token.Length).Any(at => covered[at]))
        .Select(token => token.Value)
        .ToList();
    bool monotonic = words.Zip(words.Skip(1)).All(pair => pair.Second.Start >= pair.First.Start);
    bool positionsMonotonic = words.Zip(words.Skip(1)).All(pair => pair.Second.Position >= pair.First.Position);
    string kinds = string.Join(" ", clip.Cues.GroupBy(cue => cue.Kind).Select(group => $"{group.Key}={group.Count()}"));
    int duplicates = words.GroupBy(cue => (cue.Position, cue.Length)).Count(group => group.Count() > 1);

    Console.WriteLine(
        $"  p{index + 1} rate {rate} pitch {pitch}: {kinds}; tokens {Regex.Matches(text, @"\S+").Count}; " +
        $"text matches as SSML offsets {asSsml}/{words.Count}, as plain offsets {asPlain}/{words.Count}; " +
        $"dup positions {duplicates}; proposed mapping lands on the word {landed}/{words.Count}");
    Console.WriteLine(
        $"      clip {clipLength:0.000}s speech {speechStart:0.000}-{speechEnd:0.000}s; " +
        $"first word {words.FirstOrDefault()?.Start:0.000}s last word {words.LastOrDefault()?.Start:0.000}s" +
        $"{(words.LastOrDefault()?.Duration is double last ? $"+{last:0.000}" : "")}; " +
        $"times monotonic {monotonic}, positions monotonic {positionsMonotonic}; " +
        $"uncovered: {(uncovered.Count == 0 ? "none" : string.Join(" | ", uncovered))}{clip.Note}");

    if (!detail)
    {
        return;
    }

    Console.WriteLine($"      SSML ({ssml.Length}): {ssml}");
    foreach (Cue cue in clip.Cues)
    {
        Console.WriteLine(
            $"      {cue.Kind,-8} t={cue.Start,7:0.000}{(cue.Duration is double d ? $" d={d:0.000}" : ""),-9} " +
            $"pos={cue.Position,4} len={cue.Length,3} text=[{cue.Text}] ssml=[{SliceRaw(ssml, cue)}] " +
            $"plain=[{SliceViaSsml(cue, ssml, text, ssmlToPlain)}]");
    }
}

static void CheckPipeline(string[] paragraphs, Sapi.SpeechSynthesizer sapi)
{
    using var oneCoreProvider = new OneCoreVoiceProvider();
    using var sapiProvider = new SapiVoiceProvider();
    var plainOneCore = new OneCore.SpeechSynthesizer();
    var withCues = new OneCore.SpeechSynthesizer();
    withCues.Options.IncludeWordBoundaryMetadata = true;

    Console.WriteLine("== Audio unchanged: provider clip against the same SSML without metadata or end mark ==");
    foreach (Voice voice in oneCoreProvider.ListVoices())
    {
        OneCore.VoiceInformation info = OneCore.SpeechSynthesizer.AllVoices.First(candidate => candidate.Id == voice.Id);
        string ssml = Ssml.ForText(paragraphs[0], voice.Language, VoicePitch.High);
        short[] provided = oneCoreProvider.SynthesizeSsmlAsync(voice, ssml, 1.0, CancellationToken.None).Result.Audio.Samples;
        CompareAudio(voice, provided, SpeakOneCore(plainOneCore, info, ssml, 1.0).Pcm.Samples);
    }

    foreach (Voice voice in sapiProvider.ListVoices())
    {
        foreach (double rate in new[] { 1.0, 1.8 })
        {
            string ssml = Ssml.ForText(paragraphs[0], voice.Language, VoicePitch.High);
            short[] provided = sapiProvider.SynthesizeSsmlAsync(voice, ssml, rate, CancellationToken.None).Result.Audio.Samples;
            CompareAudio(voice, provided, SpeakSapi(sapi, voice.Id, ssml, rate).Pcm.Samples);
        }
    }

    Console.WriteLine();
    Console.WriteLine("== Words through the providers ==");
    var checks = new List<(IVoiceProvider Provider, Voice Voice, Func<string, double, Clip> Raw)>();
    foreach (Voice voice in oneCoreProvider.ListVoices().Where(voice => voice.Name.Contains("Zira")))
    {
        OneCore.VoiceInformation info = OneCore.SpeechSynthesizer.AllVoices.First(candidate => candidate.Id == voice.Id);
        checks.Add((oneCoreProvider, voice, (ssml, rate) => SpeakOneCore(withCues, info, ssml, rate)));
    }

    foreach (Voice voice in sapiProvider.ListVoices().Where(voice => voice.Name is "Bdl" or "Microsoft Zira Desktop"))
    {
        checks.Add((sapiProvider, voice, (ssml, rate) => SpeakSapi(sapi, voice.Id, ssml, rate)));
    }

    foreach ((IVoiceProvider provider, Voice voice, Func<string, double, Clip> raw) in checks)
    {
        foreach (VoicePitch pitch in new[] { VoicePitch.Medium, VoicePitch.High })
        {
            foreach (double rate in new[] { 1.0, 1.8 })
            {
                for (int index = 0; index < paragraphs.Length; index++)
                {
                    string text = paragraphs[index];
                    string ssml = Ssml.ForText(text, voice.Language, pitch);
                    SpokenClip clip = provider.SynthesizeSsmlAsync(voice, ssml, rate, CancellationToken.None).Result;
                    IReadOnlyList<WordTiming> words = Ssml.WordsInText(clip.Words, text);

                    // The spike's own mapping of the raw cues, written before the providers' and kept apart.
                    Clip rawClip = raw(ssml, rate);
                    int[] ssmlToPlain = MapSsmlToPlain(ssml, text);
                    List<int> expectedStarts = rawClip.Cues.Where(cue => cue.Kind == "word")
                        .Select(cue => rawClip.IsSapi ? SapiPlainStart(cue.Position, ssml, ssmlToPlain) : ssmlToPlain.ElementAtOrDefault(cue.Position))
                        .Where(start => start >= 0)
                        .Distinct()
                        .ToList();
                    List<int> starts = words.Select(word => word.TextStart).ToList();
                    int agree = starts.Intersect(expectedStarts).Count();
                    bool onSpace = words.Any(word => char.IsWhiteSpace(text[word.TextStart]));
                    double clipSeconds = clip.Audio.Samples.Length / (double)clip.Audio.SampleRate;
                    (_, double speechEnd) = SpeechSpan(clip.Audio);
                    double lastWord = words.Count == 0 ? 0 : words[^1].Sample / (double)clip.Audio.SampleRate;
                    bool timesRise = words.Zip(words.Skip(1)).All(pair => pair.Second.Sample >= pair.First.Sample);
                    Console.WriteLine(
                        $"{voice.Engine} {voice.Name} p{index + 1} rate {rate} pitch {pitch}: {words.Count} words, " +
                        $"starts agreeing with the spike's mapping {agree}/{expectedStarts.Count} (provider has {starts.Count}), " +
                        $"any on a space {onSpace}, times rise {timesRise}; last word {lastWord:0.000}s, " +
                        $"speech ends {speechEnd:0.000}s of {clipSeconds:0.000}s");
                    if (index < 2 && rate == 1.0 && pitch == VoicePitch.High)
                    {
                        Console.WriteLine("    " + string.Join(" | ", words.Select(word =>
                            $"{word.Sample / (double)clip.Audio.SampleRate:0.00}s [{text.Substring(word.TextStart, word.TextLength)}]")));
                    }
                }
            }
        }
    }
}

static void CompareAudio(Voice voice, short[] provided, short[] plain)
{
    int firstDifference = Enumerable.Range(0, Math.Min(provided.Length, plain.Length))
        .FirstOrDefault(index => provided[index] != plain[index], -1);
    bool sameWithoutTrailingZeros = JoinPauses.WithoutTrailingZeros(provided).SequenceEqual(JoinPauses.WithoutTrailingZeros(plain));
    Console.WriteLine(
        $"  {voice.Engine} {voice.Name}: identical {provided.AsSpan().SequenceEqual(plain)}; " +
        $"identical once exact-zero padding is dropped (what saving keeps) {sameWithoutTrailingZeros}; " +
        $"lengths {provided.Length} and {plain.Length}; first differing sample {firstDifference}");
}

static int SapiPlainStart(int position, string ssml, int[] ssmlToPlain)
{
    int sentenceText = ssml.LastIndexOf("<s>", Math.Min(position, ssml.Length - 1), StringComparison.Ordinal) + "<s>".Length;
    return sentenceText < "<s>".Length || ssmlToPlain[sentenceText] < 0 ? -1 : ssmlToPlain[sentenceText] + (position - sentenceText);
}

static string SliceRaw(string source, Cue cue) =>
    cue.Position >= 0 && cue.Position + cue.Length <= source.Length ? source.Substring(cue.Position, cue.Length) : "<out of range>";

static (int From, int To) PlainRange(Cue cue, int[] ssmlToPlain)
{
    if (cue.Position < 0 || cue.Position + cue.Length > ssmlToPlain.Length - 1 || cue.Length <= 0)
    {
        return (-1, -1);
    }

    int from = ssmlToPlain[cue.Position];
    int last = ssmlToPlain[cue.Position + cue.Length - 1];
    return from < 0 || last < 0 ? (-1, -1) : (from, last + 1);
}

static string SliceViaSsml(Cue cue, string ssml, string text, int[] ssmlToPlain)
{
    (int from, int to) = PlainRange(cue, ssmlToPlain);
    return from < 0 ? "<unmapped>" : text[from..to];
}

// For each UTF-16 index into the SSML, the index of the plain-text character it encodes, or -1 for
// markup. An entity maps every one of its characters to the one character it stands for. The
// whitespace Segmenter.SplitSentences drops between sentences has no SSML character at all.
static int[] MapSsmlToPlain(string ssml, string text)
{
    var map = new int[ssml.Length + 1];
    Array.Fill(map, -1);
    int plain = 0;
    int at = 0;
    while (at < ssml.Length)
    {
        if (ssml[at] == '<')
        {
            at = ssml.IndexOf('>', at) + 1;
            continue;
        }

        int width = 1;
        char decoded = ssml[at];
        if (decoded == '&')
        {
            int end = ssml.IndexOf(';', at);
            width = end - at + 1;
            decoded = ssml.Substring(at, width) switch
            {
                "&amp;" => '&',
                "&lt;" => '<',
                "&gt;" => '>',
                "&quot;" => '"',
                "&apos;" => '\'',
                string other => throw new InvalidDataException(other),
            };
        }

        while (plain < text.Length && text[plain] != decoded && char.IsWhiteSpace(text[plain]))
        {
            plain++;
        }

        if (plain >= text.Length || text[plain] != decoded)
        {
            // Only the speak element's xml:lang and other attribute text can land here, and tags are skipped.
            throw new InvalidDataException($"SSML character {at} '{decoded}' doesn't follow the text at {plain}");
        }

        for (int offset = 0; offset < width; offset++)
        {
            map[at + offset] = plain;
        }

        plain++;
        at += width;
    }

    return map;
}

static (double Start, double End) SpeechSpan(MonoPcm pcm)
{
    const int Threshold = 300;
    int first = Array.FindIndex(pcm.Samples, sample => Math.Abs((int)sample) > Threshold);
    int last = Array.FindLastIndex(pcm.Samples, sample => Math.Abs((int)sample) > Threshold);
    return (Math.Max(first, 0) / (double)pcm.SampleRate, Math.Max(last, 0) / (double)pcm.SampleRate);
}

static Clip SpeakOneCore(OneCore.SpeechSynthesizer synthesizer, OneCore.VoiceInformation voice, string ssml, double rate)
{
    synthesizer.Voice = voice;
    synthesizer.Options.SpeakingRate = rate;
    using OneCore.SpeechSynthesisStream stream = synthesizer.SynthesizeSsmlToStreamAsync(ssml).AsTask().Result;
    using var wav = new MemoryStream();
    stream.AsStreamForRead().CopyTo(wav);

    var cues = new List<Cue>();
    var tracks = new StringBuilder();
    foreach (TimedMetadataTrack track in stream.TimedMetadataTracks)
    {
        tracks.Append($" [track id={track.Id} label={track.Label} kind={track.TimedMetadataKind} cues={track.Cues.Count}]");
        string kind = track.Id switch
        {
            "SpeechWord" => "word",
            "SpeechSentence" => "sentence",
            string other => other,
        };
        foreach (IMediaCue mediaCue in track.Cues)
        {
            if (mediaCue is SpeechCue cue)
            {
                int start = cue.StartPositionInInput ?? -1;
                int end = cue.EndPositionInInput ?? -1;
                cues.Add(new Cue(kind, cue.StartTime.TotalSeconds, cue.Duration.TotalSeconds, start, end - start + 1, cue.Text ?? ""));
            }
            else
            {
                cues.Add(new Cue(mediaCue.GetType().Name, mediaCue.StartTime.TotalSeconds, mediaCue.Duration.TotalSeconds, -1, 0, ""));
            }
        }
    }

    return new Clip(MonoPcm.FromWav(wav.ToArray()), cues.OrderBy(cue => cue.Start).ThenBy(cue => cue.Kind).ToList(),
        Environment.NewLine + "      tracks:" + tracks);
}

// The same calls as SapiVoiceProvider, with the progress events recorded. In a console app the
// events are posted to the thread pool, so they are recorded in arrival order and the run waits
// for SpeakCompleted before reading them.
static Clip SpeakSapi(Sapi.SpeechSynthesizer synthesizer, string voiceName, string ssml, double rate, int sampleRate = 22050)
{
    synthesizer.SelectVoice(voiceName);
    synthesizer.Rate = Math.Clamp((int)Math.Round(Math.Log(rate) / (Math.Log(3) / 10)), -10, 10);

    var cues = new List<Cue>();
    var completed = new ManualResetEventSlim();
    int phonemes = 0;
    int visemes = 0;
    var others = new List<string>();
    EventHandler<Sapi.SpeakProgressEventArgs> onProgress = (_, e) =>
    {
        lock (cues)
        {
            cues.Add(new Cue("word", e.AudioPosition.TotalSeconds, null, e.CharacterPosition, e.CharacterCount, e.Text ?? ""));
        }
    };
    EventHandler<Sapi.BookmarkReachedEventArgs> onBookmark = (_, e) => others.Add($"bookmark {e.Bookmark} at {e.AudioPosition.TotalSeconds:0.000}s");
    EventHandler<Sapi.PhonemeReachedEventArgs> onPhoneme = (_, _) => Interlocked.Increment(ref phonemes);
    EventHandler<Sapi.VisemeReachedEventArgs> onViseme = (_, _) => Interlocked.Increment(ref visemes);
    EventHandler<Sapi.VoiceChangeEventArgs> onVoice = (_, e) => others.Add($"voice change {e.Voice.Name}");
    EventHandler<Sapi.SpeakCompletedEventArgs> onCompleted = (_, _) => completed.Set();
    synthesizer.SpeakProgress += onProgress;
    synthesizer.BookmarkReached += onBookmark;
    synthesizer.PhonemeReached += onPhoneme;
    synthesizer.VisemeReached += onViseme;
    synthesizer.VoiceChange += onVoice;
    synthesizer.SpeakCompleted += onCompleted;

    using var pcm = new MemoryStream();
    synthesizer.SetOutputToAudioStream(pcm, new SpeechAudioFormatInfo(sampleRate, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
    try
    {
        synthesizer.SpeakSsml(ssml);
    }
    finally
    {
        synthesizer.SetOutputToNull();
    }

    bool sawCompleted = completed.Wait(TimeSpan.FromSeconds(5));
    synthesizer.SpeakProgress -= onProgress;
    synthesizer.BookmarkReached -= onBookmark;
    synthesizer.PhonemeReached -= onPhoneme;
    synthesizer.VisemeReached -= onViseme;
    synthesizer.VoiceChange -= onVoice;
    synthesizer.SpeakCompleted -= onCompleted;

    bool arrivedInOrder = cues.Zip(cues.Skip(1)).All(pair => pair.Second.Start >= pair.First.Start);
    return new Clip(MonoPcm.FromRawBytes(sampleRate, pcm.ToArray()), cues,
        $"{Environment.NewLine}      SAPI rate {synthesizer.Rate}; SpeakCompleted seen {sawCompleted}; " +
        $"progress arrived in time order {arrivedInOrder}; phonemes {phonemes} visemes {visemes}" +
        (others.Count > 0 ? $"; {string.Join(", ", others.Distinct())}" : ""), IsSapi: true);
}

static string LongParagraph()
{
    const string Sentence1 = "The committee met on a grey Tuesday morning to review the long-term plan for the river path, " +
        "which had been closed since the spring floods washed away two of its bridges.";
    const string Sentence2 = "Mrs. Patel opened by reading the engineer's report aloud, page by page, " +
        "so that nobody could later claim they had not heard what it said about the costs.";
    const string Sentence3 = "The cheapest repair would take nine months & cost about 40,000 pounds; " +
        "the dearest would take two years but would raise the deck above the level of any flood on record.";
    const string Sentence4 = "Several members asked whether the path could reopen in stages, " +
        "starting with the stretch nearest the town, while the far bridge was rebuilt.";
    const string Sentence5 = "Nobody disagreed that the decision mattered more than its cost, " +
        "since the path was the only safe way for children to walk to the school on the hill.";
    var text = new StringBuilder();
    string[] sentences = [Sentence1, Sentence2, Sentence3, Sentence4, Sentence5];
    while (text.Length < 1600)
    {
        foreach (string sentence in sentences)
        {
            text.Append(text.Length == 0 ? "" : " ").Append(sentence);
        }
    }

    return text.ToString();
}

record Cue(string Kind, double Start, double? Duration, int Position, int Length, string Text);

record Clip(MonoPcm Pcm, List<Cue> Cues, string Note, bool IsSapi = false);

// Stands in for the UI thread's context: holds every posted callback until the check runs them.
sealed class RecordingContext : SynchronizationContext
{
    public System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback, object?)> Posted { get; } = new();

    public override void Post(SendOrPostCallback d, object? state) => Posted.Enqueue((d, state));
}
