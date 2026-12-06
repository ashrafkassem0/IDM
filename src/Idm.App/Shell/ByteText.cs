using System.Globalization;

namespace Idm.App.Shell;

/// <summary>
/// File size text. This does not read a disk.
/// </summary>
public static class ByteText
{
    /// <summary>
    /// Formats <paramref name="bytes"/> as <c>B</c>, <c>KB</c>, <c>MB</c>, or <c>GB</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is negative.</exception>
    public static string Format(long bytes)
    {
        if (bytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), bytes, "Byte count cannot be negative.");
        }

        const double kilobyte = 1024d;
        const double megabyte = kilobyte * kilobyte;
        const double gigabyte = megabyte * kilobyte;
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        var value = (double)bytes;
        if (value < megabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / kilobyte:0.00} KB");
        }

        if (value < gigabyte)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{value / megabyte:0.00} MB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value / gigabyte:0.00} GB");
    }
}
