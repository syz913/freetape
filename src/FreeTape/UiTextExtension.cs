using Avalonia.Markup.Xaml;

namespace FreeTape;

public sealed class UiTextExtension(string english) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.Text(english);
}
