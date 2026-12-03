using System.Windows.Markup;

namespace Idm.App.Resources;

/// <summary>XAML markup for <see cref="UiText.Get"/>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension : MarkupExtension
{
    /// <summary>Creates an extension with an empty key.</summary>
    public TextExtension()
    {
    }

    /// <summary>Creates an extension for <paramref name="key"/>.</summary>
    public TextExtension(string key)
    {
        Key = key;
    }

    /// <summary>Resource key, such as <c>Main.Add</c>.</summary>
    public string Key { get; set; } = "";

    /// <summary>Resolves <see cref="Key"/> to Arabic, then English.</summary>
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return UiText.Get(Key);
    }
}
