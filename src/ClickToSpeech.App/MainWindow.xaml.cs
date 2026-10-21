using Bureau.Common;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.State;
using ClickToSpeech.App.ViewModels;
using ClickToSpeech.Core.Documents;
using ClickToSpeech.Core.Voices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;

namespace ClickToSpeech.App;

public sealed partial class MainWindow : Window
{
    private static readonly ResourceLoader ResourceLoader = new();

    private readonly SpeechEngines _engines = new();

    private bool _optionsExpanded;

    public MainWindow(LaunchSelection selection)
    {
        InitializeComponent();
        ViewModel = new MainViewModel(DispatcherQueue, _engines);
        RootGrid.DataContext = ViewModel;

        // ListView handles arrow keys (and Ctrl+arrows) itself and marks them handled before a
        // KeyDown attribute's handler sees them (Bureau.Common lessons.md → Routed events).
        DocumentsListView.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(DocumentsListView_KeyDown), true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), true);

        // Another document's text starts at its beginning, not at the last one's scroll offset.
        ViewModel.PropertyChanged += (_, args) =>
        {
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
        Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId).SetIcon("Assets\\ClickToSpeech.ico");

        TitleBarTheme.Follow(this, RootGrid);

        AppSettingsData settings = AppSettings.Load();
        ViewModel.Rate = settings.Rate;
        ViewModel.Pitch = settings.Pitch;
        ViewModel.CurrentSortOrder = settings.LastSortOrder;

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

    public void ShowError(string message) => ViewModel.ErrorMessage = message;

    private AppSettingsData CurrentSettings() =>
        new(
            ViewModel.SelectedVoice is VoiceOption voice ? VoiceKeys.For(voice.Voice) : null,
            ViewModel.Rate,
            ViewModel.Pitch,
            ViewModel.CurrentSortOrder);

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

        // A window opened empty takes its title from the first documents added to it.
        bool hadFolder = ViewModel.FolderPath is not null;
        Task adding = ViewModel.AddFilesAsync(files.Select(file => file.Path).ToList());
        if (!hadFolder)
        {
            Title = FormatWindowTitle(ViewModel.FolderPath);
        }

        await adding;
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

    private async void PreviewButton_Click(object sender, RoutedEventArgs e) => await ViewModel.TogglePreviewAsync();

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

    // Undo works wherever focus is, not only in the list.
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Z && ctrl)
        {
            ViewModel.Undo();
            e.Handled = true;
        }
    }
}
