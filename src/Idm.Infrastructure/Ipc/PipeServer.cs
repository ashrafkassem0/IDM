using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Idm.Application.Ipc;

namespace Idm.Infrastructure.Ipc;

/// <summary>
/// Named-pipe server for one JSON command line per client connection.
/// Accepts one client at a time. Bad input becomes an error reply and does not crash the server.
/// </summary>
public sealed class PipeServer : IAsyncDisposable
{
    /// <summary>
    /// Production pipe name. Tests must inject a different name and must not listen on this one.
    /// </summary>
    public const string DefaultPipeName = "Idm.Host";

    /// <summary>
    /// Maximum message size in bytes, excluding the newline frame.
    /// A larger frame is rejected and is not parsed as a command.
    /// </summary>
    public const int MaxMessageBytes = 1_048_576;

    private const int ReadChunkBytes = 8192;
    private const int DiscardCapBytes = 65_536;

    private static readonly JsonSerializerOptions ReplyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly byte[] SuccessLine = "{\"ok\":true}\n"u8.ToArray();

    private static readonly byte[] OversizedLine = CreateErrorLine("Message exceeds the 1 MiB limit.");

    private readonly string _pipeName;
    private readonly Func<HostCommand, string?>? _onCommand;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly TaskCompletionSource _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private NamedPipeServerStream? _activePipe;
    private Task? _run;
    private int _started;
    private int _disposed;

    public PipeServer(string? pipeName = null, Func<HostCommand, string?>? onCommand = null)
    {
        if (pipeName is not null && string.IsNullOrWhiteSpace(pipeName))
        {
            throw new ArgumentException("Pipe name cannot be empty.", nameof(pipeName));
        }

        _pipeName = pipeName ?? DefaultPipeName;
        _onCommand = onCommand;
    }

    public string PipeName => _pipeName;

    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException("The pipe server is already running.");
        }

        var run = RunCoreAsync(cancellationToken);
        _run = run;
        return run;
    }

    public async Task WaitUntilListeningAsync(CancellationToken cancellationToken = default)
    {
        await _listening.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _shutdown.Cancel();
        DisposeActivePipe();

        try
        {
            if (_run is not null)
            {
                await _run.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _shutdown.Dispose();
            GC.SuppressFinalize(this);
        }
    }

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        var token = linked.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var pipe = CreatePipe();
                SetActivePipe(pipe);
                try
                {
                    var pendingConnection = pipe.WaitForConnectionAsync(token);
                    _listening.TrySetResult();
                    await pendingConnection.ConfigureAwait(false);
                    await HandleClientAsync(pipe, token).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsShutdown(exception, token))
                {
                    break;
                }
                catch (IOException)
                {
                    // The client disconnected. Keep accepting the next client.
                }
                finally
                {
                    SetActivePipe(null);
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (IsShutdown(exception, token))
        {
        }
        catch (Exception exception)
        {
            _listening.TrySetException(exception);
            throw;
        }
        finally
        {
            _listening.TrySetCanceled(CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        try
        {
            var frame = await ReadFrameAsync(pipe, cancellationToken).ConfigureAwait(false);
            var reply = frame.Kind switch
            {
                FrameKind.Closed => null,
                FrameKind.Oversized => OversizedLine,
                FrameKind.Line => ReplyForLine(frame.Line),
                _ => CreateErrorLine("The command could not be parsed."),
            };

            if (reply is null)
            {
                return;
            }

            await pipe.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
            await pipe.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            DisconnectQuietly(pipe);
        }
    }

    private byte[] ReplyForLine(string? line)
    {
        var parsed = HostCommandParser.Parse(line);
        if (!parsed.Succeeded || parsed.Command is null)
        {
            return CreateErrorLine(parsed.Error ?? "The command could not be parsed.");
        }

        if (_onCommand is not null)
        {
            try
            {
                var error = _onCommand(parsed.Command);
                if (!string.IsNullOrWhiteSpace(error))
                {
                    return CreateErrorLine(error);
                }
            }
            catch (Exception exception)
            {
                return CreateErrorLine(exception.GetType().Name);
            }
        }

        return SuccessLine;
    }

    private static async Task<Frame> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var payload = new MemoryStream();
        var chunk = new byte[ReadChunkBytes];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                // A partial frame is not a command. Do not parse what was buffered.
                return Frame.Closed;
            }

            var newlineIndex = Array.IndexOf(chunk, (byte)'\n', 0, read);
            if (newlineIndex >= 0)
            {
                if (total + newlineIndex > MaxMessageBytes)
                {
                    return Frame.Oversized;
                }

                if (newlineIndex > 0)
                {
                    payload.Write(chunk, 0, newlineIndex);
                }

                return Frame.FromLine(DecodeLine(payload));
            }

            if (total + read > MaxMessageBytes)
            {
                await DiscardRestOfLineAsync(stream, chunk, cancellationToken).ConfigureAwait(false);
                return Frame.Oversized;
            }

            payload.Write(chunk, 0, read);
            total += read;
        }
    }

    private static async Task DiscardRestOfLineAsync(Stream stream, byte[] chunk, CancellationToken cancellationToken)
    {
        var discarded = 0;
        while (discarded < DiscardCapBytes)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return;
            }

            discarded += read;
            if (Array.IndexOf(chunk, (byte)'\n', 0, read) >= 0)
            {
                return;
            }
        }
    }

    private static string DecodeLine(MemoryStream payload)
    {
        var length = (int)payload.Length;
        if (length == 0)
        {
            return string.Empty;
        }

        var bytes = payload.GetBuffer();
        if (bytes[length - 1] == (byte)'\r')
        {
            length--;
        }

        return Encoding.UTF8.GetString(bytes, 0, length);
    }

    private static byte[] CreateErrorLine(string error)
    {
        var json = JsonSerializer.Serialize(new ErrorReply(false, error), ReplyJsonOptions);
        var payload = Encoding.UTF8.GetBytes(json);
        var line = new byte[payload.Length + 1];
        payload.AsSpan().CopyTo(line);
        line[^1] = (byte)'\n';
        return line;
    }

    private NamedPipeServerStream CreatePipe()
    {
        return new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    private void SetActivePipe(NamedPipeServerStream? pipe)
    {
        Interlocked.Exchange(ref _activePipe, pipe);
    }

    private void DisposeActivePipe()
    {
        var pipe = Interlocked.Exchange(ref _activePipe, null);
        if (pipe is null)
        {
            return;
        }

        try
        {
            pipe.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static void DisconnectQuietly(NamedPipeServerStream pipe)
    {
        try
        {
            if (pipe.IsConnected)
            {
                pipe.Disconnect();
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private static bool IsShutdown(Exception exception, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            && exception is OperationCanceledException or ObjectDisposedException or IOException or InvalidOperationException;
    }

    private readonly record struct ErrorReply(bool Ok, string Error);

    private enum FrameKind
    {
        Closed,
        Line,
        Oversized,
    }

    private readonly record struct Frame(FrameKind Kind, string? Line)
    {
        public static Frame Closed { get; } = new(FrameKind.Closed, null);

        public static Frame Oversized { get; } = new(FrameKind.Oversized, null);

        public static Frame FromLine(string line) => new(FrameKind.Line, line);
    }
}
