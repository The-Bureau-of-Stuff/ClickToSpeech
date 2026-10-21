using ClickToSpeech.Core.Documents;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClickToSpeech.App.Converters;

// The preview pane sets headings apart from paragraphs, so the structure the audio will pause on
// can be checked by eye.
public sealed partial class BlockTemplateSelector : DataTemplateSelector
{
    public DataTemplate? HeadingTemplate { get; set; }

    public DataTemplate? ParagraphTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is DocumentBlock { Kind: BlockKind.Heading } ? HeadingTemplate : ParagraphTemplate;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) =>
        SelectTemplateCore(item);
}
