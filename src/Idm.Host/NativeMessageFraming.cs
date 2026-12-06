using System.Buffers.Binary;
using System.Text.Json;

namespace Idm.Host;

/// <summary>
/// Chrome native messaging frames: a 32-bit little-endian byte length, then that many UTF-8 JSON bytes.
/// Reading and writing this frame does not open a socket.
/// </summary>
public static class NativeMessageFraming
{
    /// <summary>Chrome rejects a native message larger than 1 MiB.</summary>
    public const int MaxMessageBytes = 1_048_576;

    /// <summary>
    /// Reads one frame from <paramref name="input"/>.
    /// The first read of zero bytes is the end of the session.
    /// </summary>
    public static NativeMessageReadResult Read(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var header = new byte[4];
        var headerRead = ReadExact(input, header);
        if (headerRead == 0)
        {
            return NativeMessageReadResult.End();
        }

        if (headerRead < header.Length)
        {
            return NativeMessageReadResult.Fail("The message header is incomplete.", frameConsumed: false);
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length > MaxMessageBytes)
        {
            return NativeMessageReadResult.Fail("The message exceeds the 1 MiB limit.", frameConsumed: false);
        }

        var count = (int)length;
        var body = new byte[count];
        if (count > 0 && ReadExact(input, body) != count)
        {
            return NativeMessageReadResult.Fail("The message body is incomplete.", frameConsumed: false);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return NativeMessageReadResult.Fail("The message must be a JSON object.", frameConsumed: true);
            }

            return NativeMessageReadResult.Ok(NativeMessage.FromObject(count, document.RootElement));
        }
        catch (JsonException)
        {
            return NativeMessageReadResult.Fail("The message is not valid JSON.", frameConsumed: true);
        }
    }

    /// <summary>
    /// Writes one frame to <paramref name="output"/> using the same length prefix <see cref="Read"/> expects.
    /// </summary>
    public static void Write(Stream output, ReadOnlySpan<byte> utf8Json)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (utf8Json.Length > MaxMessageBytes)
        {
            throw new ArgumentException("The message exceeds the 1 MiB limit.", nameof(utf8Json));
        }

        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)utf8Json.Length);
        output.Write(header);
        output.Write(utf8Json);
        output.Flush();
    }

    private static int ReadExact(Stream input, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = input.Read(buffer[offset..]);
            if (read == 0)
            {
                return offset;
            }

            offset += read;
        }

        return offset;
    }
}

/// <summary>
/// One native message. <see cref="Length"/> is the UTF-8 payload size from the frame header.
/// <see cref="Fields"/> holds the JSON object's properties. String values are unquoted; other values keep their JSON text.
/// </summary>
public sealed class NativeMessage
{
    private readonly Dictionary<string, string> _strings;

    private NativeMessage(int length, Dictionary<string, string> fields, Dictionary<string, string> strings)
    {
        Length = length;
        Fields = fields;
        _strings = strings;
    }

    /// <summary>UTF-8 payload length declared by the 32-bit little-endian header.</summary>
    public int Length { get; }

    /// <summary>Properties of the JSON object, in document order.</summary>
    public IReadOnlyDictionary<string, string> Fields { get; }

    /// <summary>Reads a JSON string property. Numbers and objects are not strings.</summary>
    public bool TryGetString(string name, out string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_strings.TryGetValue(name, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    internal static NativeMessage FromObject(int length, JsonElement root)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                var text = property.Value.GetString() ?? string.Empty;
                fields[property.Name] = text;
                strings[property.Name] = text;
            }
            else
            {
                fields[property.Name] = property.Value.GetRawText();
            }
        }

        return new NativeMessage(length, fields, strings);
    }
}

/// <summary>
/// Outcome of reading one native-messaging frame. Failure is a result, not an exception.
/// </summary>
public sealed class NativeMessageReadResult
{
    private NativeMessageReadResult(bool endOfStream, NativeMessage? message, string? error, bool frameConsumed)
    {
        EndOfStream = endOfStream;
        Message = message;
        Error = error;
        FrameConsumed = frameConsumed;
    }

    /// <summary>True when the input closed before the next header byte.</summary>
    public bool EndOfStream { get; }

    /// <summary>True when <see cref="Message"/> carries the frame's JSON object.</summary>
    public bool Succeeded => Message is not null;

    /// <summary>The message, when <see cref="Succeeded"/> is true.</summary>
    public NativeMessage? Message { get; }

    /// <summary>Why the frame was rejected, when <see cref="Succeeded"/> is false and this is not the end of the stream.</summary>
    public string? Error { get; }

    /// <summary>True when the length prefix and its body were consumed, even if the JSON was rejected.</summary>
    public bool FrameConsumed { get; }

    internal static NativeMessageReadResult End()
    {
        return new NativeMessageReadResult(true, null, null, false);
    }

    internal static NativeMessageReadResult Ok(NativeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new NativeMessageReadResult(false, message, null, true);
    }

    internal static NativeMessageReadResult Fail(string error, bool frameConsumed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new NativeMessageReadResult(false, null, error, frameConsumed);
    }
}
