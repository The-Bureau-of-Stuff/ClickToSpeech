using ClickToSpeech.App.State;

namespace ClickToSpeech.App.Tests;

public sealed class WindowKeysTests
{
    [Fact]
    public void SpacePlays_WithFocusOnNothingThatUsesIt() =>
        Assert.True(WindowKeys.SpacePlays(KeySource.Inert, popupOpen: false));

    // A control the window doesn't know might use Space itself (a toggle switch, a text box), so it
    // keeps it; Enter still saves there as before.
    [Fact]
    public void SpacePlays_NotOnAnUnrecognisedElement() =>
        Assert.False(WindowKeys.SpacePlays(KeySource.Unrecognised, popupOpen: false));

    [Fact]
    public void EnterSaves_OnAnUnrecognisedElement() =>
        Assert.True(WindowKeys.EnterSaves(KeySource.Unrecognised, popupOpen: false));

    // A focused button presses on Space, a list item selects, a combo box opens and a pane block plays
    // from itself: toggling as well would do two things at once.
    [Theory]
    [InlineData(KeySource.Button)]
    [InlineData(KeySource.ComboBox)]
    [InlineData(KeySource.ListItem)]
    [InlineData(KeySource.PaneBlock)]
    public void SpacePlays_NotOnAnElementThatUsesSpace(KeySource source) =>
        Assert.False(WindowKeys.SpacePlays(source, popupOpen: false));

    [Fact]
    public void SpacePlays_NotWhileAPopupIsOpen() =>
        Assert.False(WindowKeys.SpacePlays(KeySource.Inert, popupOpen: true));

    // The list doesn't act on Enter, so Enter there still saves, while Space there selects.
    [Fact]
    public void EnterSaves_OnAListItem() =>
        Assert.True(WindowKeys.EnterSaves(KeySource.ListItem, popupOpen: false));

    [Theory]
    [InlineData(KeySource.Button)]
    [InlineData(KeySource.ComboBox)]
    [InlineData(KeySource.PaneBlock)]
    public void EnterSaves_NotOnAnElementThatUsesEnter(KeySource source) =>
        Assert.False(WindowKeys.EnterSaves(source, popupOpen: false));
}
