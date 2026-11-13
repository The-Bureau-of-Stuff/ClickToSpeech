using System.Diagnostics;
using Bureau.Common;
using Bureau.Common.Help;
using Bureau.Common.Messages;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.Layout;
using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace ClickToSpeech.App;

public sealed partial class MainWindow : Window
{
    private static readonly ResourceLoader ResourceLoader = new();

    // One message bar row per kind: a second error replaces the first rather than piling up.
    private const string SkippedMessageKey = "skipped";
    private const string SavedMessageKey = "saved";
    private const string ErrorMessageKey = "error";
    private const string HeldBlocksMessageKey = "held";

    private readonly SpeechEngines _engines = new();

    private bool _optionsExpanded;

    // Set from the moment Save is pressed, picker included, so Enter can't start a second save.
    private Task<bool>? _saveTask;
    private CancellationTokenSource? _saveCancellation;

    // Set once the user has answered a close prompt, so the Close() that follows isn't asked again.
    private bool _closeConfirmed;
    private bool _closeDialogPending;

    // The one ContentDialog at a time (ShowDialogAsync), which also waits for the window to have loaded
    // and shows nothing once it has closed.
    private readonly SemaphoreSlim _dialogTurn = new(1);
    private readonly TaskCompletionSource _rootLoaded = new();
    private bool _windowClosed;
    private bool _nothingFocusedWhenDeactivated;

    // Following playback in the text pane waits this long after the user last scrolled it, so it doesn't
    // pull the text from under someone reading ahead or back.
    private const long FollowPauseMilliseconds = 5000;

    private static readonly Brush UnlitBrush = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    // The pane's block element lit as heard, if it is realised, and the block last brought into view;
    // null after the selection changes so the playing paragraph is brought back into view.
    private Border? _litBlock;
    private int? _followedBlock;
    private long _userScrolledAt = -FollowPauseMilliseconds;

    // When _followedBlock was brought into view. Within a paragraph the word is kept in view only if the
    // user hasn't scrolled since: after a scroll, following resumes at the next paragraph, as decided.
    private long _followedAt;

    // The block last clicked in the pane and when, so the second click of a double-click (which
    // selects a word) doesn't restart the playback its first click started.
    private readonly long _doubleClickMilliseconds = new UISettings().DoubleClickTime;
    private int? _clickedBlock;
    private long _clickedAt;

    private readonly HeldBlocksNotice _heldBlocksNotice = new();

    public MainWindow(LaunchSelection selection)
    {
        InitializeComponent();
        ViewModel = new MainViewModel(DispatcherQueue, _engines, AskPasswordAsync);
        RootGrid.DataContext = ViewModel;
        RootGrid.Loaded += (_, _) => _rootLoaded.TrySetResult();
        Activated += MainWindow_Activated;

        Messages.LostFocus += Messages_LostFocus;

        // An accelerator, not a case in RootGrid_KeyDown, so F1 never reaches the Space and Enter rules.
        HelpKey.Attach(RootGrid, ShowHelp);

        // ListView handles arrow keys (and Ctrl+arrows) itself and marks them handled before a
        // KeyDown attribute's handler sees them (Bureau.Common lessons.md → Routed events).
        DocumentsListView.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(DocumentsListView_KeyDown), true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), true);

        // Handled events too: the ListView handles drags over itself for its own reordering, and
        // refused files dragged from Explorer onto it.
        RootGrid.AddHandler(UIElement.DragOverEvent, new DragEventHandler(RootGrid_DragOver), true);
        RootGrid.AddHandler(UIElement.DropEvent, new DragEventHandler(RootGrid_Drop), true);

        // Handled events too: a TextBlock with selection on handles the pointer and keys itself.
        BlocksRepeater.AddHandler(UIElement.TappedEvent, new TappedEventHandler(BlocksRepeater_Tapped), true);
        BlocksRepeater.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(BlocksRepeater_KeyDown), true);

        // The user scrolling the pane: the wheel, a touch or touchpad pan, the scroll bar, the keys.
        // ViewChanging can't tell, as it fires for the pane's own follow and the repeater's anchoring too.
        PreviewScrollViewer.AddHandler(
            UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => NoteUserScrolled()), true);
        PreviewScrollViewer.DirectManipulationStarted += (_, _) => NoteUserScrolled();
        PreviewScrollViewer.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(PreviewScrollViewer_PointerPressed), true);
        PreviewScrollViewer.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(PreviewScrollViewer_KeyDown), true);
        ((BlockStackLayout)BlocksRepeater.Layout).BlocksHeld += BlockStackLayout_BlocksHeld;

        ViewModel.PlaybackVoiceFailed += (_, voice) =>
            ShowError(string.Format(ResourceLoader.GetString("PlaybackFailedFormat"), voice.Name));
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.SkippedItems))
            {
                ShowSkipped(ViewModel.SkippedItems);
            }

            // The list goes when it empties, and focus in it would fall to Undo, where Enter would bring
            // the document back. Undo pressed to empty the list keeps its focus.
            if (args.PropertyName == nameof(MainViewModel.ShowEmptyState) && ViewModel.ShowEmptyState
                && IsInside(FocusedElement() as DependencyObject, DocumentsListView))
            {
                FocusRootGrid();
            }

            // A window opened empty takes its title from the first documents added to it.
            if (args.PropertyName == nameof(MainViewModel.FolderPath))
            {
                Title = FormatWindowTitle(ViewModel.FolderPath);
            }

            if (args.PropertyName == nameof(MainViewModel.Heard))
            {
                ShowHeard();
            }

            // Another document's text starts at its beginning, not at the last one's scroll offset.
            if (args.PropertyName == nameof(MainViewModel.SelectedDocument))
            {
                PreviewScrollViewer.ChangeView(null, 0, null, disableAnimation: true);
                _followedBlock = null;

                // Selected in the list too when the view model chose it (the first document at
                // launch), but never by replacing a multiple selection that already contains it.
                if (ViewModel.SelectedDocument is DocumentItem shown
                    && !DocumentsListView.SelectedItems.Contains(shown))
                {
                    DocumentsListView.SelectedItem = shown;
                }
            }
        };

        // Every right-click opens a new window, so the source folder leads the title to tell them
        // apart (app-conventions.md → Behaviour).
        string? folderPath = selection.FilePaths.Count > 0 ? Path.GetDirectoryName(selection.FilePaths[0]) : null;
        Title = FormatWindowTitle(folderPath);

        AboutDialog.ProductName = ResourceLoader.GetString("WindowTitle");
        AboutDialog.Description = ResourceLoader.GetString("AppDescriptionText");
        AboutDialog.LogDirectoryPath = AppLog.LogDirectoryPath;

        // Package.appxmanifest's Square44x44Logo only covers the Start tile/pinned-shortcut
        // icon and (when packaged) the taskbar — the running window's own titlebar icon needs
        // this explicit call regardless of packaging state, or it falls back to WinUI's
        // generic default icon.
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Microsoft.UI.WindowId windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd);
        Microsoft.UI.Windowing.AppWindow appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
        appWindow.SetIcon("Assets\\ClickToSpeech.ico");
        appWindow.Closing += AppWindow_Closing;

        TitleBarTheme.Follow(this, RootGrid);

        AppSettingsData settings = AppSettings.Load();
        ViewModel.Rate = settings.Rate;
        ViewModel.Pitch = settings.Pitch;
        ViewModel.CurrentSortOrder = settings.LastSortOrder;

        // Each combo box's SelectionChanged carries its option into the view model.
        FormatComboBox.SelectedIndex = (int)settings.OutputFormat;
        QualityComboBox.SelectedIndex = (int)settings.Quality;
        GroupingComboBox.SelectedIndex = (int)settings.Grouping;
        LocationComboBox.SelectedIndex = (int)settings.Location;
        NamingComboBox.SelectedIndex = (int)settings.Naming;

        Closed += (_, _) =>
        {
            _windowClosed = true;
            AppSettings.Save(CurrentSettings());
            ViewModel.ShutDown();

            // A prompt open as the window goes, with nothing unsaved to ask about. ShutDown has already
            // stopped its read, so the answer this gives it is ignored.
            PasswordDialog.Hide();
            _engines.Dispose();
        };

        _ = ViewModel.LoadVoicesAsync(settings.VoiceKey);
        if (selection.FilePaths.Count > 0 || selection.SkippedNames.Count > 0)
        {
            _ = ViewModel.LoadFilesAsync(selection.FilePaths, selection.SkippedNames);
        }
    }

    public MainViewModel ViewModel { get; }

    public void ShowError(string message) => Messages.Show(ErrorMessageKey, MessageSeverity.Error, message);

    // The text pane held its blocks still to stop a layout cycle (LayoutRoundPasses), so some may sit
    // a little out of place until it is scrolled.
    private void BlockStackLayout_BlocksHeld(object? sender, EventArgs e)
    {
        if (ViewModel.SelectedDocument is DocumentItem shown && _heldBlocksNotice.ShouldTell(shown))
        {
            Messages.Show(HeldBlocksMessageKey, MessageSeverity.Info, ResourceLoader.GetString("BlocksHeldMessage"));
        }
    }

    private void ShowSkipped(IReadOnlyList<SkippedItem> items)
    {
        string? text = SkippedMessage.Format(items, ResourceLoader.GetString);
        if (text is null)
        {
            Messages.Close(SkippedMessageKey);
        }
        else
        {
            Messages.Show(SkippedMessageKey, MessageSeverity.Warning, text);
        }
    }

    private AppSettingsData CurrentSettings() =>
        new(
            ViewModel.SelectedVoice is VoiceOption voice ? VoiceKeys.For(voice.Voice) : null,
            ViewModel.Rate,
            ViewModel.Pitch,
            ViewModel.CurrentSortOrder,
            ViewModel.OutputFormat,
            ViewModel.Quality,
            ViewModel.Grouping,
            ViewModel.Location,
            ViewModel.Naming);

    // Folder first, so it survives the taskbar truncating a long title.
    private static string FormatWindowTitle(string? folderPath)
    {
        string appTitle = ResourceLoader.GetString("WindowTitle");
        if (string.IsNullOrEmpty(folderPath))
        {
            return appTitle;
        }

        // GetFileName returns "" for a drive root such as D:\, so fall back to the path itself.
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
        return string.Format(
            ResourceLoader.GetString("WindowTitleWithFolderFormat"),
            folderName.Length > 0 ? folderName : folderPath,
            appTitle);
    }

    private async void AboutButton_Click(object sender, RoutedEventArgs e) => await ShowDialogAsync(AboutDialog);

    private void HelpButton_Click(object sender, RoutedEventArgs e) => ShowHelp();

    private void ShowHelp() => HelpWindow.Show(
        this,
        ResourceLoader.GetString("WindowTitle"),
        HelpTopics.Load(ResourceLoader.GetString, HelpTopicKeys.InOrder));

    private void OptionsHeaderButton_Click(object sender, RoutedEventArgs e)
    {
        _optionsExpanded = !_optionsExpanded;
        OptionsBody.Visibility = _optionsExpanded ? Visibility.Visible : Visibility.Collapsed;
        OptionsHeaderChevron.Glyph = _optionsExpanded ? "\uE70E" : "\uE70D";
    }

    // Each list's items are in its enum's order.
    private void FormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.OutputFormat = (AudioFormat)FormatComboBox.SelectedIndex;

    private void QualityComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Quality = (AudioQuality)QualityComboBox.SelectedIndex;

    private void GroupingComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Grouping = (OutputGrouping)GroupingComboBox.SelectedIndex;

    private void LocationComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Location = (OutputLocation)LocationComboBox.SelectedIndex;

    private void NamingComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.Naming = (FileNaming)NamingComboBox.SelectedIndex;

    private async void SaveButton_Click(object sender, RoutedEventArgs e) => await SaveThenOfferRatingAsync();

    private void CancelSaveButton_Click(object sender, RoutedEventArgs e) => _saveCancellation?.Cancel();

    // Only a save the user asked for directly, never the save-then-close path, where a Store dialog
    // would hold the closing window open. And only a clean one: a document that couldn't be read
    // or a voice that failed means this session let the user down, and the Store prompt must never reach
    // them then (MainViewModel.HadProblemsThisSession).
    private async Task SaveThenOfferRatingAsync()
    {
        bool hadProblems = ViewModel.HadProblemsThisSession();
        if (await SaveAsync() && !hadProblems)
        {
            await RatingPrompt.RequestOnceAsync(this);
        }
    }

    // True only when every file was written.
    private Task<bool> SaveAsync()
    {
        if (_saveTask is { IsCompleted: false } || !ViewModel.CanSave)
        {
            return Task.FromResult(false);
        }

        _saveTask = PickAndConvertAsync();
        return _saveTask;
    }

    private async Task<bool> PickAndConvertAsync()
    {
        IReadOnlyList<DocumentItem> documents = ViewModel.DocumentsToConvert();
        bool filePerDocument = ViewModel.Grouping == OutputGrouping.FilePerDocument && documents.Count > 1;
        bool ask = ViewModel.Location == OutputLocation.Ask;

        // Null with BesideDocuments: the view model places the files beside the documents.
        string? pickedPath = null;
        if (ask)
        {
            pickedPath = filePerDocument ? await PickFolderAsync() : await PickSaveFileAsync(documents);
            if (pickedPath is null)
            {
                return false;
            }
        }

        Messages.Close(SavedMessageKey);
        Messages.Close(ErrorMessageKey);
        using var cancellation = new CancellationTokenSource();
        _saveCancellation = cancellation;

        // A save disables most of the window, Save itself included, and the Cancel pressed during it
        // goes away with its row. Focus moves on to whatever is left and stays there, so it is put back.
        object? focused = FocusedElement();
        SaveResult result;
        try
        {
            result = filePerDocument
                ? await ViewModel.SaveFilePerDocumentAsync(pickedPath, cancellation.Token)
                : await ViewModel.SaveOneFileAsync(pickedPath, cancellation.Token);
        }
        finally
        {
            _saveCancellation = null;
        }

        if (focused is UIElement element && element != RootGrid)
        {
            element.Focus(FocusState.Programmatic);
        }
        else
        {
            FocusRootGrid();
        }

        if (result.Failure is not null && !result.WasCancelled)
        {
            AppLog.LogError("SaveAsync", result.Failure);
            ShowError(string.Format(ResourceLoader.GetString("SaveFailedFormat"), result.Failure.Message));
        }

        if (result.SavedPaths.Count == 0)
        {
            if (!filePerDocument && pickedPath is not null)
            {
                DeleteEmptySavePlaceholder(pickedPath);
            }

            return false;
        }

        ShowSaved(result);
        return result.Failure is null;
    }

    // The picker's own overwrite prompt covers an existing file, so the name it returns is used as
    // it is. A single document suggests its own name; several, a date stamp (OutputNaming).
    private async Task<string?> PickSaveFileAsync(IReadOnlyList<DocumentItem> documents)
    {
        string extension = ViewModel.Encoding.Extension;
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
            SettingsIdentifier = "SaveFile",
        };
        picker.FileTypeChoices.Add(
            ResourceLoader.GetString($"FileType{ViewModel.OutputFormat}Label"), new List<string> { extension });

        string desiredName = OutputNaming.OneFileStem(documents.Select(item => item.SourcePath).ToList()) + extension;
        string resolvedName = ViewModel.FolderPath is not null
            ? OutputNaming.ResolveCollision(ViewModel.FolderPath, desiredName)
            : desiredName;

        // SuggestedFileName excludes the extension; the picker adds it from FileTypeChoices.
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(resolvedName);

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        StorageFile? file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.MusicLibrary,
            SettingsIdentifier = "SaveFolder",
        };
        picker.FileTypeFilter.Add("*");

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        StorageFolder? folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    // FileSavePicker creates an empty file at a newly chosen path the moment the user picks it, so
    // a failed or cancelled save leaves that behind. Only an empty file is removed: a non-empty one
    // is audio the user chose to replace, which the save never touched (ClickTo: PDF).
    private static void DeleteEmptySavePlaceholder(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length == 0)
            {
                info.Delete();
            }
        }
        catch (IOException)
        {
            // An empty leftover is untidy but harmless.
        }
    }

    // "Saved", or "Stopped" when a save of several files ended early with some of them written.
    // Only called with at least one file saved.
    private void ShowSaved(SaveResult result)
    {
        string firstPath = result.SavedPaths[0];
        bool complete = result.Failure is null;
        string text = !complete
            ? string.Format(ResourceLoader.GetString("SaveStoppedFormat"), result.SavedPaths.Count, result.FileCount)
            : result.FileCount == 1
                ? string.Format(ResourceLoader.GetString("SaveDoneFileFormat"), Path.GetFileName(firstPath))
                : string.Format(ResourceLoader.GetString("SaveDoneFilesFormat"), result.FileCount);

        var showInFolder = new MessageAction(
            ResourceLoader.GetString("ShowInFolderLabel"),
            () => Process.Start("explorer.exe", $"/select,\"{firstPath}\""));

        // Open plays one file; for several, Show in folder is the way in.
        MessageAction[] actions = result.SavedPaths.Count == 1
            ?
            [
                new MessageAction(
                    ResourceLoader.GetString("OpenSavedFileLabel"),
                    () => Process.Start(new ProcessStartInfo(firstPath) { UseShellExecute = true })),
                showInFolder,
            ]
            : [showInFolder];
        Messages.Show(SavedMessageKey, complete ? MessageSeverity.Success : MessageSeverity.Info, text, actions);
    }

    private async void AppWindow_Closing(
        Microsoft.UI.Windowing.AppWindow sender,
        Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_closeConfirmed)
        {
            return;
        }

        if (!ViewModel.IsSaving && !ViewModel.HasUnsavedChanges)
        {
            return;
        }

        args.Cancel = true;

        // A close dialog can now wait behind a password prompt, and pressing X again while it does
        // must not line up a second one.
        if (_closeDialogPending)
        {
            return;
        }

        _closeDialogPending = true;
        try
        {
            if (ViewModel.IsSaving)
            {
                if (await ShowDialogAsync(StopConvertingDialog) == ContentDialogResult.Primary)
                {
                    // Waits for the save to delete its temp files before the window, and the engines
                    // it is speaking through, go.
                    _saveCancellation?.Cancel();
                    await _saveTask!;
                    CloseWithoutAsking();
                }

                return;
            }

            bool shouldClose = await ShowDialogAsync(CloseConfirmDialog) switch
            {
                ContentDialogResult.Primary => await SaveAsync(),
                ContentDialogResult.Secondary => true,
                _ => false,
            };

            if (shouldClose)
            {
                CloseWithoutAsking();
            }
        }
        finally
        {
            _closeDialogPending = false;
        }
    }

    // Only one ContentDialog can be open per window, and ShowAsync throws if another still is
    // (lessons.md). A password prompt can come up mid-load while a close dialog is open, and those can
    // be raised during a prompt, so each waits its turn here rather than hiding a dialog the user is
    // answering. About is the exception: it only shows information, so it is closed to make way, which
    // also hands over its turn. A dialog whose turn comes after the window has closed never opens.
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (dialog != AboutDialog)
        {
            AboutDialog.Hide();
        }

        await _dialogTurn.WaitAsync();
        try
        {
            // The first load starts in the constructor, so a PDF opened from Explorer can get here
            // before the window has a XamlRoot to show on.
            await _rootLoaded.Task;
            if (_windowClosed)
            {
                return ContentDialogResult.None;
            }

            dialog.XamlRoot = RootGrid.XamlRoot;
            bool nothingFocused = IsNothingFocused();
            ContentDialogResult result = await dialog.ShowAsync();

            // A real control gets focus back from the dialog by itself.
            if (nothingFocused)
            {
                FocusRootGrid();
            }

            return result;
        }
        finally
        {
            _dialogTurn.Release();
        }
    }

    private static bool IsInside(DependencyObject? element, DependencyObject container)
    {
        for (; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element == container)
            {
                return true;
            }
        }

        return false;
    }

    // XamlRoot is null until the window has loaded.
    private object? FocusedElement() =>
        RootGrid.XamlRoot is XamlRoot root ? FocusManager.GetFocusedElement(root) : null;

    // RootGrid counts as nothing: it only stands in for it (FocusRootGrid).
    private bool IsNothingFocused() => FocusedElement() is not { } focused || focused == RootGrid;

    // A message's Close button goes with its row, and focus would fall to Undo, where Enter would undo
    // rather than save. Moving on with Tab leaves the button in place, so it isn't caught here.
    private void Messages_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsInside(e.OriginalSource as DependencyObject, Messages))
        {
            FocusRootGrid();
        }
    }

    // Activated again with nothing focused, WinUI moves focus to the first tab stop, Undo, just after this
    // event: back from a file picker or the Help window, or after switching away and back. So the grid
    // takes it first. Checked again on the way back because a password prompt may have opened meanwhile,
    // and its box must keep focus. A control that had focus gets it back from WinUI.
    private void MainWindow_Activated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        if (_windowClosed)
        {
            return;
        }

        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            _nothingFocusedWhenDeactivated = IsNothingFocused();
        }
        else if (_nothingFocusedWhenDeactivated && IsNothingFocused())
        {
            FocusRootGrid();
        }
    }

    // Until the user touches the window nothing has focus, and Space and Enter come from RootGrid, so
    // they play and save (WindowKeys). A ContentDialog opened then has nothing to give focus back to and
    // closes onto the first tab stop, Undo, which keeps both keys. XAML can't go back to nothing focused,
    // so the grid takes focus itself: the keys come from the same source and it draws no rectangle. A
    // tab stop only for this call, or Tab would pass through an invisible stop and a click on empty
    // space would take focus from the control in use.
    private void FocusRootGrid()
    {
        if (_windowClosed)
        {
            return;
        }

        RootGrid.IsTabStop = true;
        RootGrid.Focus(FocusState.Programmatic);
        RootGrid.IsTabStop = false;
    }

    // The view model's prompt: null when the user skips. It asks for one PDF at a time, since this
    // writes to the one dialog. Nothing here keeps the password once it is returned.
    private async Task<string?> AskPasswordAsync(string fileName)
    {
        PasswordPromptText.Text = string.Format(ResourceLoader.GetString("PasswordPromptFormat"), fileName);
        PasswordInput.Password = "";
        ContentDialogResult result = await ShowDialogAsync(PasswordDialog);
        string password = PasswordInput.Password;
        PasswordInput.Password = "";
        return result == ContentDialogResult.Primary ? password : null;
    }

    private void CloseWithoutAsking()
    {
        _closeConfirmed = true;
        Close();
    }

    private async void AddDocumentsButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SettingsIdentifier = "AddDocumentsFolder",
        };
        foreach (string extension in DocumentReader.SupportedExtensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        IReadOnlyList<StorageFile> files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0)
        {
            return;
        }

        // The empty state's button goes as the list fills, and focus would fall to Undo, where Enter would
        // take back the add. Moved first, so a password prompt the add raises hands it back here too.
        if (sender == ChooseDocumentsButton)
        {
            FocusRootGrid();
        }

        await ViewModel.AddFilesAsync(files.Select(file => file.Path).ToList(), []);
    }

    // Only drags carrying files: the list's own reorder carries none, and keeps its own handling.
    // Refused while saving, so the pointer shows no drop rather than one that does nothing.
    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = ViewModel.CanEdit ? DataPackageOperation.Copy : DataPackageOperation.None;
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        e.Handled = true;
        IReadOnlyList<IStorageItem> items;
        DragOperationDeferral deferral = e.GetDeferral();
        try
        {
            items = await e.DataView.GetStorageItemsAsync();
        }
        finally
        {
            deferral.Complete();
        }

        // An item with no path on disk (a file inside a zip, a phone's photo) can't be read, so it
        // is reported by its name.
        await ViewModel.AddFilesAsync(
            items.Where(item => !string.IsNullOrEmpty(item.Path)).Select(item => item.Path).ToList(),
            items.Where(item => string.IsNullOrEmpty(item.Path)).Select(item => item.Name).ToList());
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e) => ViewModel.Undo();

    // The split button's main part repeats the last sort, as in ClickToSlideshow.
    private void SortButton_Click(SplitButton sender, SplitButtonClickEventArgs args) =>
        ApplySortAndPersist(ViewModel.CurrentSortOrder);

    private void SortByName_Click(object sender, RoutedEventArgs e) => ApplySortAndPersist(SortOrder.NameNatural);

    private void SortByDateModified_Click(object sender, RoutedEventArgs e) =>
        ApplySortAndPersist(SortOrder.DateModified);

    private void ReverseOrder_Click(object sender, RoutedEventArgs e) => ViewModel.ReverseOrder();

    private void ApplySortAndPersist(SortOrder order)
    {
        ViewModel.ApplySort(order);
        AppSettings.Save(CurrentSettings());
    }

    private void DocumentsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (DocumentItem item in e.RemovedItems.OfType<DocumentItem>())
        {
            item.IsSelected = false;
        }

        foreach (DocumentItem item in e.AddedItems.OfType<DocumentItem>())
        {
            item.IsSelected = true;
        }

        // The text pane shows the document just clicked, Ctrl-click included. Selecting many at
        // once (Ctrl+A, Shift-click) keeps the one shown if it is still selected.
        if (e.AddedItems is [DocumentItem clicked])
        {
            ViewModel.SelectedDocument = clicked;
        }
        else if (ViewModel.SelectedDocument is null
            || !DocumentsListView.SelectedItems.Contains(ViewModel.SelectedDocument))
        {
            ViewModel.SelectedDocument = DocumentsListView.SelectedItems.OfType<DocumentItem>().FirstOrDefault();
        }
    }

    private void RemoveDocumentButton_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is DocumentItem item)
        {
            ViewModel.RemoveSelected([item]);
        }
    }

    private async void PlayButton_Click(object sender, RoutedEventArgs e) => await ViewModel.PlayOrPauseAsync();

    private void StopButton_Click(object sender, RoutedEventArgs e) => ViewModel.StopPlayback();

    private async void PreviousParagraphButton_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.PreviousParagraphAsync();

    private async void NextParagraphButton_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.NextParagraphAsync();

    // A click anywhere in a block plays from it at once, playing or not. A drag to select text is no
    // tap. A click on the same block within the double-click time is ignored, so a double-click to
    // select a word starts playback once and never twice (decided 2026-10-29). Each such click moves
    // the window on, so a triple-click counts as one too.
    private async void BlocksRepeater_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (BlockIndexOf(e.OriginalSource as DependencyObject) is not int block)
        {
            return;
        }

        long now = Environment.TickCount64;
        bool repeat = block == _clickedBlock && now - _clickedAt <= _doubleClickMilliseconds;
        _clickedBlock = block;
        _clickedAt = now;
        if (!repeat)
        {
            await ViewModel.PlayFromParagraphAsync(block);
        }
    }

    // Enter or Space on a focused block plays from it, as on a button. Only on the block itself: on its
    // TextBlock, which takes focus once text is selected in it, Enter stays Save.
    private async void BlocksRepeater_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter or VirtualKey.Space && IsFocusedBlock(e.OriginalSource))
        {
            e.Handled = true;
            await ViewModel.PlayFromParagraphAsync(BlocksRepeater.GetElementIndex((UIElement)e.OriginalSource));
        }
    }

    private bool IsFocusedBlock(object source) =>
        source is UIElement element && BlocksRepeater.GetElementIndex(element) >= 0;

    // The index of the block holding source, or null outside every block.
    private int? BlockIndexOf(DependencyObject? source)
    {
        for (DependencyObject? element = source; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is UIElement child && VisualTreeHelper.GetParent(child) == BlocksRepeater)
            {
                int index = BlocksRepeater.GetElementIndex(child);
                return index >= 0 ? index : null;
            }
        }

        return null;
    }

    // A block coming into view as the pane scrolls may be a recycled one that was lit, or the heard one.
    private void BlocksRepeater_ElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element == _litBlock)
        {
            Unlight(_litBlock);
            _litBlock = null;
        }

        if (HeardInPane() is HeardText heard && heard.Block == args.Index && args.Element is Border block)
        {
            Light(block, heard);
        }
    }

    private void BlocksRepeater_ElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element == _litBlock)
        {
            Unlight(_litBlock);
            _litBlock = null;
        }
    }

    // The heard block and word lit if the pane shows them, and the block brought into view when
    // playback moves to another one, unless the user has just scrolled the pane.
    private void ShowHeard()
    {
        HeardText? heard = HeardInPane();
        Border? block = heard is HeardText shown ? BlocksRepeater.TryGetElement(shown.Block) as Border : null;
        if (block != _litBlock && _litBlock is not null)
        {
            Unlight(_litBlock);
        }

        _litBlock = block;
        if (heard is not HeardText playing)
        {
            _followedBlock = null;
            return;
        }

        if (block is not null)
        {
            Light(block, playing);
        }

        if (Environment.TickCount64 - _userScrolledAt <= FollowPauseMilliseconds)
        {
            return;
        }

        if (playing.Block != _followedBlock)
        {
            _followedBlock = playing.Block;
            _followedAt = Environment.TickCount64;
            BringBlockIntoView(playing.Block);
        }
        else if (block is not null && playing.WordLength > 0 && _userScrolledAt < _followedAt)
        {
            KeepWordInView((TextBlock)block.Child, playing);
        }
    }

    // In a paragraph taller than the pane (a narrow window, a 1500-character paragraph), the word read
    // would run off its bottom: once it does, its line goes to the top of the pane, as the block's did.
    private void KeepWordInView(TextBlock text, HeardText heard)
    {
        if (text.ContentStart.GetPositionAtOffset(heard.WordStart, LogicalDirection.Forward) is not TextPointer start)
        {
            return;
        }

        Windows.Foundation.Rect word = text.TransformToVisual(PreviewScrollViewer)
            .TransformBounds(start.GetCharacterRect(LogicalDirection.Forward));
        if (word.Top < 0 || word.Bottom > PreviewScrollViewer.ViewportHeight)
        {
            PreviewScrollViewer.ChangeView(null, PreviewScrollViewer.VerticalOffset + word.Top, null);
        }
    }

    private HeardText? HeardInPane() =>
        ViewModel.Heard is HeardText heard && heard.Document == ViewModel.SelectedDocument ? heard : null;

    // A new TextHighlighter each time: one already in TextHighlighters isn't redrawn when its Ranges
    // change. The word takes AccentButtonStyle's own keys, so it is Save's blue and text in every
    // theme, high contrast included.
    private static void Light(Border block, HeardText heard)
    {
        block.Background = (Brush)Application.Current.Resources["HeardParagraphBrush"];
        var text = (TextBlock)block.Child;
        text.TextHighlighters.Clear();
        if (heard.WordLength > 0)
        {
            text.TextHighlighters.Add(new TextHighlighter
            {
                Background = (Brush)Application.Current.Resources["AccentButtonBackground"],
                Foreground = (Brush)Application.Current.Resources["AccentButtonForeground"],
                Ranges = { new TextRange { StartIndex = heard.WordStart, Length = heard.WordLength } },
            });
        }
    }

    private static void Unlight(Border block)
    {
        block.Background = UnlitBrush;
        ((TextBlock)block.Child).TextHighlighters.Clear();
    }

    // To the top of the pane, like turning a page, but only when the block isn't already all in view.
    // The repeater virtualises, so a block far off is created first (ItemsRepeater's documented way).
    private void BringBlockIntoView(int index)
    {
        if (BlocksRepeater.TryGetElement(index) is UIElement realised && IsAllInView(realised))
        {
            return;
        }

        BlocksRepeater.GetOrCreateElement(index).StartBringIntoView(
            new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = true });
    }

    private bool IsAllInView(UIElement element)
    {
        Windows.Foundation.Rect bounds = element.TransformToVisual(PreviewScrollViewer)
            .TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualSize.X, element.ActualSize.Y));
        return element.ActualSize.Y > 0 && bounds.Top >= 0 && bounds.Bottom <= PreviewScrollViewer.ViewportHeight;
    }

    private void NoteUserScrolled() => _userScrolledAt = Environment.TickCount64;

    private void PreviewScrollViewer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        for (var element = e.OriginalSource as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is ScrollBar)
            {
                NoteUserScrolled();
                return;
            }
        }
    }

    // The arrow keys count: they move focus between blocks, which scrolls the pane to the focused one.
    private void PreviewScrollViewer_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.PageUp or VirtualKey.PageDown
            or VirtualKey.Home or VirtualKey.End)
        {
            NoteUserScrolled();
        }
    }

    private async void GetMoreVoicesLink_Click(object sender, RoutedEventArgs e) =>
        await Launcher.LaunchUriAsync(new Uri("ms-settings:speech"));

    private void DocumentsListView_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        var selected = DocumentsListView.SelectedItems.OfType<DocumentItem>().ToList();

        // A vertical list moves with Up/Down; Left/Right are kept so the family's Ctrl+←/→ works too.
        switch (e.Key)
        {
            case VirtualKey.Up or VirtualKey.Left when ctrl:
                ViewModel.MoveSelected(selected, -1);
                e.Handled = true;
                break;

            case VirtualKey.Down or VirtualKey.Right when ctrl:
                ViewModel.MoveSelected(selected, 1);
                e.Handled = true;
                break;

            case VirtualKey.Delete:
                ViewModel.RemoveSelected(selected);
                e.Handled = true;
                break;

            case VirtualKey.A when ctrl:
                DocumentsListView.SelectAll();
                e.Handled = true;
                break;
        }
    }

    // Undo works wherever focus is, not only in the list, and so do Enter for Save (spec §0.3) and Space
    // for Play and Pause, each where no focused element uses the key itself (WindowKeys).
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // A password holds spaces, and its box has its own Ctrl+Z.
        if (e.OriginalSource is TextBox or PasswordBox)
        {
            return;
        }

        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Z && ctrl)
        {
            // Not from a dialog's buttons: an undo under an open prompt could take its PDF away.
            if (_dialogTurn.CurrentCount > 0)
            {
                ViewModel.Undo();
            }

            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter && WindowKeys.EnterSaves(KeySourceOf(e.OriginalSource), IsPopupOpen()))
        {
            e.Handled = true;
            _ = SaveThenOfferRatingAsync();
        }
        else if (e.Key == VirtualKey.Space && WindowKeys.SpacePlays(KeySourceOf(e.OriginalSource), IsPopupOpen()))
        {
            // Held down, it repeats; one press is one toggle.
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown)
            {
                _ = ViewModel.PlayOrPauseAsync();
            }
        }
    }

    // Space plays only from a source listed here as Inert: anything else is Unrecognised and keeps
    // Space, so a control added later that uses Space (a toggle switch, a text box) doesn't also toggle
    // playback. A new control must be listed here, as Inert only if it does nothing on Space or Enter.
    private KeySource KeySourceOf(object source) => source switch
    {
        _ when IsFocusedBlock(source) => KeySource.PaneBlock,
        ButtonBase or SplitButton => KeySource.Button,
        ComboBox => KeySource.ComboBox,
        SelectorItem or ListViewBase => KeySource.ListItem,
        Slider or ScrollViewer or TextBlock or Panel or Border => KeySource.Inert,
        _ => KeySource.Unrecognised,
    };

    private bool IsPopupOpen() => VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot).Count > 0;
}
