using Bureau.Common;
using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.State;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;

namespace ClickToSpeech.App;

public sealed partial class MainWindow : Window
{
    private static readonly ResourceLoader ResourceLoader = new();

    private bool _optionsExpanded;

    public MainWindow(LaunchSelection selection)
    {
        InitializeComponent();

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

        // Items the shell extension left out (unsupported types, folders with no documents). The
        // .skipped file is already deleted, so this bar is the only record the user gets.
        if (selection.SkippedNames.Count > 0)
        {
            SkippedFilesInfoBar.Message = string.Format(
                ResourceLoader.GetString("SkippedFilesFormat"), selection.SkippedNames.Count, string.Join(", ", selection.SkippedNames));
            SkippedFilesInfoBar.IsOpen = true;
        }
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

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
}
