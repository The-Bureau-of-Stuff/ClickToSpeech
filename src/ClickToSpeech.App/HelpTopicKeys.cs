namespace ClickToSpeech.App;

// The Help window's topics, in the order it lists them. Each key names two strings in
// Resources.resw, "<key>Title" and "<key>Body". Kept off MainWindow so a test can read them
// without starting WinUI (app-conventions.md → Help).
public static class HelpTopicKeys
{
    public static readonly IReadOnlyList<string> InOrder =
    [
        "HelpGettingStarted",
        "HelpCheckingText",
        "HelpScannedPdfs",
        "HelpPasswordPdfs",
        "HelpDocumentList",
        "HelpChoosingVoice",
        "HelpListening",
        "HelpMoreVoices",
        "HelpLengthEstimate",
        "HelpSaving",
        "HelpProgress",
        "HelpTroubleshooting",
        "HelpPrivacy",
        "HelpKeyboard",
    ];
}
