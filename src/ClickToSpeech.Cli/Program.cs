using System.Diagnostics;
using System.Text;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;

// The headless proving ground for the conversion pipeline (spec §6 M1). Prints where every segment
// starts in the output, so the joins can be found and listened to directly. --text prints the
// extracted text instead, as the app's preview will show it, so extraction can be checked alone.
string? inputPath = null;
string? outputPath = null;
string? voiceName = null;
bool listVoices = false;
bool printText = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--input" when i + 1 < args.Length:
            inputPath = args[++i];
            break;
        case "--output" when i + 1 < args.Length:
            outputPath = args[++i];
            break;
        case "--voice" when i + 1 < args.Length:
            voiceName = args[++i];
            break;
        case "--list-voices":
            listVoices = true;
            break;
        case "--text":
            printText = true;
            break;
    }
}

// A scanned PDF is read by OCR, about half a second a page.
var recognition = new Progress<RecognitionProgress>(progress =>
    Console.Error.Write($"\rRecognising text: {progress.PagesRead}/{progress.PagesToRead} scanned pages"));

if (printText && inputPath is not null)
{
    Console.OutputEncoding = Encoding.UTF8;
    try
    {
        foreach (DocumentBlock block in DocumentReader.ReadBlocks(inputPath, recognition))
        {
            Console.WriteLine(block.Kind == BlockKind.Heading ? $"# {block.Text}" : block.Text);
            Console.WriteLine();
        }
    }
    catch (Exception ex) when (DocumentReader.IsUnreadableDocument(ex))
    {
        Console.Error.WriteLine($"Extraction failed: {ex.Message}");
        return 1;
    }

    return 0;
}

using var engines = new SpeechEngines();
IReadOnlyList<Voice> voices = engines.ListVoices();

if (listVoices)
{
    foreach (Voice voice in voices)
    {
        Console.WriteLine($"{voice.Engine,-8} {voice.Language,-6} {voice.Name}");
    }

    return 0;
}

if (inputPath is null || outputPath is null)
{
    Console.Error.WriteLine("Usage: ClickToSpeech.Cli --input <document> --output <out.mp3|.m4a|.wav> [--voice <name>]");
    Console.Error.WriteLine("       ClickToSpeech.Cli --input <document> --text");
    Console.Error.WriteLine("       ClickToSpeech.Cli --list-voices");
    Console.Error.WriteLine();
    Console.Error.WriteLine("A document is .txt, .docx or .pdf. --text prints its extracted text, nothing more.");
    Console.Error.WriteLine("--voice matches the exact name from --list-voices; without it, the first voice listed.");
    return 1;
}

if (voices.Count == 0)
{
    Console.Error.WriteLine("No voices are installed or enabled in Windows.");
    return 1;
}

Voice? chosen = voiceName is null
    ? voices[0]
    : voices.FirstOrDefault(voice => voice.Name.Equals(voiceName, StringComparison.OrdinalIgnoreCase));
if (chosen is null)
{
    Console.Error.WriteLine($"No voice named '{voiceName}'. Run with --list-voices to see them.");
    return 1;
}

Console.Error.WriteLine($"Voice: {chosen.Name} ({chosen.Engine}, {chosen.Language})");
var stopwatch = Stopwatch.StartNew();
var progress = new Progress<ConversionProgress>(done =>
    Console.Error.Write($"\rSegment {done.SegmentsDone}/{done.SegmentCount}"));

// The format follows the output's extension; anything other than .m4a or .wav is MP3.
AudioFormat format = Path.GetExtension(outputPath).ToLowerInvariant() switch
{
    ".m4a" => AudioFormat.M4a,
    ".wav" => AudioFormat.Wav,
    _ => AudioFormat.Mp3,
};

IReadOnlyList<SegmentTiming> timings;
try
{
    IReadOnlyList<SpeechSegment> segments = Segmenter.Split(DocumentReader.ReadBlocks(inputPath, recognition));
    if (segments.Count == 0)
    {
        Console.Error.WriteLine($"'{Path.GetFileName(inputPath)}' has no text to read aloud.");
        return 1;
    }

    var output = new AudioOutput(
        segments,
        Path.GetFullPath(outputPath),
        new AudioTags(Path.GetFileNameWithoutExtension(inputPath), chosen.Name));
    ConvertedAudio converted = await SpeechConverter.ConvertAsync(
        output,
        new AudioEncoding(format),
        engines.ProviderFor(chosen),
        chosen,
        new VoiceSettings(),
        progress,
        CancellationToken.None);
    timings = converted.Timings;
}
catch (Exception ex) when (DocumentReader.IsUnreadableDocument(ex) || ex is InvalidOperationException)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine($"Conversion failed: {ex.Message}");
    return 1;
}

Console.Error.WriteLine();
Console.Error.WriteLine($"Wrote {outputPath} in {stopwatch.Elapsed.TotalSeconds:F1} s");

Console.WriteLine("start     added  kind       text");
foreach (SegmentTiming timing in timings)
{
    string text = timing.Segment.Text.Length > 70 ? timing.Segment.Text[..70] + "…" : timing.Segment.Text;
    string kind = timing.Segment.ContinuesParagraph ? "(cont.)" : timing.Segment.Kind.ToString();
    Console.WriteLine($"{timing.Start:mm\\:ss\\.f}  {timing.SilenceAdded.TotalSeconds,5:F2}  {kind,-9}  {text}");
}

return 0;
