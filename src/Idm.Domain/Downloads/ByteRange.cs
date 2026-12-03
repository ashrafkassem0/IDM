namespace Idm.Domain.Downloads;

/// <summary>
/// Inclusive span of bytes. The end may equal the start.
/// A range whose end is before its start is rejected.
/// This value does not read a socket or a file.
/// </summary>
public readonly record struct ByteRange
{
    /// <summary>
    /// Creates a range from <paramref name="start"/> through <paramref name="end"/>, inclusive.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="end"/> is less than <paramref name="start"/>.
    /// </exception>
    public ByteRange(long start, long end)
    {
        if (end < start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(end),
                end,
                "End must be greater than or equal to Start.");
        }

        Start = start;
        End = end;
    }

    /// <summary>First byte, inclusive.</summary>
    public long Start { get; }

    /// <summary>Last byte, inclusive.</summary>
    public long End { get; }
}
