using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Idm.Application.Intake;
using Idm.Application.Ipc;
using Idm.Infrastructure.Ipc;
using Idm.Infrastructure.SingleInstance;

namespace Idm.Host;

/// <summary>
/// Translates a Chrome native-messaging session into <see cref="AddDownload"/> pipe commands.
/// <see cref="GetSettingsHandler.CommandName"/> is answered from settings and is not sent on the pipe.
/// This process does not download the file and does not open an HTTP client for the address.
/// When the desktop app is not listening, the host starts Idm.App.exe beside itself and tries the pipe again.
/// A browser message is accepted through <see cref="BrowserIntentMapper"/> before the address is checked.
/// An address rejected by <see cref="IntentValidator"/> is answered with an error and is not sent.
/// </summary>
public sealed class NativeHost
{
    private static readonly JsonSerializerOptions ReplyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string? _pipeName;
    private readonly TimeSpan? _timeout;
    private readonly Func<HostCommand, CancellationToken, Task<PipeReply>>? _send;
    private readonly GetSettingsHandler? _settings;
    private GetSettingsHandler? _openedSettings;

    /// <summary>
    /// Creates a host that sends accepted downloads through <see cref="PipeClient"/>.
    /// A test can pass <paramref name="send"/> and the pipe is not opened.
    /// A test can pass <paramref name="getSettings"/> and the user settings file is not opened.
    /// </summary>
    public NativeHost(
        Func<HostCommand, CancellationToken, Task<PipeReply>>? send = null,
        string? pipeName = null,
        TimeSpan? timeout = null,
        GetSettingsHandler? getSettings = null)
    {
        if (pipeName is not null && string.IsNullOrWhiteSpace(pipeName))
        {
            throw new ArgumentException("Pipe name cannot be empty.", nameof(pipeName));
        }

        if (timeout is { } value && value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
        }

        _send = send;
        _pipeName = pipeName;
        _timeout = timeout;
        _settings = getSettings;
    }

    /// <summary>
    /// Reads frames from <paramref name="input"/> until the stream ends and writes one framed reply for each message.
    /// </summary>
    public async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = NativeMessageFraming.Read(input);
                if (read.EndOfStream)
                {
                    return;
                }

                if (read.Message is null)
                {
                    WriteReply(output, ErrorReply(read.Error ?? "The message could not be read."));
                    if (!read.FrameConsumed)
                    {
                        return;
                    }

                    continue;
                }

                var reply = await ReplyToAsync(read.Message, cancellationToken).ConfigureAwait(false);
                WriteReply(output, reply);
            }
        }
        finally
        {
            _openedSettings?.Dispose();
        }
    }

    private async Task<HostReply> ReplyToAsync(NativeMessage message, CancellationToken cancellationToken)
    {
        if (GetSettingsHandler.Matches(message))
        {
            var snapshot = SettingsHandler().Handle();
            return new HostReply(
                true,
                null,
                snapshot.CaptureExtensions,
                snapshot.SiteExceptions,
                snapshot.ForceKey,
                snapshot.PreventKey);
        }

        var mapped = BrowserIntentMapper.Map(message);
        if (!mapped.Succeeded || mapped.Intent is null)
        {
            return ErrorReply(mapped.Error ?? BrowserIntentMapper.NotAnObjectError);
        }

        var validation = IntentValidator.Validate(mapped.Intent);
        if (!validation.Succeeded || validation.Intent is null)
        {
            // Rejected addresses stop here. No pipe command and no HTTP client.
            var error = validation.Errors.Count == 0
                ? "The address is not a valid absolute URL."
                : string.Join(' ', validation.Errors);
            return ErrorReply(error);
        }

        var reply = await SendAsync(new AddDownload(validation.Intent.Url), cancellationToken).ConfigureAwait(false);
        if (reply.Ok)
        {
            return new HostReply(true, null);
        }

        return ErrorReply(
            string.IsNullOrWhiteSpace(reply.Error)
                ? InstanceDecision.HostNotAcceptingMessage
                : reply.Error);
    }

    private GetSettingsHandler SettingsHandler()
    {
        if (_settings is not null)
        {
            return _settings;
        }

        _openedSettings ??= GetSettingsHandler.OpenUserSettings();
        return _openedSettings;
    }

    private async Task<PipeReply> SendAsync(HostCommand command, CancellationToken cancellationToken)
    {
        if (_send is not null)
        {
            return await _send(command, cancellationToken).ConfigureAwait(false);
        }

        var reply = await new PipeClient(_pipeName, _timeout).SendAsync(command, cancellationToken).ConfigureAwait(false);
        if (reply.Responded || !TryStartDesktopApp())
        {
            return reply;
        }

        return await new PipeClient(_pipeName, TimeSpan.FromSeconds(20))
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the desktop app beside this host when the pipe has nobody listening.
    /// A second start attaches to the instance that is already opening.
    /// </summary>
    private static bool TryStartDesktopApp()
    {
        var app = Path.Combine(AppContext.BaseDirectory, "Idm.App.exe");
        if (!File.Exists(app))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = app,
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return false;
        }
    }

    private static void WriteReply(Stream output, HostReply reply)
    {
        NativeMessageFraming.Write(output, JsonSerializer.SerializeToUtf8Bytes(reply, ReplyJson));
    }

    private static HostReply ErrorReply(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new HostReply(false, error);
    }

    private readonly record struct HostReply(
        bool Ok,
        string? Error,
        IReadOnlyList<string>? CaptureExtensions = null,
        IReadOnlyList<string>? SiteExceptions = null,
        string? ForceKey = null,
        string? PreventKey = null);
}
