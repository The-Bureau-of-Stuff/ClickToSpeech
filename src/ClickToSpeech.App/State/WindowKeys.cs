namespace ClickToSpeech.App.State;

// Where a key press comes from, as far as the window's own keys care: an element that acts on Enter or
// Space itself must keep them. A split button counts as a button, as its own keys press it.
public enum KeySource
{
    // Known to do nothing on Space or Enter: a slider, the text pane, the window's own panels.
    Inert,
    Button,
    ComboBox,
    ListItem,
    PaneBlock,

    // Any element the window doesn't list (MainWindow.KeySourceOf).
    Unrecognised,
}

// Enter saves (spec §0.3) and Space plays or pauses (Gavin 2026-10-29) wherever focus is, except on an
// element that uses the key itself and while a dialog, menu or drop-down is open. A focused block of
// the text pane plays from itself on either key.
public static class WindowKeys
{
    public static bool EnterSaves(KeySource source, bool popupOpen) =>
        !popupOpen && source is not (KeySource.Button or KeySource.ComboBox or KeySource.PaneBlock);

    // Unlike Enter, Space on a list item selects it. An unrecognised element keeps Space, so a control
    // that uses it is never toggled over as well (Gavin 2026-10-31).
    public static bool SpacePlays(KeySource source, bool popupOpen) =>
        !popupOpen && source == KeySource.Inert;
}
