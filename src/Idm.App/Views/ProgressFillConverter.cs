using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Idm.App.Views;

/// <summary>
/// Turns a progress ratio into a column width.
/// The parameter <c>rest</c> is the width that is not filled.
/// A ratio of zero has no fill. A ratio of one fills the bar.
/// </summary>
public sealed class ProgressFillConverter : IValueConverter
{
    /// <summary>Converts <paramref name="value"/> to a <see cref="GridLength"/>.</summary>
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var ratio = value is double number && double.IsFinite(number) ? number : 0d;
        if (ratio < 0)
        {
            ratio = 0;
        }
        else if (ratio > 1)
        {
            ratio = 1;
        }

        var rest = string.Equals(parameter as string, "rest", StringComparison.Ordinal);
        if (ratio <= 0)
        {
            return rest ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        }

        if (ratio >= 1)
        {
            return rest ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        }

        return new GridLength(rest ? 1d - ratio : ratio, GridUnitType.Star);
    }

    /// <summary>Not used. The bar does not write a ratio back.</summary>
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
