using ClickToSpeech.App.Diagnostics;
using ClickToSpeech.App.State;
using ClickToSpeech.Core;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;

namespace ClickToSpeech.App;

public partial class App : Application
{
    private static readonly ResourceLoader ResourceLoader = new();

    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        AppLog.PruneOldLogs();

        // A day is far longer than any conversion, and another window may be converting now.
        AppTempFolder.PruneStale(TimeSpan.FromDays(1));

        UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
    }

    // Fires on the UI thread for XAML/binding/most app-code exceptions. Handled = true keeps the
    // process alive rather than terminating immediately — losing a document list and its voice
    // settings to a silent crash from one bad code path is worse than surfacing a message and
    // letting the user keep going. AppDomain's handler below covers the case where that trade-off
    // isn't available at all.
    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLog.LogError("UnhandledException", e.Exception);
        e.Handled = true;

        // Before the window exists there is nothing to keep going in: staying alive would leave a
        // headless process behind every failed right-click, with no way for the user to close it.
        if (_window is null)
        {
            Exit();
            return;
        }

        try
        {
            _window.ShowError(ResourceLoader.GetString("UnexpectedErrorMessage"));
        }
        catch (Exception)
        {
            // Best-effort — the log write above already captured what matters.
        }
    }

    // Background-thread exceptions land here instead — by the time this fires the process is
    // already terminating (IsTerminating is true in practice on .NET), so this is purely
    // "log before you die", not a place to attempt any UI recovery.
    private void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            AppLog.LogError("AppDomainUnhandledException", ex);
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Command-line args come through Environment, not LaunchActivatedEventArgs, both unpackaged
        // and when the shell extension activates the package by AUMID. args[0] is the exe path.
        LaunchSelection selection = LaunchSelection.ReadAndDeleteFromArgs(Environment.GetCommandLineArgs()[1..]);

        foreach (Exception failure in selection.ReadFailures)
        {
            AppLog.LogError("ReadLaunchTempFile", failure);
        }

        _window = new MainWindow(selection);
        if (selection.ListUnreadable)
        {
            _window.ShowError(ResourceLoader.GetString("LaunchListUnreadableMessage"));
        }

        _window.Activate();
    }
}
