namespace ClickToSpeech.App.State;

public enum SkipReason
{
    // Not a document the app reads, a folder with none inside, or a list row that couldn't be read.
    CantBeRead,

    // Already in the list, or repeated within the same add.
    AlreadyAdded,

    // A protected PDF left out of the list: no password came, or the one given didn't open it.
    NoPasswordGiven,
    WrongPassword,

    // A PDF with no text that Windows can't open to recognise, whatever the password.
    UnsupportedEncryption,
}

public readonly record struct SkippedItem(string Name, SkipReason Reason);

// The skipped row of the message bar. One item and many are separate strings rather than a
// "(s)" or a plural built in code, so each reads naturally and a translation can word both.
public static class SkippedMessage
{
    // getString is AppStrings.Get in the app; the tests pass the .resw's own values, since
    // ResourceLoader throws under the test host.
    public static string? Format(IReadOnlyList<SkippedItem> items, Func<string, string> getString)
    {
        if (items.Count == 0)
        {
            return null;
        }

        if (items is [{ Reason: SkipReason.AlreadyAdded } alreadyAdded])
        {
            return string.Format(getString("SkippedAlreadyAddedOneFormat"), alreadyAdded.Name);
        }

        if (items is [SkippedItem only])
        {
            return string.Format(getString("SkippedOneFormat"), Entry(only, getString));
        }

        string names = string.Join(", ", items.Select(item => Entry(item, getString)));
        return string.Format(getString("SkippedManyFormat"), items.Count, names);
    }

    private static string Entry(SkippedItem item, Func<string, string> getString) => item.Reason switch
    {
        SkipReason.AlreadyAdded => string.Format(getString("SkippedAlreadyAddedItemFormat"), item.Name),
        SkipReason.NoPasswordGiven => string.Format(getString("SkippedNoPasswordFormat"), item.Name),
        SkipReason.WrongPassword => string.Format(getString("SkippedWrongPasswordFormat"), item.Name),
        SkipReason.UnsupportedEncryption => string.Format(getString("SkippedUnsupportedEncryptionFormat"), item.Name),
        _ => item.Name,
    };
}
