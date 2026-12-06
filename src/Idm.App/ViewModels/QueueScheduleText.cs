using System.Globalization;
using Idm.App.Resources;

namespace Idm.App.ViewModels;

/// <summary>
/// Status line for one queue card.
/// A start time is printed from that queue. A queue without a start time is active.
/// </summary>
public static class QueueScheduleText
{
    /// <summary>
    /// Active text includes <paramref name="jobCount"/>.
    /// Scheduled text includes the clock time of <paramref name="startAt"/> and no other hour.
    /// </summary>
    public static string Describe(DateTimeOffset? startAt, int jobCount)
    {
        if (jobCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(jobCount), jobCount, "Job count cannot be negative.");
        }

        if (startAt is DateTimeOffset start)
        {
            return string.Format(CultureInfo.InvariantCulture, UiText.Get("Tree.QueueScheduled"), Clock(start));
        }

        var count = jobCount.ToString(CultureInfo.InvariantCulture);
        return string.Format(CultureInfo.InvariantCulture, UiText.Get("Tree.QueueActive"), count);
    }

    /// <summary>Twelve-hour clock of <paramref name="start"/> in its own offset, with the Arabic day-period when that is the UI text.</summary>
    public static string Clock(DateTimeOffset start)
    {
        var hour = start.Hour;
        var suffix = hour >= 12 ? UiText.Get("Tree.Pm") : UiText.Get("Tree.Am");
        var hour12 = hour % 12;
        if (hour12 == 0)
        {
            hour12 = 12;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{hour12:00}:{start.Minute:00} {suffix}");
    }
}
