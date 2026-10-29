namespace ClickToSpeech.App.State;

public enum SkipReason
{
    // Not a document the app reads, a folder with none inside, or a list row that couldn't be read.
    CantBeRead,

    // Already in the list, or repeated within the same add.
    AlreadyAdded,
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

        if (items is [SkippedItem only])
        {
            string key = only.Reason == SkipReason.AlreadyAdded ? "SkippedAlreadyAddedOneFormat" : "SkippedOneFormat";
            return string.Format(getString(key), only.Name);
        }

        string alreadyAdded = getString("SkippedAlreadyAddedItemFormat");
        string names = string.Join(
            ", ",
            items.Select(item => item.Reason == SkipReason.AlreadyAdded ? string.Format(alreadyAdded, item.Name) : item.Name));
        return string.Format(getString("SkippedManyFormat"), items.Count, names);
    }
}
