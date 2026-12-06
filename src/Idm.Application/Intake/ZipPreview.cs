using System.Buffers.Binary;
using System.Text;

namespace Idm.Application.Intake;

/// <summary>
/// Reads one window of a remote file. The bytes are already in memory.
/// Nothing in this value is written to disk.
/// </summary>
public sealed class ZipWindow
{
    /// <summary>
    /// Stores a slice of a remote file. <paramref name="offset"/> is the file position of <paramref name="bytes"/>.
    /// </summary>
    public ZipWindow(byte[] bytes, long offset, long? totalLength)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "Offset cannot be negative.");
        }

        Bytes = bytes;
        Offset = offset;
        TotalLength = totalLength;
    }

    /// <summary>Bytes that begin at <see cref="Offset"/>.</summary>
    public byte[] Bytes { get; }

    /// <summary>File position of the first byte in <see cref="Bytes"/>.</summary>
    public long Offset { get; }

    /// <summary>Full file length when the source reported it.</summary>
    public long? TotalLength { get; }
}

/// <summary>
/// Reads a byte window from a download address.
/// The archive preview uses this so the application layer does not open HTTP itself.
/// A tail read returns the last requested bytes, or the whole file when it is shorter.
/// It does not return the rest of a longer file.
/// </summary>
public interface IZipRangeReader
{
    /// <summary>
    /// Reads up to the last <paramref name="maximumBytes"/> of <paramref name="address"/>.
    /// </summary>
    Task<ZipWindow> ReadTailAsync(Uri address, int maximumBytes, CancellationToken cancellationToken);

    /// <summary>
    /// Reads bytes from <paramref name="start"/> through <paramref name="endInclusive"/>.
    /// </summary>
    Task<ZipWindow> ReadRangeAsync(
        Uri address,
        long start,
        long endInclusive,
        CancellationToken cancellationToken);
}

/// <summary>
/// Names found in a ZIP central directory, or a preview that could not be read.
/// A missing end-of-central-directory record is <see cref="Unavailable"/>, not an exception.
/// </summary>
public sealed class ZipPreviewResult
{
    private static readonly IReadOnlyList<string> EmptyNames = [];

    private ZipPreviewResult(bool available, IReadOnlyList<string> entryNames)
    {
        Available = available;
        EntryNames = entryNames;
    }

    /// <summary>True when the central directory was read. An empty archive is still available.</summary>
    public bool Available { get; }

    /// <summary>Entry names in central-directory order. Empty when <see cref="Available"/> is false.</summary>
    public IReadOnlyList<string> EntryNames { get; }

    /// <summary>A directory that was read. <paramref name="entryNames"/> may be empty.</summary>
    public static ZipPreviewResult Success(IReadOnlyList<string> entryNames)
    {
        ArgumentNullException.ThrowIfNull(entryNames);
        var copy = new string[entryNames.Count];
        for (var index = 0; index < entryNames.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(entryNames[index]);
            copy[index] = entryNames[index];
        }

        return new ZipPreviewResult(true, copy);
    }

    /// <summary>The tail had no usable central directory, or the read failed.</summary>
    public static ZipPreviewResult Unavailable() => new(false, EmptyNames);
}

/// <summary>
/// Reads ZIP entry names from the end of a remote file.
/// The last 64 KiB locates the end of central directory. The central directory is fetched
/// only when it starts before that tail. File bytes are not downloaded and nothing is extracted.
/// A response without an end-of-central-directory record stays in <see cref="ZipPreviewResult.Unavailable"/>.
/// </summary>
public static class ZipPreview
{
    /// <summary>How many trailing bytes are requested. A shorter file is read whole.</summary>
    public const int TailLength = 64 * 1024;

    private const int MaxDirectoryBytes = 8 * 1024 * 1024;
    private const uint EndOfCentralDirectorySignature = 0x06054b50;
    private const uint CentralDirectorySignature = 0x02014b50;
    private const int EndOfCentralDirectoryLength = 22;
    private const int CentralHeaderLength = 46;
    private const ushort Utf8Names = 0x800;

    /// <summary>
    /// Loads entry names for <paramref name="address"/> through <paramref name="reader"/>.
    /// Network and format failures return <see cref="ZipPreviewResult.Unavailable"/>.
    /// Cancellation is not turned into that result.
    /// </summary>
    public static async Task<ZipPreviewResult> ReadAsync(
        Uri address,
        IZipRangeReader reader,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(reader);

        try
        {
            return await ReadCoreAsync(address, reader, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ZipPreviewResult.Unavailable();
        }
    }

    private static async Task<ZipPreviewResult> ReadCoreAsync(
        Uri address,
        IZipRangeReader reader,
        CancellationToken cancellationToken)
    {
        var tail = await reader.ReadTailAsync(address, TailLength, cancellationToken).ConfigureAwait(false);
        var bytes = tail.Bytes;
        var offset = tail.Offset;
        if (bytes.Length > TailLength)
        {
            var skip = bytes.Length - TailLength;
            bytes = bytes[skip..];
            offset += skip;
        }

        if (!TryFindDirectory(bytes, out var directory))
        {
            return ZipPreviewResult.Unavailable();
        }

        if (directory.EntryCount == 0 && directory.Size == 0)
        {
            return ZipPreviewResult.Success([]);
        }

        if (directory.EntryCount is < 0 or > MaxDirectoryBytes
            || directory.Size is < 0 or > MaxDirectoryBytes
            || directory.Offset < 0
            || directory.Size > int.MaxValue)
        {
            return ZipPreviewResult.Unavailable();
        }

        if (!TrySlice(bytes, offset, directory.Offset, directory.Size, out var centralDirectory))
        {
            if (directory.Offset > long.MaxValue - (directory.Size - 1))
            {
                return ZipPreviewResult.Unavailable();
            }

            var window = await reader
                .ReadRangeAsync(address, directory.Offset, directory.Offset + directory.Size - 1, cancellationToken)
                .ConfigureAwait(false);
            if (window.Bytes.Length < directory.Size)
            {
                return ZipPreviewResult.Unavailable();
            }

            centralDirectory = window.Bytes.Length == directory.Size
                ? window.Bytes
                : window.Bytes.AsSpan(0, (int)directory.Size).ToArray();
        }

        return TryReadNames(centralDirectory, directory.EntryCount, out var names)
            ? ZipPreviewResult.Success(names)
            : ZipPreviewResult.Unavailable();
    }

    private static bool TryFindDirectory(ReadOnlySpan<byte> tail, out CentralDirectoryLocation directory)
    {
        directory = default;
        if (tail.Length < EndOfCentralDirectoryLength)
        {
            return false;
        }

        for (var index = tail.Length - EndOfCentralDirectoryLength; index >= 0; index--)
        {
            if (ReadUInt32(tail, index) != EndOfCentralDirectorySignature)
            {
                continue;
            }

            var commentLength = ReadUInt16(tail, index + 20);
            if (index + (long)EndOfCentralDirectoryLength + commentLength != tail.Length)
            {
                continue;
            }

            if (ReadUInt16(tail, index + 4) != 0 || ReadUInt16(tail, index + 6) != 0)
            {
                return false;
            }

            directory = new CentralDirectoryLocation(
                ReadUInt16(tail, index + 10),
                ReadUInt32(tail, index + 12),
                ReadUInt32(tail, index + 16));
            return true;
        }

        return false;
    }

    private static bool TrySlice(
        ReadOnlySpan<byte> tail,
        long tailOffset,
        long fileOffset,
        long size,
        out byte[] bytes)
    {
        bytes = [];
        if (fileOffset < tailOffset || size > int.MaxValue)
        {
            return false;
        }

        var start = fileOffset - tailOffset;
        if (start > tail.Length || size > tail.Length - start)
        {
            return false;
        }

        bytes = tail.Slice((int)start, (int)size).ToArray();
        return true;
    }

    private static bool TryReadNames(ReadOnlySpan<byte> directory, long entryCount, out List<string> names)
    {
        names = new List<string>(entryCount > int.MaxValue ? 0 : (int)entryCount);
        var cursor = 0;
        for (long entry = 0; entry < entryCount; entry++)
        {
            if (cursor > directory.Length - CentralHeaderLength)
            {
                return false;
            }

            if (ReadUInt32(directory, cursor) != CentralDirectorySignature)
            {
                return false;
            }

            var flags = ReadUInt16(directory, cursor + 8);
            var nameLength = ReadUInt16(directory, cursor + 28);
            var extraLength = ReadUInt16(directory, cursor + 30);
            var commentLength = ReadUInt16(directory, cursor + 32);
            var nameStart = cursor + CentralHeaderLength;
            var afterName = nameStart + (long)nameLength;
            var next = afterName + extraLength + commentLength;
            if (afterName > directory.Length || next > directory.Length)
            {
                return false;
            }

            names.Add(DecodeName(directory.Slice(nameStart, nameLength), flags));
            cursor = (int)next;
        }

        return true;
    }

    private static string DecodeName(ReadOnlySpan<byte> name, ushort flags)
    {
        return (flags & Utf8Names) != 0
            ? Encoding.UTF8.GetString(name)
            : Encoding.Latin1.GetString(name);
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset));

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
        => BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset));

    private readonly struct CentralDirectoryLocation
    {
        public CentralDirectoryLocation(long entryCount, long size, long offset)
        {
            EntryCount = entryCount;
            Size = size;
            Offset = offset;
        }

        public long EntryCount { get; }

        public long Size { get; }

        public long Offset { get; }
    }
}
