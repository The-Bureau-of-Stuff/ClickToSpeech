using ClickToSpeech.App.State;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClickToSpeech.App.ViewModels;

// One row of the document list. Created at once with only the path, so the list shows the file
// while its text is still being read; MainViewModel fills in the text, or the reason there is none.
public partial class DocumentItem : ObservableObject
{
    public DocumentItem(string sourcePath)
    {
        SourcePath = sourcePath;
        FileName = Path.GetFileName(sourcePath);
        FileModifiedUtc = ReadModifiedUtc(sourcePath);
    }

    public string SourcePath { get; }

    public string FileName { get; }

    // The "Date modified" sort key; a cheap stat taken once, like ClickToSlideshow's SlideItem.
    public DateTimeOffset FileModifiedUtc { get; }

    public string FormatLabel => AppStrings.Get(Path.GetExtension(SourcePath).ToLowerInvariant() switch
    {
        ".pdf" => "DocumentFormatPdf",
        ".docx" => "DocumentFormatWord",
        _ => "DocumentFormatText",
    });

    // The preview pane shows these; the estimate and the voice preview read the segments.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    private IReadOnlyList<DocumentBlock> _blocks = [];

    public IReadOnlyList<SpeechSegment> Segments { get; private set; } = [];

    public int WordCount { get; private set; }

    public bool HasText => Blocks.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(StatusMessage))]
    private bool _isLoading = true;

    // The .resw key of why the document has no text. A key rather than the text, looked up only when
    // shown, so the view model's reads run under the unit-test host, where strings can't be loaded.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(StatusMessage))]
    private string? _errorMessageKey;

    public bool HasError => ErrorMessageKey is not null;

    // Set while a scan's pages are read by OCR, about half a second each, so a long scan shows how
    // far it has got rather than "Reading…" for minutes.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(StatusMessage))]
    private RecognitionProgress? _recognition;

    // Its read was stopped by its removal and never finished: an undo that puts it back reads it
    // again. Kept here, not in a list of the view model's, so it goes when the document does.
    public bool ReadWasStopped { get; set; }

    // A protected PDF that didn't open, taken off the list for good: an undo step recorded while it
    // was listed must not put it back.
    public bool WasLeftOut { get; set; }

    // Null until the current voice has been timed, and for a document with no text.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    private TimeSpan? _estimatedDuration;

    // Shown in place of the text in the preview pane while there is none to show.
    public string? StatusMessage =>
        IsLoading ? ReadingText : ErrorMessageKey is string key ? AppStrings.Get(key) : null;

    private string ReadingText => Recognition is RecognitionProgress recognition
        ? string.Format(AppStrings.Get("DocumentRecognizingFormat"), recognition.PagesRead, recognition.PagesToRead)
        : AppStrings.Get("DocumentReadingText");

    // The row's second line: words and minutes, or why there are none yet.
    public string DetailText =>
        IsLoading ? ReadingText
        : HasError ? AppStrings.Get("DocumentUnreadableText")
        : EstimatedDuration is TimeSpan duration
            ? string.Format(AppStrings.Get("DocumentWordsAndDurationFormat"), WordCount, EstimateText.Format(duration))
            : string.Format(AppStrings.Get("DocumentWordsFormat"), WordCount);

    // Mirrors the list's selection, which stays authoritative, so the row can draw its own
    // highlight: the tile's background covers the ListViewItem's (ClickToSlideshow's SlideItem).
    [ObservableProperty]
    private bool _isSelected;

    // A missing file gives a default date, but a malformed path (one typed on the command line)
    // throws, and that has to become this row's read error, not a failed launch.
    private static DateTimeOffset ReadModifiedUtc(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTimeOffset.MinValue;
        }
    }

    public void ApplyText(IReadOnlyList<DocumentBlock> blocks)
    {
        Segments = Segmenter.Split(blocks);

        // DocumentBlock's whitespace is already collapsed to single spaces.
        WordCount = blocks.Sum(block => block.Text.Split(' ').Length);
        Blocks = blocks;
        IsLoading = false;
    }

    public void ApplyError(string messageKey)
    {
        ErrorMessageKey = messageKey;
        IsLoading = false;
    }
}
