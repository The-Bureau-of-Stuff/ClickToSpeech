using Bureau.Common.Help;

namespace ClickToSpeech.App.Tests;

// HelpTopics.Load leaves out a topic whose strings are missing, so a mistyped key would vanish from
// Help without an error. These load the real keys against the app's resw.
public class HelpTopicKeysTests
{
    private static readonly Lazy<Dictionary<string, string>> Strings = new(AppResw.Load);

    // MRT Core's GetString returns "" for a key it can't find, so the lookup does the same.
    private static string Lookup(string key) => Strings.Value.TryGetValue(key, out string? value) ? value : "";

    [Fact]
    public void EveryTopicKey_LoadsATopic()
    {
        IReadOnlyList<HelpTopic> topics = HelpTopics.Load(Lookup, HelpTopicKeys.InOrder);

        Assert.Equal(
            HelpTopicKeys.InOrder.Select(key => Strings.Value[key + "Title"]),
            topics.Select(topic => topic.Title));
    }

    [Fact]
    public void TopicKeys_AreDistinct()
    {
        Assert.Equal(HelpTopicKeys.InOrder.Count, HelpTopicKeys.InOrder.Distinct().Count());
    }

    [Fact]
    public void EveryHelpStringInTheResw_BelongsToATopic()
    {
        var expected = HelpTopicKeys.InOrder.SelectMany(key => new[] { key + "Title", key + "Body" }).ToHashSet();

        Assert.Empty(Strings.Value.Keys.Where(key => key.StartsWith("Help", StringComparison.Ordinal) && !expected.Contains(key)));
    }

    // The window draws "keys | action" lines as a key-cap table; a bar without its spaces stays prose.
    [Fact]
    public void KeyboardTopic_WritesEveryBarAsATableRow()
    {
        string[] lines = Strings.Value["HelpKeyboardBody"].ReplaceLineEndings("\n").Split('\n');

        Assert.All(lines.Where(line => line.Contains('|')), line => Assert.Contains(" | ", line));
    }

    [Theory]
    [InlineData("F1")]
    [InlineData("Space")]
    [InlineData("Enter")]
    [InlineData("Ctrl+Z")]
    [InlineData("Delete")]
    public void KeyboardTopic_HasARowForTheKey(string keys)
    {
        string[] lines = Strings.Value["HelpKeyboardBody"].ReplaceLineEndings("\n").Split('\n');

        Assert.Contains(lines, line => line.StartsWith(keys + " | ", StringComparison.Ordinal));
    }
}
