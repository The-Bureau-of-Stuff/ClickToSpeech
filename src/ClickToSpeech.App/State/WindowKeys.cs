namespace ClickToSpeech.App.State;

// Where a key press comes from, as far as the window's own keys care: an element that acts on Enter or
// Space itself must keep them. A split button counts as a button, as its own keys press it.
public enum KeySource
{
    Other,
    Button,
    ComboBox,
    ListItem,
    PaneBlock,
}

// Enter saves (spec §0.3) and Space plays or pauses (Gavin 2026-10-29) wherever focus is, except on an
// element that uses the key itself and while a dialog, menu or drop-down is open. A focused block of
// the text pane plays from itself on either key.
public static class WindowKeys
{
    public static bool EnterSaves(KeySource source, bool popupOpen) =>
        !popupOpen && source is not (KeySource.Button or KeySource.ComboBox or KeySource.PaneBlock);

    // Unlike Enter, Space on a list item selects it.
    public static bool SpacePlays(KeySource source, bool popupOpen) =>
        !popupOpen && source == KeySource.Other;
}
