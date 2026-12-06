namespace Idm.App.ViewModels;

/// <summary>
/// Segoe MDL2 glyphs for a category row.
/// The glyph follows the category extensions. An empty list uses the folder glyph.
/// </summary>
public static class CategoryGlyph
{
    /// <summary>Folder, used for every download and for a category with no known extension.</summary>
    public const string Folder = "\uE8B7";

    /// <summary>Compressed archives.</summary>
    public const string Package = "\uE7B8";

    /// <summary>Documents.</summary>
    public const string Document = "\uE8A5";

    /// <summary>Audio.</summary>
    public const string Music = "\uEC4F";

    /// <summary>Programs.</summary>
    public const string Program = "\uE943";

    /// <summary>Video.</summary>
    public const string Video = "\uE714";

    /// <summary>Unfinished downloads.</summary>
    public const string Download = "\uE896";

    /// <summary>Finished downloads.</summary>
    public const string Check = "\uE73E";

    private static readonly HashSet<string> Compressed = new(StringComparer.OrdinalIgnoreCase)
    {
        "zip", "rar", "7z", "arj", "gz", "tar",
    };

    private static readonly HashSet<string> Documents = new(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "csv",
    };

    private static readonly HashSet<string> MusicExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "wav", "flac", "aac", "ogg", "m4a", "wma",
    };

    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "msi", "msix", "apk",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "mpg", "mpeg",
    };

    /// <summary>Glyph for <paramref name="extensions"/>. The first recognized extension wins.</summary>
    public static string ForExtensions(IReadOnlyList<string>? extensions)
    {
        if (extensions is null)
        {
            return Folder;
        }

        foreach (var raw in extensions)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var extension = raw.Trim().TrimStart('.');
            if (Compressed.Contains(extension))
            {
                return Package;
            }

            if (Documents.Contains(extension))
            {
                return Document;
            }

            if (MusicExtensions.Contains(extension))
            {
                return Music;
            }

            if (Programs.Contains(extension))
            {
                return Program;
            }

            if (VideoExtensions.Contains(extension))
            {
                return Video;
            }
        }

        return Folder;
    }
}
