namespace ClickToSpeech.App.State;

// Spec §4.5's options panel, beside Core's AudioFormat and AudioQuality. Each is remembered
// between sessions in AppSettingsData.

public enum OutputGrouping
{
    OneFile,
    FilePerDocument,
}

// Ask opens the Save picker for one file and a folder picker for one per document. BesideDocuments
// asks nothing: one file goes in the first document's folder, one per document beside each source.
public enum OutputLocation
{
    Ask,
    BesideDocuments,
}

// For one file per document; the name of a single file is the user's, in the Save picker.
// Numbered keeps the list's order on a phone or in a car, which play files by name.
public enum FileNaming
{
    DocumentName,
    Numbered,
}
