using System.Windows.Markup;

namespace Andromedock.App;

/// <summary>Text der Oberfläche in der gewählten Sprache: Text="{t:T 'Spiel schließen'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string german) : MarkupExtension
{
    [ConstructorArgument("german")]
    public string German { get; set; } = german;

    public override object ProvideValue(IServiceProvider services) => Core.Texts.T(German);
}
