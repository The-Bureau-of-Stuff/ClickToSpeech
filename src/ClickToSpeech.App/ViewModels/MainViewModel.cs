using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.Playback;
using ClickToSpeech.App.State;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Synthesis;
using ClickToSpeech.Core.Voices;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;

namespace ClickToSpeech.App.ViewModels;

// The document list, the voice panel and the estimate. The list operations and their undo are
// ported from ClickToSlideshow's MainViewModel, slides become documents.
public partial class MainViewModel : ObservableObject
{
    // A 568-page scan takes about 3 s to read and holds its memory while it does.
    private const int MaxConcurrentReads = 2;

    // How long the rate slider has to rest before the voice is timed again at the new rate. Each
    // timing is one short synthesis, but a drag passes through every step on the way.
    private static readonly TimeSpan EstimateDebounce = TimeSpan.FromMilliseconds(250);

    private readonly DispatcherQueue _dispatcherQueue;
    private readonly SpeechEngines _engines;
    private readonly UndoStack<Action> _undoStack = new(capacity: 20);
    private readonly SemaphoreSlim _readSemaphore = new(MaxConcurrentReads);

    // Each read in progress, so removing its document or closing the window stops it: a long scan's
    // OCR would otherwise run on for minutes after the user had let the document go.
    private readonly Dictionary<DocumentItem, CancellationTokenSource> _reads = [];

    // One timing per voice, rate and document, kept for the session: the rate slider returns to values
    // it has had, and each timing costs a few syntheses. Per document because books read at different
    // speeds, and one timed on another document's text was off by up to 34% (Gavin 2026-11-12). Keyed
    // on the document's segments, so a document read again is timed again. Kept as tasks so a refresh
    // that comes while one is running waits for it rather than starting another.
    private readonly Dictionary<(VoiceEngine Engine, string Id, double Rate, IReadOnlyList<SpeechSegment> Segments),
        Task<VoiceTiming>> _timings = [];

    // See ClickToSlideshow's MainViewModel: set around every Documents change this class makes and
    // records its own undo for, so only the list's own drag-reorder is recorded by
    // OnDocumentsCollectionChanged.
    private bool _suppressCollectionTracking;

    // A document the list removed itself, waiting for the Add that completes a drag (see
    // OnDocumentsCollectionChanged).
    private (DocumentItem Item, int Index)? _dragRemoval;

    // Set when the window closes, which disposes the engines under any timing or preview still
    // running; their failures after that are the close, not an error to log or show.
    private bool _isShutDown;

    private int _estimateGeneration;
    private DispatcherQueueTimer? _estimateDebounceTimer;

    // Read aloud. Each Play, next and previous is a new SpeechPlayback, which keeps no position of
    // its own to move; _playbackStream is the stream the player is on, which says what is heard.
    private readonly Func<IPlaybackPlayer> _createPlayer;
    private IPlaybackPlayer? _player;
    private SpeechPlayback? _playback;
    private PlaybackStream? _playbackStream;
    private CancellationTokenSource? _playbackCancellation;

    // The documents handed to _playback, in list order from the one Play started on: a
    // PlaybackParagraph's Document indexes this. Grows as later documents finish being read.
    private readonly List<DocumentItem> _playingDocuments = [];

    // The paragraph TimeRemaining was last worked out from: it is shown to the minute, so once per
    // paragraph is enough. The timings it uses are the ones the estimates last applied.
    private PlaybackParagraph? _remainingFrom;
    private Dictionary<DocumentItem, VoiceTiming> _appliedTimings = [];

    // For the close prompt (spec §0.3): every change to the list bumps _changeVersion, and a save
    // that writes every file records the version it saved. Ported from ClickTo: PDF.
    private int _changeVersion;
    private int _savedVersion;

    private readonly Func<Voice, IVoiceProvider> _providerFor;

    // Asks for a PDF's password: the file name in, null when declined. With none, a protected PDF is
    // skipped as no password given.
    private readonly Func<string, Task<string?>>? _askPassword;

    // One prompt at a time, each naming its own PDF. Held from before the prompt until it is answered.
    private readonly SemaphoreSlim _promptTurn = new(1);

    public MainViewModel(
        DispatcherQueue dispatcherQueue, SpeechEngines engines, Func<string, Task<string?>>? askPassword = null)
        : this(
            dispatcherQueue,
            engines,
            voice => engines.ProviderFor(voice),
            () => new MediaPlaybackPlayer(dispatcherQueue),
            askPassword)
    {
    }

    // The tests' way in: fake voices, and a player that needs no speakers.
    internal MainViewModel(
        DispatcherQueue dispatcherQueue,
        SpeechEngines engines,
        Func<Voice, IVoiceProvider> providerFor,
        Func<IPlaybackPlayer> createPlayer,
        Func<string, Task<string?>>? askPassword = null)
    {
        _dispatcherQueue = dispatcherQueue;
        _engines = engines;
        _providerFor = providerFor;
        _createPlayer = createPlayer;
        _askPassword = askPassword;
        Documents.CollectionChanged += OnDocumentsCollectionChanged;
    }

    public ObservableCollection<DocumentItem> Documents { get; } = [];

    [ObservableProperty]
    private IReadOnlyList<VoiceOption> _voices = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    private DocumentItem? _selectedDocument;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    private VoiceOption? _selectedVoice;

    partial void OnSelectedVoiceChanged(VoiceOption? value)
    {
        ChangePlayingVoice();
        _ = RefreshEstimatesAsync();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateText))]
    private double _rate = 1.0;

    partial void OnRateChanged(double value)
    {
        ChangePlayingVoice();
        ScheduleEstimateRefresh();
    }

    public string RateText => string.Format(AppStrings.Get("RateValueFormat"), Rate);

    // The pitch slider's position, -2 to 2; Pitch is the SSML step it stands for.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PitchText))]
    private double _pitchStep;

    partial void OnPitchStepChanged(double value) => ChangePlayingVoice();

    public VoicePitch Pitch
    {
        get => (VoicePitch)((int)Math.Round(PitchStep) + (int)VoicePitch.Medium);
        set => PitchStep = (int)value - (int)VoicePitch.Medium;
    }

    public string PitchText => AppStrings.Get($"Pitch{Pitch}Text");

    [ObservableProperty]
    private bool _showEmptyState = true;

    [ObservableProperty]
    private bool _hasNoVoices;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    private bool _isEstimating;

    // Set from Play until Stop or the end, paused included.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    [NotifyPropertyChangedFor(nameof(PlayButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(PlayButtonToolTip))]
    private bool _isPlaying;

    // Set by Pause before the first stream or between two streams too: PlayNextStreamAsync holds it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayButtonText))]
    [NotifyPropertyChangedFor(nameof(PlayButtonGlyph))]
    [NotifyPropertyChangedFor(nameof(PlayButtonToolTip))]
    private bool _isPaused;

    // Playing and not paused: the Play button is Pause then.
    private bool IsSounding => IsPlaying && !IsPaused;

    public string PlayButtonText => AppStrings.Get(IsSounding ? "PauseText" : "PlayText");

    // The tooltip names the Space key (Gavin 2026-10-29).
    public string PlayButtonToolTip => AppStrings.Get(IsSounding ? "PauseToolTip" : "PlayToolTip");

    // Segoe Fluent Icons: Pause while it sounds, Play otherwise.
    public string PlayButtonGlyph => IsSounding ? "\uE769" : "\uE768";

    // Off while saving: the save speaks through the same engine, whose calls are serialised (spec §4.4),
    // so each would stall the other.
    public bool CanPlay => !IsSaving && (IsPlaying || (SelectedVoice is not null && DocumentToPlay() is not null));

    // What is left to play, from the paragraph heard to the end of the last document queued; null when
    // nothing plays or the voice isn't timed yet.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeRemainingText))]
    private TimeSpan? _timeRemaining;

    public string TimeRemainingText => TimeRemaining is TimeSpan remaining
        ? string.Format(AppStrings.Get("TimeRemainingFormat"), EstimateText.Format(remaining))
        : "";

    // What the text pane lights: set from Play, kept while paused, null after Stop or the end.
    [ObservableProperty]
    private HeardText? _heard;

    // A voice failed while playing; the window puts it in the message bar's error row. Raised as soon
    // as it fails, while the audio already made plays on to its end.
    public event EventHandler<Voice>? PlaybackVoiceFailed;

    // The message bar's skipped row; empty closes it. Each report is a new list, so the same skips
    // reported again still raise a change and reopen a row the user has closed.
    [ObservableProperty]
    private IReadOnlyList<SkippedItem> _skippedItems = [];

    // Set once this session a document of a supported type couldn't be read, a protected PDF was left
    // out, or a voice failed while playing, and kept even after the document is removed. A skipped
    // unsupported file doesn't count (Gavin 2026-10-31: rejecting it is not an error), nor does one
    // skipped as already added.
    private bool _hadProblems;

    // The documents' folder, which leads the window title.
    [ObservableProperty]
    private string? _folderPath;

    [ObservableProperty]
    private SortOrder _currentSortOrder = SortOrder.NameNatural;

    // The options panel (spec §4.5).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseQuality))]
    private AudioFormat _outputFormat;

    [ObservableProperty]
    private AudioQuality _quality;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseNaming))]
    private OutputGrouping _grouping;

    [ObservableProperty]
    private OutputLocation _location;

    [ObservableProperty]
    private FileNaming _naming;

    // WAV is the lossless preset, so it has no bitrate to choose.
    public bool CanChooseQuality => CanEdit && OutputFormat != AudioFormat.Wav;

    public bool CanChooseNaming => CanEdit && Grouping == OutputGrouping.FilePerDocument;

    public AudioEncoding Encoding => new(OutputFormat, Quality);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanPlay))]
    [NotifyPropertyChangedFor(nameof(CanChooseQuality))]
    [NotifyPropertyChangedFor(nameof(CanChooseNaming))]
    private bool _isSaving;

    // Editing is locked for the whole of a save in every ClickTo app (Gavin 2026-11-04): the list,
    // Undo, the voice and the options. Scrolling and choosing the document shown stay usable.
    public bool CanEdit => !IsSaving;

    // The progress row: the share of segments done, and spec §4.5's "12 min of 47 min".
    [ObservableProperty]
    private double _saveProgress;

    [ObservableProperty]
    private string? _saveProgressText;

    // A document still being read can't be judged yet, so Save waits for every read to finish.
    public bool CanSave =>
        !IsSaving
        && SelectedVoice is not null
        && Documents.Any(item => item.HasText)
        && !Documents.Any(item => item.IsLoading);

    public bool HasUnsavedChanges => Documents.Any(item => item.HasText) && _changeVersion != _savedVersion;

    // Whether this session let the user down, which holds back the rating prompt (Bureau.Common
    // RatingPrompt). See _hadProblems for what counts.
    public bool HadProblemsThisSession() => _hadProblems;

    // Enumerating both engines took 300 ms at M0, so it runs off the UI thread, after the window
    // is up. rememberedVoiceKey is VoiceKeys' form; without it, or once that voice is uninstalled,
    // Windows' own default voice is chosen.
    public async Task LoadVoicesAsync(string? rememberedVoiceKey)
    {
        (IReadOnlyList<Voice> voices, Voice? windowsDefault) = await Task.Run(
            () => (_engines.ListVoices(), OneCoreVoiceProvider.DefaultVoice()));

        Voices = voices.Select(voice => new VoiceOption(voice)).ToList();
        HasNoVoices = Voices.Count == 0;
        SelectedVoice =
            Voices.FirstOrDefault(option => VoiceKeys.For(option.Voice) == rememberedVoiceKey)
            ?? Voices.FirstOrDefault(option => option.Voice == windowsDefault)
            ?? Voices.FirstOrDefault();
    }

    // The launch selection, from the shell extension or from paths typed on the command line. Not
    // expanded here: the shell extension has already opened any folder, and expanding off the UI
    // thread would show the empty state for a moment first.
    public Task LoadFilesAsync(IReadOnlyList<string> filePaths, IReadOnlyList<string> skippedNames)
    {
        FolderPath = filePaths.Count > 0 ? Path.GetDirectoryName(filePaths[0]) : null;
        List<string> supported = filePaths
            .Where(DocumentSelection.IsSupported)
            .OrderBy(path => Path.GetFileName(path), NaturalSortComparer.Instance)
            .ToList();
        List<SkippedItem> skipped = CantBeRead(
            [.. skippedNames, .. filePaths.Where(path => !DocumentSelection.IsSupported(path)).Select(path => Path.GetFileName(path))]);

        List<DocumentItem> added = AppendNew(supported, skipped);
        SkippedItems = skipped;
        _undoStack.Clear();

        // Initial order is always natural; a remembered other choice is applied on top, which
        // needs only the file dates, not the text.
        if (CurrentSortOrder != SortOrder.NameNatural)
        {
            ApplySort(CurrentSortOrder);
            _undoStack.Clear();
        }

        RefreshListState();
        SelectedDocument = Documents.FirstOrDefault();
        return ReadAllAsync(added);
    }

    // From the +, the empty state's button and a drop: appended after what is already there, as one
    // undo step. Paths may be folders (DocumentSelection.Expand); skippedNames are dropped items that
    // have no path on disk.
    public async Task AddFilesAsync(IReadOnlyList<string> paths, IReadOnlyList<string> skippedNames)
    {
        if (!CanEdit)
        {
            return;
        }

        DocumentSelection selection = await Task.Run(() => DocumentSelection.Expand(paths));
        List<SkippedItem> skipped = CantBeRead([.. skippedNames, .. selection.SkippedNames]);
        List<DocumentItem> added = AppendNew(selection.FilePaths, skipped);
        SkippedItems = skipped;

        // A dropped document with no path on disk (a .docx inside a zip) is a document that couldn't be
        // read, not a file of a type the app rejects.
        _hadProblems |= skippedNames.Any(DocumentSelection.IsSupported);
        if (added.Count == 0)
        {
            return;
        }

        FolderPath ??= Path.GetDirectoryName(added[0].SourcePath);
        RefreshListState();

        // Still being read, so playback waits for them rather than ending first.
        QueueReadyDocuments();
        SelectedDocument ??= added[0];

        _undoStack.Push(() =>
        {
            _suppressCollectionTracking = true;
            foreach (DocumentItem item in added)
            {
                Documents.Remove(item);
            }
            _suppressCollectionTracking = false;
            StopReading(added);
            ShowADocumentIfNoneShown();
            RefreshListState();
        });

        await ReadAllAsync(added);
    }

    // Appended under _suppressCollectionTracking: each caller decides what the append means for undo.
    // A path already listed, or repeated within paths, goes to skipped instead. Compared ignoring
    // case, as Windows does.
    private List<DocumentItem> AppendNew(IEnumerable<string> paths, List<SkippedItem> skipped)
    {
        var listed = new HashSet<string>(Documents.Select(item => item.SourcePath), StringComparer.OrdinalIgnoreCase);
        var added = new List<DocumentItem>();
        _suppressCollectionTracking = true;
        foreach (string path in paths)
        {
            if (!listed.Add(path))
            {
                skipped.Add(new SkippedItem(Path.GetFileName(path), SkipReason.AlreadyAdded));
                continue;
            }

            var item = new DocumentItem(path);
            Documents.Add(item);
            added.Add(item);
        }
        _suppressCollectionTracking = false;
        return added;
    }

    private static List<SkippedItem> CantBeRead(IEnumerable<string> names) =>
        names.Select(name => new SkippedItem(name, SkipReason.CantBeRead)).ToList();

    private Task ReadAllAsync(IEnumerable<DocumentItem> items) => Task.WhenAll(items.Select(ReadAsync));

    private async Task ReadAsync(DocumentItem item)
    {
        using var cancellation = new CancellationTokenSource();
        _reads[item] = cancellation;
        bool stopped = false;
        SkipReason? leftOut = null;
        try
        {
            leftOut = await ReadOrAskPasswordAsync(item, cancellation.Token);
        }
        catch (Exception) when (cancellation.IsCancellationRequested)
        {
            stopped = true;
        }
        finally
        {
            _reads.Remove(item);
        }

        if (stopped)
        {
            // An undo can put the document back before its stopped read has finished; it is read
            // again from the start. Closing the window stops every read with its document still
            // listed, and that one must stay stopped.
            if (_isShutDown)
            {
                return;
            }

            if (Documents.Contains(item))
            {
                await ReadAsync(item);
            }
            else
            {
                item.ReadWasStopped = true;
            }

            return;
        }

        if (leftOut is SkipReason reason)
        {
            LeaveOut(item, reason);
        }

        _hadProblems |= item.HasError;
        QueueReadyDocuments();
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanSave));
        await RefreshEstimatesAsync();
    }

    // Null once the row holds the text or the reason it has none; otherwise why the document is left
    // out. A protected PDF gives up its place to read while the user answers, so the other documents
    // keep reading behind the prompt. The password goes no further than the second read.
    private async Task<SkipReason?> ReadOrAskPasswordAsync(DocumentItem item, CancellationToken cancellationToken)
    {
        SkipReason? refused = await ReadInTurnAsync(item, password: null, cancellationToken);
        if (refused != SkipReason.NoPasswordGiven)
        {
            return refused;
        }

        return await AskPasswordInTurnAsync(item.FileName, cancellationToken) is string password
            ? await ReadInTurnAsync(item, password, cancellationToken)
            : SkipReason.NoPasswordGiven;
    }

    private async Task<SkipReason?> ReadInTurnAsync(
        DocumentItem item, string? password, CancellationToken cancellationToken)
    {
        await _readSemaphore.WaitAsync(cancellationToken);
        try
        {
            return await ReadIntoAsync(item, password, cancellationToken);
        }
        finally
        {
            _readSemaphore.Release();
        }
    }

    // A document stopped while waiting here, or during the prompt, throws rather than prompting or
    // acting on the answer. Checked again once the turn comes: a Release that follows a cancel closely
    // can still hand the turn to the waiter just cancelled.
    private async Task<string?> AskPasswordInTurnAsync(string fileName, CancellationToken cancellationToken)
    {
        if (_askPassword is null)
        {
            return null;
        }

        await _promptTurn.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? password = await _askPassword(fileName);
            cancellationToken.ThrowIfCancellationRequested();
            return password;
        }
        finally
        {
            _promptTurn.Release();
        }
    }

    // Not an error row: as in ClickTo: Images, a PDF that didn't open is never in the list, and the
    // message bar names it. No undo step of its own, and those already recorded cope with it being
    // gone. Skips arrive after the add has set SkippedItems, so this one joins them.
    private void LeaveOut(DocumentItem item, SkipReason reason)
    {
        item.WasLeftOut = true;
        _suppressCollectionTracking = true;
        Documents.Remove(item);
        _suppressCollectionTracking = false;
        _hadProblems = true;

        // The title's folder came from the first document listed, which may have been this one.
        if (!Documents.Any(document => Path.GetDirectoryName(document.SourcePath) == FolderPath))
        {
            FolderPath = Path.GetDirectoryName(Documents.FirstOrDefault()?.SourcePath);
        }

        ShowADocumentIfNoneShown();
        RefreshListState();
        SkippedItems = [.. SkippedItems, new SkippedItem(item.FileName, reason)];
    }

    // Fills the row with the document's text, or the reason it has none, and returns null; or, for a
    // PDF that won't open, leaves the row alone and returns why: NoPasswordGiven when it was tried
    // with no password. Only a stop is thrown.
    private async Task<SkipReason?> ReadIntoAsync(
        DocumentItem item, string? password, CancellationToken cancellationToken)
    {
        item.Recognition = null;
        var recognition = new Progress<RecognitionProgress>(progress => item.Recognition = progress);
        try
        {
            // Null when the file has gone. Checked after this document's turn to read comes, not
            // before it waits, and off the UI thread, where a share that has gone offline can
            // block for seconds. Checked at all because the readers disagree on how they report
            // it: PdfPig throws InvalidOperationException ("No file exists at"), which would be
            // logged as a bug.
            IReadOnlyList<DocumentBlock>? blocks = await Task.Run(
                () => File.Exists(item.SourcePath)
                    ? DocumentReader.ReadBlocks(item.SourcePath, recognition, cancellationToken, password)
                    : null);
            if (blocks is null)
            {
                item.ApplyError("DocumentMissingMessage");
            }
            else if (blocks.Count == 0)
            {
                item.ApplyError(NoTextMessageKey(item.SourcePath));
            }
            else
            {
                item.ApplyText(blocks);
            }
        }
        catch (PdfPasswordException) when (!cancellationToken.IsCancellationRequested)
        {
            return password is null ? SkipReason.NoPasswordGiven : SkipReason.WrongPassword;
        }
        catch (PdfEncryptionNotSupportedException) when (!cancellationToken.IsCancellationRequested)
        {
            return SkipReason.UnsupportedEncryption;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // An unreadable file is an error row, never a crash (app-conventions.md → Bad files);
            // anything else a reader throws is logged as the bug it is, but still costs only that row.
            // The file can still go between the check above and the read.
            bool missing = !File.Exists(item.SourcePath);
            if (missing || DocumentReader.IsUnreadableDocument(ex))
            {
                AppLog.LogWarning("ReadAsync", $"{item.FileName}: {ex}");
            }
            else
            {
                AppLog.LogError("ReadAsync", ex);
            }

            item.ApplyError(missing ? "DocumentMissingMessage" : ReadErrorMessageKey(ex));
        }

        return null;
    }

    // The text pane's bindings keep their last values when SelectedDocument is null, so removing the
    // document shown would leave its text, or its "Recognising text" line, on screen. Called where
    // documents are removed or put back, not from RefreshListState: a drag may move a document as a
    // Remove then an Add, and the shown one must not change in between.
    private void ShowADocumentIfNoneShown()
    {
        if (SelectedDocument is null || !Documents.Contains(SelectedDocument))
        {
            SelectedDocument = Documents.FirstOrDefault();
        }
    }

    private void StopReading(IEnumerable<DocumentItem> items)
    {
        foreach (DocumentItem item in items)
        {
            if (_reads.TryGetValue(item, out CancellationTokenSource? cancellation))
            {
                cancellation.Cancel();
            }
        }
    }

    // A removed document must not go on being read aloud, or be read later, with no row left to show
    // what is heard (Gavin 2026-10-29). One before the document Play started on was never queued.
    private void StopPlaybackOfAny(IEnumerable<DocumentItem> items)
    {
        if (items.Any(_playingDocuments.Contains))
        {
            StopPlayback();
        }
    }

    // After an undo puts documents back: any whose read was stopped, and has finished stopping, is
    // read again. One still stopping restarts itself (ReadAsync).
    private void ReadAgainIfStopped(IEnumerable<DocumentItem> items)
    {
        List<DocumentItem> stopped = items.Where(item => item.ReadWasStopped).ToList();
        foreach (DocumentItem item in stopped)
        {
            item.ReadWasStopped = false;
        }

        _ = ReadAllAsync(stopped);
    }

    // A PDF with no text was read by OCR too, unless Windows has no language that recognises text.
    private static string NoTextMessageKey(string path) =>
        !Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "DocumentNoTextMessage"
        : PdfReader.CanRecognizeText ? "DocumentNoTextRecognizedMessage"
        : "DocumentNoTextPdfMessage";

    private static string ReadErrorMessageKey(Exception ex) =>
        ex is IOException or UnauthorizedAccessException ? "DocumentLockedMessage" : "DocumentDamagedMessage";

    public void ApplySort(SortOrder order)
    {
        if (!CanEdit)
        {
            return;
        }

        CurrentSortOrder = order;
        ApplyOrder(order == SortOrder.DateModified
            ? Documents.OrderBy(item => item.FileModifiedUtc).ToList()
            : Documents.OrderBy(item => item.FileName, NaturalSortComparer.Instance).ToList());
    }

    public void ReverseOrder() => ApplyOrder(Documents.Reverse().ToList());

    // Clear and re-add under _suppressCollectionTracking, so the whole reorder is one undo step.
    private void ApplyOrder(List<DocumentItem> newOrder)
    {
        if (!CanEdit)
        {
            return;
        }

        StopPlayback();
        List<DocumentItem> previous = Documents.ToList();
        ReplaceAll(newOrder);
        _undoStack.Push(() => ReplaceAll(previous.Where(item => !item.WasLeftOut).ToList()));
    }

    private void ReplaceAll(List<DocumentItem> order)
    {
        _suppressCollectionTracking = true;
        Documents.Clear();
        foreach (DocumentItem item in order)
        {
            Documents.Add(item);
        }
        _suppressCollectionTracking = false;
        RefreshListState();
    }

    public void RemoveSelected(IReadOnlyList<DocumentItem> selected)
    {
        if (!CanEdit)
        {
            return;
        }

        List<(DocumentItem Item, int Index)> removed = selected
            .Select(item => (Item: item, Index: Documents.IndexOf(item)))
            .Where(x => x.Index >= 0)
            .OrderBy(x => x.Index)
            .ToList();

        if (removed.Count == 0)
        {
            return;
        }

        _suppressCollectionTracking = true;
        foreach ((DocumentItem item, _) in removed)
        {
            Documents.Remove(item);
        }
        _suppressCollectionTracking = false;
        StopReading(removed.Select(x => x.Item));
        StopPlaybackOfAny(removed.Select(x => x.Item));

        // Playback may have been waiting for a removed document's read.
        QueueReadyDocuments();
        ShowADocumentIfNoneShown();
        RefreshListState();

        _undoStack.Push(() =>
        {
            _suppressCollectionTracking = true;
            foreach ((DocumentItem item, int index) in removed)
            {
                Documents.Insert(Math.Min(index, Documents.Count), item);
            }
            _suppressCollectionTracking = false;
            ReadAgainIfStopped(removed.Select(x => x.Item));
            ShowADocumentIfNoneShown();
            RefreshListState();
        });
    }

    // Ctrl+Up/Down: shifts the whole selection by one place. If any selected document is already
    // at the end in that direction, nothing moves rather than only some of it.
    public void MoveSelected(IReadOnlyList<DocumentItem> selected, int delta)
    {
        if (!CanEdit || delta is not (-1 or 1))
        {
            return;
        }

        List<int> indices = selected
            .Select(item => Documents.IndexOf(item))
            .Where(i => i >= 0)
            .OrderBy(i => i)
            .ToList();

        if (indices.Count == 0)
        {
            return;
        }

        if (delta > 0)
        {
            indices.Reverse();
        }

        foreach (int index in indices)
        {
            int target = index + delta;
            if (target < 0 || target >= Documents.Count)
            {
                return;
            }
        }

        StopPlayback();
        var moves = new List<(DocumentItem Item, int From)>();
        _suppressCollectionTracking = true;
        foreach (int index in indices)
        {
            moves.Add((Documents[index], index));
            Documents.Move(index, index + delta);
        }
        _suppressCollectionTracking = false;
        RefreshListState();

        _undoStack.Push(() =>
        {
            _suppressCollectionTracking = true;
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                MoveBack(moves[i].Item, moves[i].From);
            }
            _suppressCollectionTracking = false;
            RefreshListState();
        });
    }

    // By the document, not its index when moved: a protected PDF left out since then has shortened the
    // list, and may be the document moved.
    private void MoveBack(DocumentItem item, int index)
    {
        int current = Documents.IndexOf(item);
        if (current >= 0)
        {
            Documents.Move(current, Math.Min(index, Documents.Count - 1));
        }
    }

    // Reordering, removing and Undo stop playback (Gavin 2026-10-29): it plays the documents in the
    // list's order, and a SpeechPlayback can't reorder or take back the documents it has been given.
    // Removing stops it only for a document it was given (StopPlaybackOfAny).
    public void Undo()
    {
        if (CanEdit && _undoStack.TryPop(out Action? action))
        {
            StopPlayback();
            action?.Invoke();
        }
    }

    private void OnDocumentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_suppressCollectionTracking)
        {
            return;
        }

        // The list's own drag-reorder changed Documents; record the inverse ourselves. WinUI's ListView
        // sends a Remove then an Add of the same document, never a Move (Bureau.Common lessons.md →
        // List drag-reorder); the Move case is kept for Documents.Move from anywhere else. Either is
        // one undo step. Recorded here, not from DragItemsStarting, which a list without CanDragItems
        // doesn't raise.
        if (e.Action == NotifyCollectionChangedAction.Move)
        {
            StopPlayback();
            PushUndoForDrag(Documents[e.NewStartingIndex], e.OldStartingIndex);
        }
        else if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems is [DocumentItem removed])
        {
            _dragRemoval = (removed, e.OldStartingIndex);
        }
        else if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is [DocumentItem added]
            && _dragRemoval is (DocumentItem pending, int fromIndex) && pending == added)
        {
            StopPlayback();
            PushUndoForDrag(added, fromIndex);
            _dragRemoval = null;
        }

        RefreshListState();
    }

    private void PushUndoForDrag(DocumentItem item, int oldIndex) =>
        _undoStack.Push(() =>
        {
            _suppressCollectionTracking = true;
            MoveBack(item, oldIndex);
            _suppressCollectionTracking = false;
            RefreshListState();
        });

    // Called after every change to Documents, and each change's undo.
    private void RefreshListState()
    {
        ShowEmptyState = Documents.Count == 0;
        _changeVersion++;

        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanSave));
        UpdateSummary();
    }

    // The toolbar's runtime estimate. The total counts only documents with an estimate; one still
    // being read adds to it when done.
    public string SummaryText
    {
        get
        {
            if (Documents.Count == 0)
            {
                return "";
            }

            string countKey = Documents.Count == 1 ? "SummaryOneDocumentText" : "SummaryDocumentsFormat";
            string count = string.Format(AppStrings.Get(countKey), Documents.Count);
            List<TimeSpan> estimates = Documents
                .Select(item => item.EstimatedDuration)
                .OfType<TimeSpan>()
                .ToList();
            return IsEstimating
                ? string.Format(AppStrings.Get("SummaryEstimatingFormat"), count)
                : estimates.Count > 0
                    ? string.Format(AppStrings.Get("SummaryWithDurationFormat"), count,
                        EstimateText.Format(estimates.Aggregate(TimeSpan.Zero, (sum, next) => sum + next)))
                    : count;
        }
    }

    private void UpdateSummary() => OnPropertyChanged(nameof(SummaryText));

    private void ScheduleEstimateRefresh()
    {
        if (_estimateDebounceTimer is null)
        {
            _estimateDebounceTimer = _dispatcherQueue.CreateTimer();
            _estimateDebounceTimer.Interval = EstimateDebounce;
            _estimateDebounceTimer.IsRepeating = false;
            _estimateDebounceTimer.Tick += (_, _) => _ = RefreshEstimatesAsync();
        }

        _estimateDebounceTimer.Stop();
        _estimateDebounceTimer.Start();
    }

    // Spec §4.5's live estimate: every document's duration at the current voice and rate. A newer
    // refresh (the voice or rate changed meanwhile) supersedes this one, which then writes nothing.
    private async Task RefreshEstimatesAsync()
    {
        int generation = ++_estimateGeneration;
        List<(DocumentItem Item, Task<VoiceTiming> Timing)> started =
            StartTimings(SelectedVoice?.Voice, Math.Round(Rate, 2), Documents);
        if (started.Any(pair => !pair.Timing.IsCompleted))
        {
            IsEstimating = true;
        }

        Dictionary<DocumentItem, VoiceTiming> timings;
        try
        {
            timings = await AwaitTimingsAsync(started);
        }
        catch (Exception) when (_isShutDown)
        {
            return;
        }

        if (generation == _estimateGeneration)
        {
            IsEstimating = false;
            ApplyEstimates(timings);
        }
    }

    // Each document's timing at this voice and rate, a synthesis started for any without one. A
    // document with no paragraph to time it on is left out, and none is timed without a voice.
    private List<(DocumentItem Item, Task<VoiceTiming> Timing)> StartTimings(
        Voice? voice, double rate, IEnumerable<DocumentItem> documents)
    {
        var started = new List<(DocumentItem Item, Task<VoiceTiming> Timing)>();
        if (voice is null)
        {
            return started;
        }

        foreach (DocumentItem item in documents)
        {
            var key = (voice.Engine, voice.Id, rate, item.Segments);
            if (!_timings.TryGetValue(key, out Task<VoiceTiming>? timing) || timing.IsFaulted)
            {
                IReadOnlyList<SpeechSegment> sample = DurationEstimate.SampleSegments(item.Segments);
                if (sample.Count == 0)
                {
                    continue;
                }

                timing = VoiceTiming.MeasureAsync(_providerFor(voice), voice, rate, sample);
                _timings[key] = timing;
            }

            started.Add((item, timing));
        }

        return started;
    }

    // A voice that fails to speak leaves its documents out: they show no estimate rather than a wrong
    // one, and playing reports the failure if the user tries it.
    private async Task<Dictionary<DocumentItem, VoiceTiming>> AwaitTimingsAsync(
        IEnumerable<(DocumentItem Item, Task<VoiceTiming> Timing)> started)
    {
        var timings = new Dictionary<DocumentItem, VoiceTiming>();
        foreach ((DocumentItem item, Task<VoiceTiming> timing) in started)
        {
            try
            {
                timings[item] = await timing;
            }
            catch (Exception ex) when (!_isShutDown)
            {
                AppLog.LogError("AwaitTimingsAsync", ex);
            }
        }

        return timings;
    }

    private void ApplyEstimates(Dictionary<DocumentItem, VoiceTiming> timings)
    {
        foreach (DocumentItem item in Documents)
        {
            item.EstimatedDuration = timings.TryGetValue(item, out VoiceTiming? timing)
                ? DurationEstimate.Of(item.Segments, timing)
                : null;
        }

        UpdateSummary();
        _appliedTimings = timings;
        RefreshTimeRemaining();
    }

    // The documents a save converts, in list order. Error rows are left out, and reported as
    // skipped once the save is done.
    public IReadOnlyList<DocumentItem> DocumentsToConvert() => Documents.Where(item => item.HasText).ToList();

    // Spec §4.5's one continuous file: every document's segments in list order. A null targetPath
    // means beside the first document, under a name no file there has yet; a path from the Save
    // picker is used as it is, since the picker has already asked about replacing it.
    public Task<SaveResult> SaveOneFileAsync(string? targetPath, CancellationToken cancellationToken)
    {
        IReadOnlyList<DocumentItem> documents = DocumentsToConvert();
        string extension = Encoding.Extension;
        string ChoosePath()
        {
            if (targetPath is not null)
            {
                return targetPath;
            }

            string directory = Path.GetDirectoryName(documents[0].SourcePath)!;
            string name = OutputNaming.OneFileStem(documents.Select(item => item.SourcePath).ToList()) + extension;
            return Path.Combine(directory, OutputNaming.ResolveCollision(directory, name));
        }

        // A single document's own name; for several, the name the user gave the file.
        string? title = documents.Count == 1 ? Path.GetFileNameWithoutExtension(documents[0].SourcePath) : null;
        var file = new PlannedFile(
            documents.SelectMany(item => item.Segments).ToList(), ChoosePath, title, TrackNumber: 0);
        return ConvertFilesAsync([file], cancellationToken);
    }

    // One file per document, in folderPath, or beside each document when it is null. Each name is
    // made unique as its file is placed, so neither an earlier conversion nor a same-named
    // document from another folder is replaced.
    public Task<SaveResult> SaveFilePerDocumentAsync(string? folderPath, CancellationToken cancellationToken)
    {
        IReadOnlyList<DocumentItem> documents = DocumentsToConvert();
        FileNaming naming = Naming;
        string extension = Encoding.Extension;
        List<PlannedFile> files = documents
            .Select((item, index) => new PlannedFile(
                item.Segments,
                () =>
                {
                    string directory = folderPath ?? Path.GetDirectoryName(item.SourcePath)!;
                    string name = OutputNaming.PerDocumentFileName(
                        item.SourcePath, index + 1, documents.Count, naming, extension);
                    return Path.Combine(directory, OutputNaming.ResolveCollision(directory, name));
                },
                Path.GetFileNameWithoutExtension(item.SourcePath),
                (uint)(index + 1)))
            .ToList();
        return ConvertFilesAsync(files, cancellationToken);
    }

    // ChoosePath runs just before its file is converted, off the UI thread: File.Exists on a share
    // that has gone offline can block for seconds. A null Title means the chosen file's own name.
    private sealed record PlannedFile(
        IReadOnlyList<SpeechSegment> Segments, Func<string> ChoosePath, string? Title, uint TrackNumber);

    // Never throws: a stop or a failure partway still reports the files already written. The work
    // runs on the thread pool; Progress<T> brings each report back to the UI thread.
    private async Task<SaveResult> ConvertFilesAsync(
        IReadOnlyList<PlannedFile> files, CancellationToken cancellationToken)
    {
        // Calls are serialised per engine (spec §4.4), so playing on would stall the look-ahead, and
        // Save is never disabled for playback (Gavin 2026-10-29). Here rather than at the Save button,
        // so a picker cancelled leaves playback going.
        StopPlayback();

        Voice voice = SelectedVoice!.Voice;
        var settings = new VoiceSettings(Rate, Pitch);
        AudioEncoding encoding = Encoding;
        IVoiceProvider provider = _providerFor(voice);
        int changeVersion = _changeVersion;
        int segmentCount = files.Sum(file => file.Segments.Count);
        List<string> unreadableNames = Documents.Where(item => item.HasError).Select(item => item.FileName).ToList();

        // Set before the try, cleared in its finally: editing is locked while it is set (CanEdit), so
        // nothing may leave it set.
        IsSaving = true;
        TimeSpan? estimate = null;
        var saved = new List<string>();
        int segmentsBefore = 0;
        TimeSpan writtenBefore = TimeSpan.Zero;
        try
        {
            // Shown at once, then again with the total: the first save at a new voice or rate times it now.
            ShowProgress(0, TimeSpan.Zero, null);
            estimate = await EstimateTotalAsync(voice);
            ShowProgress(0, TimeSpan.Zero, null);

            foreach (PlannedFile file in files)
            {
                string path = await Task.Run(file.ChoosePath, cancellationToken);
                string title = file.Title ?? Path.GetFileNameWithoutExtension(path);
                var tags = new AudioTags(title, voice.Name, file.TrackNumber);
                int segmentOffset = segmentsBefore;
                TimeSpan writtenOffset = writtenBefore;
                var progress = new Progress<ConversionProgress>(report => ShowProgress(
                    segmentOffset + report.SegmentsDone,
                    writtenOffset + report.AudioWritten,
                    report.SegmentsDone == report.SegmentCount ? Path.GetFileName(path) : null));

                ConvertedAudio converted = await Task.Run(
                    () => SpeechConverter.ConvertAsync(
                        new AudioOutput(file.Segments, path, tags), encoding, provider, voice, settings, progress,
                        cancellationToken),
                    cancellationToken);
                saved.Add(path);
                segmentsBefore += file.Segments.Count;
                writtenBefore += converted.Duration;
            }

            _savedVersion = changeVersion;
            return new SaveResult(saved, files.Count, null);
        }
        catch (Exception ex)
        {
            return new SaveResult(saved, files.Count, ex);
        }
        finally
        {
            IsSaving = false;
            if (unreadableNames.Count > 0)
            {
                SkippedItems = CantBeRead(unreadableNames);
            }
        }

        // finishingFile is set once a file's last segment is spoken, while it is encoded and placed.
        void ShowProgress(int segmentsDone, TimeSpan written, string? finishingFile)
        {
            SaveProgress = (double)segmentsDone / segmentCount;
            if (finishingFile is not null)
            {
                SaveProgressText = string.Format(AppStrings.Get("SaveFinishingFormat"), finishingFile);
                return;
            }

            // The segment being spoken, so the count starts at 1 rather than 0.
            int current = Math.Min(segmentsDone + 1, segmentCount);
            SaveProgressText = estimate is TimeSpan total && total >= TimeSpan.FromMinutes(1)
                ? string.Format(
                    AppStrings.Get("SaveProgressFormat"),
                    current,
                    segmentCount,
                    EstimateText.FormatWritten(written),
                    EstimateText.Format(total > written ? total : written))
                : string.Format(AppStrings.Get("SaveProgressNoTotalFormat"), current, segmentCount);
        }
    }

    // The progress line's total, from the same timings as the toolbar's estimate, over the documents
    // the save converts, whether to one file or to one each. Null when one of them can't be timed;
    // the line then counts segments only.
    private async Task<TimeSpan?> EstimateTotalAsync(Voice voice)
    {
        IReadOnlyList<DocumentItem> documents = DocumentsToConvert();
        Dictionary<DocumentItem, VoiceTiming> timings;
        try
        {
            timings = await AwaitTimingsAsync(StartTimings(voice, Math.Round(Rate, 2), documents));
        }
        catch (Exception) when (_isShutDown)
        {
            return null;
        }

        return documents.All(timings.ContainsKey)
            ? documents.Aggregate(TimeSpan.Zero, (sum, item) => sum + DurationEstimate.Of(item.Segments, timings[item]))
            : null;
    }

    // The selected document, or the first one with text. Playback carries on down the list from it.
    private DocumentItem? DocumentToPlay() =>
        SelectedDocument is { HasText: true } ? SelectedDocument : Documents.FirstOrDefault(item => item.HasText);

    // Hands playback the documents after the last one it has that it can carry on into, in list order:
    // those with text, passing over rows that couldn't be read, as a one-file save does
    // (DocumentsToConvert). It stops at the first document still being read and has playback wait for
    // it at the end of what it has; called again when a read finishes, a document is added or one is
    // removed, so the order heard is the list's whatever order the reads finish in. Documents added
    // while playing join the end (Gavin 2026-10-29).
    private void QueueReadyDocuments()
    {
        if (_playback is not SpeechPlayback playback || _playingDocuments.Count == 0)
        {
            return;
        }

        bool added = false;
        bool waitingForARead = false;
        foreach (DocumentItem item in Documents.SkipWhile(item => item != _playingDocuments[^1]).Skip(1).ToList())
        {
            if (item.IsLoading)
            {
                waitingForARead = true;
                break;
            }

            if (item.HasText)
            {
                _playingDocuments.Add(item);
                playback.AddDocument(item.Blocks);
                added = true;
            }
        }

        playback.MoreDocumentsExpected = waitingForARead;
        if (added)
        {
            RefreshTimeRemaining();
        }
    }

    // Play starts from the document's first paragraph; while playing it pauses, and paused it resumes
    // (Gavin 2026-10-29: Pause is the resume, Stop means stop).
    public async Task PlayOrPauseAsync()
    {
        if (IsPlaying)
        {
            if (IsPaused)
            {
                _player!.Resume();
            }
            else
            {
                _player!.Pause();
            }

            IsPaused = !IsPaused;
            return;
        }

        if (DocumentToPlay() is DocumentItem document)
        {
            await PlayFromAsync(document, 0);
        }
    }

    // Stops synthesis as well as the sound (Gavin 2026-10-29).
    public void StopPlayback()
    {
        _playbackCancellation?.Cancel();
        _playbackCancellation = null;
        _playback = null;
        _playbackStream = null;
        _playingDocuments.Clear();
        _player?.Stop();
        IsPlaying = false;
        IsPaused = false;
        _remainingFrom = null;
        TimeRemaining = null;
        Heard = null;
    }

    // A paragraph clicked in the text pane, or chosen there from the keyboard: playing or not, playback
    // goes on from it.
    public async Task PlayFromParagraphAsync(int block)
    {
        if (SelectedDocument is { HasText: true } document && block >= 0 && block < document.Blocks.Count)
        {
            await PlayFromAsync(document, block);
        }
    }

    public Task NextParagraphAsync() => SkipParagraphsAsync(1);

    public Task PreviousParagraphAsync() => SkipParagraphsAsync(-1);

    // From the paragraph heard, which the engine's reader can be a little ahead of, and across the
    // documents' ends in list order. Next on the last paragraph of all does nothing; Previous on the
    // first restarts it.
    private async Task SkipParagraphsAsync(int delta)
    {
        if (HeardParagraph() is not PlaybackParagraph heard)
        {
            return;
        }

        DocumentItem document = _playingDocuments[heard.Document];
        int block = heard.Block + delta;
        if (block < 0)
        {
            DocumentItem? before = Documents.TakeWhile(item => item != document).LastOrDefault(item => item.HasText);
            await (before is null ? PlayFromAsync(document, 0) : PlayFromAsync(before, before.Blocks.Count - 1));
        }
        else if (block < document.Blocks.Count)
        {
            await PlayFromAsync(document, block);
        }
        else if (heard.Document + 1 < _playingDocuments.Count)
        {
            await PlayFromAsync(_playingDocuments[heard.Document + 1], 0);
        }
    }

    // Null until the first stream is playing.
    private PlaybackParagraph? HeardParagraph() =>
        _playbackStream is PlaybackStream stream && _player is not null ? stream.ParagraphAt(_player.SamplePosition) : null;

    // First audio within 800 ms (spec §5): SpeechPlayback starts on the paragraph's first sentence
    // alone. Faults are reported as they happen; the audio already made still plays to the end.
    private async Task PlayFromAsync(DocumentItem document, int block)
    {
        if (IsSaving || SelectedVoice?.Voice is not Voice voice)
        {
            return;
        }

        StopPlayback();
        var cancellation = new CancellationTokenSource();
        _playbackCancellation = cancellation;
        _playingDocuments.Add(document);
        var first = new PlaybackParagraph(0, block);
        SpeechPlayback playback = SpeechPlayback.Start(
            [document.Blocks], first, _providerFor, voice, new VoiceSettings(Rate, Pitch), cancellation.Token);
        _playback = playback;
        QueueReadyDocuments();
        IsPlaying = true;
        ShowTimeRemaining(first);

        // Lit before first audio, so a click is answered at once.
        ShowHeard(first, word: null);
        try
        {
            if (_player is null)
            {
                _player = _createPlayer();
                _player.StreamEnded += OnPlayerStreamEnded;
                _player.PositionChanged += OnPlayerPositionChanged;
            }

            await PlayNextStreamAsync(playback, cancellation.Token);
            await playback.Completion;
        }
        catch (OperationCanceledException)
        {
            // Stopped, or replaced by next or previous.
        }
        catch (Exception) when (_isShutDown)
        {
            // The window closed and disposed the engine and the player mid-synthesis; nothing is left
            // to play to.
        }
        catch (VoiceFailedException ex)
        {
            // One voice failing (a broken third-party install, say) must not end the session; the user
            // can pick another voice. Playback itself ends once the audio already made has played.
            AppLog.LogError("PlayFromAsync", ex);
            _hadProblems = true;
            PlaybackVoiceFailed?.Invoke(this, ex.Voice);
        }
        catch (Exception ex)
        {
            StopAfterFailure(playback, ex);
        }
    }

    // Anything else that fails while playing (the media player, the engine's own loop) is a bug, not a
    // voice to name: it is logged and the run ends, rather than leaving Play showing Pause over silence
    // with synthesis still running.
    private void StopAfterFailure(SpeechPlayback playback, Exception ex)
    {
        AppLog.LogError("Playback", ex);
        _hadProblems = true;
        if (playback == _playback)
        {
            StopPlayback();
        }
    }

    // The first stream, and after a stream ends the one that carries on at the other engine's sample
    // rate. None left means playback is over. Pause can be pressed while either is being synthesised,
    // with no stream in the player to pause, so a stream that arrives paused is paused at once.
    private async Task PlayNextStreamAsync(SpeechPlayback playback, CancellationToken cancellationToken)
    {
        PlaybackStream? stream = await playback.NextStreamAsync(cancellationToken);
        if (playback != _playback)
        {
            return;
        }

        if (stream is null)
        {
            StopPlayback();
            return;
        }

        _playbackStream = stream;
        _player!.Play(stream, cancellationToken);
        if (IsPaused)
        {
            _player.Pause();
        }
    }

    private async void OnPlayerStreamEnded(object? sender, EventArgs e)
    {
        if (_playback is not SpeechPlayback playback || _playbackCancellation is not CancellationTokenSource cancellation)
        {
            return;
        }

        try
        {
            await PlayNextStreamAsync(playback, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped meanwhile.
        }
        catch (Exception ex) when (!_isShutDown)
        {
            StopAfterFailure(playback, ex);
        }
    }

    private void OnPlayerPositionChanged(object? sender, EventArgs e)
    {
        if (_playbackStream is not PlaybackStream stream || _player is null)
        {
            return;
        }

        long position = _player.SamplePosition;
        PlaybackParagraph paragraph = stream.ParagraphAt(position);
        ShowTimeRemaining(paragraph);
        ShowHeard(paragraph, stream.WordAt(position));
    }

    // Heard changes only when the word or paragraph does, so the pane isn't redrawn on every tick. When
    // playback moves into another document the list selection follows it, so the text pane shows what
    // is read (Gavin 2026-10-29); only then, so a document the user selects while playing stays shown.
    private void ShowHeard(PlaybackParagraph paragraph, PlaybackWord? word)
    {
        DocumentItem document = _playingDocuments[paragraph.Document];
        if (Heard?.Document != document)
        {
            SelectedDocument = document;
        }

        Heard = new HeardText(document, paragraph.Block, word?.Start ?? 0, word?.Length ?? 0);
    }

    // A change while playing takes effect from the next paragraph (Gavin 2026-10-29). The engine
    // counts the paragraph its reader is on, which runs ahead of the one heard by the player's
    // buffer, so a change in a paragraph's last moments can apply a paragraph late.
    private void ChangePlayingVoice()
    {
        if (_playback is not null && SelectedVoice?.Voice is Voice voice)
        {
            _playback.ChangeVoice(voice, new VoiceSettings(Rate, Pitch));
        }
    }

    // DurationEstimate over the blocks not yet heard, the paragraph heard included and the documents
    // queued after it, each at its own timing as the estimates last applied: after a voice or speed
    // change, the new one's (Gavin 2026-10-29). Null while any of them has none.
    private void ShowTimeRemaining(PlaybackParagraph from)
    {
        if (_playingDocuments.Count == 0 || from == _remainingFrom)
        {
            return;
        }

        _remainingFrom = from;
        TimeSpan remaining = TimeSpan.Zero;
        for (int index = from.Document; index < _playingDocuments.Count; index++)
        {
            DocumentItem document = _playingDocuments[index];
            if (!_appliedTimings.TryGetValue(document, out VoiceTiming? timing))
            {
                TimeRemaining = null;
                return;
            }

            IEnumerable<DocumentBlock> blocks = index == from.Document ? document.Blocks.Skip(from.Block) : document.Blocks;
            remaining += DurationEstimate.Of(Segmenter.Split(blocks), timing);
        }

        TimeRemaining = remaining;
    }

    // After the timing or the documents queued change: worked out again from the same paragraph.
    private void RefreshTimeRemaining()
    {
        if (_remainingFrom is PlaybackParagraph from)
        {
            _remainingFrom = null;
            ShowTimeRemaining(from);
        }
    }

    // From MainWindow's Closed handler, before it disposes the engines: closing stops playback
    // (Gavin 2026-10-29).
    public void ShutDown()
    {
        _isShutDown = true;
        StopPlayback();
        StopReading(_reads.Keys.ToList());
        if (_player is null)
        {
            return;
        }

        _player.StreamEnded -= OnPlayerStreamEnded;
        _player.PositionChanged -= OnPlayerPositionChanged;
        _player.Dispose();
        _player = null;
    }
}
