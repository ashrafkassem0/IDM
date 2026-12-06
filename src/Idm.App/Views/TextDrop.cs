using System.Windows;

namespace Idm.App.Views;

/// <summary>
/// Text carried by a drag-and-drop operation.
/// This type does not create a download.
/// </summary>
public static class TextDrop
{
    /// <summary>
    /// Allows a copy when <paramref name="args"/> carries text.
    /// </summary>
    public static void ApplyEffects(DragEventArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        args.Effects = Read(args.Data) is null ? DragDropEffects.None : DragDropEffects.Copy;
        args.Handled = true;
    }

    /// <summary>
    /// Returns Unicode text, then ANSI text. An empty payload is ignored.
    /// </summary>
    public static string? Read(IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.GetDataPresent(DataFormats.UnicodeText)
            && data.GetData(DataFormats.UnicodeText) is string unicode
            && unicode.Length > 0)
        {
            return unicode;
        }

        if (data.GetDataPresent(DataFormats.Text)
            && data.GetData(DataFormats.Text) is string text
            && text.Length > 0)
        {
            return text;
        }

        return null;
    }
}
