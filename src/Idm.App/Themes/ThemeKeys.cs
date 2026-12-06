namespace Idm.App.Themes;

/// <summary>
/// Brush keys shared by the light and dark dictionaries.
/// The dictionaries use these strings. The segment bar and the windows read them as dynamic resources.
/// </summary>
public static class ThemeKeys
{
    /// <summary>Page behind the studio shell.</summary>
    public const string Background = "Theme.Background";

    /// <summary>Primary surface behind the window text.</summary>
    public const string Surface = "Theme.Surface";

    /// <summary>Card fill inside the shell.</summary>
    public const string Card = "Theme.Card";

    /// <summary>Hover and raised fill.</summary>
    public const string Elevated = "Theme.Elevated";

    /// <summary>Hairline between shell regions.</summary>
    public const string Border = "Theme.Border";

    /// <summary>Primary text drawn on <see cref="Surface"/>.</summary>
    public const string Text = "Theme.Text";

    /// <summary>Secondary text on <see cref="Surface"/>.</summary>
    public const string TextSecondary = "Theme.TextSecondary";

    /// <summary>Coral action fill.</summary>
    public const string Action = "Theme.Action";

    /// <summary>Coral action fill while the pointer is over it.</summary>
    public const string ActionHover = "Theme.ActionHover";

    /// <summary>Text drawn on <see cref="Action"/>.</summary>
    public const string ActionInk = "Theme.ActionInk";

    /// <summary>Sky accent for speed and resume.</summary>
    public const string Sky = "Theme.Sky";

    /// <summary>Amber accent for pause.</summary>
    public const string Amber = "Theme.Amber";

    /// <summary>Danger accent for delete and close.</summary>
    public const string Danger = "Theme.Danger";

    /// <summary>Soft danger fill behind a hovered danger control.</summary>
    public const string DangerSoft = "Theme.DangerSoft";

    /// <summary>Indigo accent.</summary>
    public const string Indigo = "Theme.Indigo";

    /// <summary>Soft sky fill behind the connection badge.</summary>
    public const string SkySoft = "Theme.SkySoft";

    /// <summary>Soft amber fill.</summary>
    public const string AmberSoft = "Theme.AmberSoft";

    /// <summary>Soft indigo fill behind a scheduled badge.</summary>
    public const string IndigoSoft = "Theme.IndigoSoft";

    /// <summary>Corner radius for cards, as a <c>CornerRadius</c> resource.</summary>
    public const string RadiusCard = "Theme.Radius.Card";

    /// <summary>Corner radius for small controls, as a <c>CornerRadius</c> resource.</summary>
    public const string RadiusSmall = "Theme.Radius.Small";

    /// <summary>Pink start of a segment.</summary>
    public const string SegmentStart = "Theme.SegmentStart";

    /// <summary>Blue bytes already received.</summary>
    public const string SegmentReceived = "Theme.SegmentReceived";

    /// <summary>Part of a segment that has not been received.</summary>
    public const string SegmentRemaining = "Theme.SegmentRemaining";

    /// <summary>Outline around the segment bar.</summary>
    public const string SegmentBorder = "Theme.SegmentBorder";
}
