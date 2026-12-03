namespace Idm.App.Themes;

/// <summary>
/// Brush keys shared by the light and dark dictionaries.
/// The dictionaries use these strings. The segment bar and the windows read them as dynamic resources.
/// </summary>
public static class ThemeKeys
{
    /// <summary>Primary surface behind the window text.</summary>
    public const string Surface = "Theme.Surface";

    /// <summary>Primary text drawn on <see cref="Surface"/>.</summary>
    public const string Text = "Theme.Text";

    /// <summary>Pink start of a segment.</summary>
    public const string SegmentStart = "Theme.SegmentStart";

    /// <summary>Blue bytes already received.</summary>
    public const string SegmentReceived = "Theme.SegmentReceived";

    /// <summary>Part of a segment that has not been received.</summary>
    public const string SegmentRemaining = "Theme.SegmentRemaining";

    /// <summary>Outline around the segment bar.</summary>
    public const string SegmentBorder = "Theme.SegmentBorder";
}
