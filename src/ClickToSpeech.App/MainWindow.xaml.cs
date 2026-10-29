using System.Diagnostics;
using Bureau.Common;
using Bureau.Common.Messages;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Audio;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;

namespace ClickToSpeech.App;

public sealed partial class MainWindow : Window
{
    private static readonly ResourceLoader ResourceLoader = new();

    // One message bar row per kind: a second error replaces the first rather than piling up.
    private const string SkippedMessageKey = "skipped";
    private const string SavedMessageKey = "saved";
    private const string ErrorMessageKey = "error";

    private readonly SpeechEngines _engines = new();

    private bool _optionsExpanded;

    // Set from the moment Save is pressed, picker included, so Enter can't start a second save.
    private Task<bool>? _saveTask;
    private CancellationTokenSource? _saveCancellation;

    // Set once the user has answered a close prompt, so the Close() that follows isn't asked again.
    private bool _closeConfirmed;

    public MainWindow(LaunchSelection selection)
    {
        InitializeComponent();
        ViewModel = new MainViewModel(DispatcherQueue, _engines);
        RootGrid.DataContext = ViewModel;

        // ListView handles arrow keys (and Ctrl+arrows) itself and marks them handled before a
        // KeyDown attribute's handler sees them (Bureau.Common lessons.md → Routed events).
        DocumentsListView.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(DocumentsListView_KeyDown), true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), true);

        // Handled events too: the ListView handles drags over itself for its own reordering, and
        // refused files dragged from Explorer onto it.
        RootGrid.AddHandler(UIElement.DragOverEvent, new DragEventHandler(RootGrid_DragOver), true);
        RootGrid.AddHandler(UIElement.DropEvent, new DragEventHandler(RootGrid_Drop), true);

        ViewModel.ErrorReported += (_, message) => ShowError(message);
        ViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.SkippedItems))
            {
                ShowSkipped(ViewModel.SkippedItems);
            }

            // A window opened empty takes its title from the first documents added to it.
            if (args.PropertyName == nameof(MainViewModel.FolderPath))
            {
                Title = FormatWindowTitle(ViewModel.FolderPath);
            }

            // Another document's text starts at its beginning, not at the last one's scroll offset.
            if (args.PropertyName == nameof(MainViewModel.SelectedDocument))
            {
                PreviewScrollViewer.ChangeView(null, 0, null, disableAnimation: true);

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
            AppSettings.Save(CurrentSettings());
            ViewModel.ShutDown();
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

    private async void AboutButton_Click(object sender, RoutedEventArgs e)
    {
        AboutDialog.XamlRoot = RootGrid.XamlRoot;
        await AboutDialog.ShowAsync();
    }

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
    // or a file skipped means this session let the user down, and the Store prompt must never reach
    // them then (MainViewModel.HasLoadProblems).
    private async Task SaveThenOfferRatingAsync()
    {
        bool hadProblems = ViewModel.HasLoadProblems();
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

        if (ViewModel.IsSaving)
        {
            args.Cancel = true;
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

        if (!ViewModel.HasUnsavedChanges)
        {
            return;
        }

        args.Cancel = true;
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

    // Only one ContentDialog can be open per window; ShowAsync throws if About is still up.
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        AboutDialog.Hide();
        dialog.XamlRoot = RootGrid.XamlRoot;
        return await dialog.ShowAsync();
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

        await ViewModel.AddFilesAsync(files.Select(file => file.Path).ToList(), []);
    }

    // Only drags carrying files: the list's own reorder carries none, and keeps its own handling.
    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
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

    // Undo works wherever focus is, not only in the list, and so does Enter for Save (spec §0.3).
    // Enter is left alone on a button or a combo box, which act on it themselves (it would start
    // playing and a save at once), and while a dialog, menu or drop-down is open.
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Z && ctrl)
        {
            ViewModel.Undo();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter
            && e.OriginalSource is not (ButtonBase or ComboBox)
            && VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot).Count == 0)
        {
            e.Handled = true;
            _ = SaveThenOfferRatingAsync();
        }
    }
}
