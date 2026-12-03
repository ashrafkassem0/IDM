using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Idm.Application.Ipc;

namespace Idm.Infrastructure.Ipc;

/// <summary>
/// Sends one JSON command line to the working instance and reads one JSON reply line.
/// Connect and the reply share one timeout. A silent pipe is a result, not an exception.
/// </summary>
public sealed class PipeClient
{
    public const string DefaultPipeName = PipeServer.DefaultPipeName;

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(25);

    private readonly string _pipeName;
    private readonly TimeSpan _timeout;

    public PipeClient(string? pipeName = null, TimeSpan? timeout = null)
    {
        if (pipeName is not null && string.IsNullOrWhiteSpace(pipeName))
        {
            throw new ArgumentException("Pipe name cannot be empty.", nameof(pipeName));
        }

        if (timeout is { } value && value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
        }

        _pipeName = pipeName ?? DefaultPipeName;
        _timeout = timeout ?? DefaultTimeout;
    }

    public string PipeName => _pipeName;

    public TimeSpan Timeout => _timeout;

    public Task<PipeReply> PingAsync(CancellationToken cancellationToken = default)
    {
        return SendAsync(new Ping(), cancellationToken);
    }

    public async Task<PipeReply> SendAsync(HostCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        using var timeout = new CancellationTokenSource(_timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        while (!linked.Token.IsCancellationRequested)
        {
            var stream = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            try
            {
                await stream.ConnectAsync(linked.Token).ConfigureAwait(false);
                return await ExchangeAsync(stream, command, linked.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsSilence(exception, cancellationToken, timeout))
            {
                return PipeReply.NoResponse;
            }
            catch (Exception exception) when (IsRetryable(exception))
            {
                // The working instance is not accepting connections yet. Keep the original deadline.
            }
            finally
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(RetryDelay, linked.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsSilence(exception, cancellationToken, timeout))
            {
                return PipeReply.NoResponse;
            }
        }

        return PipeReply.NoResponse;
    }

    private static async Task<PipeReply> ExchangeAsync(
        Stream stream,
        HostCommand command,
        CancellationToken cancellationToken)
    {
        var payload = Encoding.UTF8.GetBytes(Serialize(command) + "\n");
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1024,
            leaveOpen: true);

        var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            throw new IOException("The host closed the pipe without a reply.");
        }

        return ParseReply(line);
    }

    private static string Serialize(HostCommand command)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", command.Type);
            switch (command)
            {
                case Ping:
                    break;
                case AddDownload add:
                    writer.WriteString("url", add.Url);
                    break;
                case StartQueue start:
                    writer.WriteString("queueName", start.QueueName);
                    break;
                default:
                    throw new ArgumentException($"Unsupported command type '{command.Type}'.", nameof(command));
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static PipeReply ParseReply(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (!root.TryGetProperty("ok", out var ok)
                || (ok.ValueKind != JsonValueKind.True && ok.ValueKind != JsonValueKind.False))
            {
                return PipeReply.Rejected(line, "The host reply did not include an ok flag.");
            }

            if (ok.GetBoolean())
            {
                return PipeReply.Success(line);
            }

            var error = root.TryGetProperty("error", out var errorProperty) && errorProperty.ValueKind == JsonValueKind.String
                ? errorProperty.GetString()
                : null;

            return PipeReply.Rejected(
                line,
                string.IsNullOrWhiteSpace(error) ? "The host rejected the command." : error);
        }
        catch (JsonException)
        {
            return PipeReply.Rejected(line, "The host reply was not valid JSON.");
        }
    }

    private static bool IsSilence(Exception exception, CancellationToken caller, CancellationTokenSource timeout)
    {
        return !caller.IsCancellationRequested
            && timeout.IsCancellationRequested
            && exception is OperationCanceledException or TimeoutException;
    }

    private static bool IsRetryable(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException;
    }
}

/// <summary>
/// One reply line from the working instance. Silence is <see cref="Responded"/> false.
/// </summary>
public sealed record PipeReply
{
    private PipeReply(bool responded, bool ok, string? line, string? error)
    {
        Responded = responded;
        Ok = ok;
        Line = line;
        Error = error;
    }

    public bool Responded { get; }

    public bool Ok { get; }

    public string? Line { get; }

    public string? Error { get; }

    public static PipeReply NoResponse { get; } = new(false, false, null, null);

    public static PipeReply Success(string line) => new(true, true, line, null);

    public static PipeReply Rejected(string line, string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new PipeReply(true, false, line, error);
    }
}
