using System.Diagnostics.CodeAnalysis;
using Idm.Application.Intake;
using Idm.Application.Ipc;
using Idm.Domain.Queues;
using Idm.Infrastructure.Ipc;
using Idm.Infrastructure.SingleInstance;

namespace Idm.Cli;

/// <summary>
/// Sends one parsed command to the working instance.
/// This process is always a client. When it owns the single-instance lock because no instance
/// was running, it starts the pipe in this process and then sends the command there.
/// The lock is not kept without that pipe.
/// <see cref="CommandLineParser"/> only carries switches. This type checks the address and
/// asks <see cref="ICompletionActions"/> to hang up after a successful download. It does not
/// open a dial-up connection.
/// </summary>
public sealed class CliRunner
{
    /// <summary>The command line or the address was rejected. No add command was written.</summary>
    public const int RejectedExitCode = 1;

    /// <summary>The working instance did not accept the command.</summary>
    public const int NotAcceptedExitCode = 2;

    /// <summary>
    /// <c>/s</c> starts the built-in main queue. The pipe command requires a queue name.
    /// </summary>
    public const string MainQueueName = "Main";

    private readonly string? _mutexName;
    private readonly string? _pipeName;
    private readonly TimeSpan? _timeout;
    private readonly ICompletionActions _completion;
    private readonly TextWriter _error;

    /// <summary>
    /// Creates a runner that uses the production mutex and pipe unless a test supplies names.
    /// </summary>
    public CliRunner(
        string? mutexName = null,
        string? pipeName = null,
        TimeSpan? timeout = null,
        ICompletionActions? completion = null,
        TextWriter? error = null)
    {
        if (mutexName is not null && string.IsNullOrWhiteSpace(mutexName))
        {
            throw new ArgumentException("Mutex name cannot be empty.", nameof(mutexName));
        }

        if (pipeName is not null && string.IsNullOrWhiteSpace(pipeName))
        {
            throw new ArgumentException("Pipe name cannot be empty.", nameof(pipeName));
        }

        if (timeout is { } value && value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be positive.");
        }

        _mutexName = mutexName;
        _pipeName = pipeName;
        _timeout = timeout;
        _completion = completion ?? NoConnectionCompletion.Instance;
        _error = error ?? Console.Error;
    }

    /// <summary>
    /// Parses <paramref name="args"/>, sends the command, and stays running when this process
    /// created the host and <c>/q</c> was not set. Cancel the token to stop that host.
    /// </summary>
    /// <returns>
    /// 0 when the command was accepted, <see cref="RejectedExitCode"/> when the switches or
    /// the address were rejected, and <see cref="NotAcceptedExitCode"/> when the host did not accept it.
    /// </returns>
    public async Task<int> RunAsync(string[]? args, CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync(args, cancellationToken).ConfigureAwait(false);
        try
        {
            if (result.KeepsHost)
            {
                try
                {
                    await result.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The command already succeeded. Stopping the host is shutdown.
                }
            }

            return result.ExitCode;
        }
        finally
        {
            await result.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Parses and sends one command. When <see cref="CliRunResult.KeepsHost"/> is true, the caller
    /// owns the host and must dispose the result. <see cref="RunAsync"/> does that itself.
    /// A rejected address returns before any pipe command is written.
    /// </summary>
    public async Task<CliRunResult> ExecuteAsync(string[]? args, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return CliRunResult.Finished(NotAcceptedExitCode);
        }

        var parsed = CommandLineParser.Parse(args);
        if (!parsed.Succeeded || parsed.Command is null)
        {
            WriteErrors(parsed.Errors);
            return CliRunResult.Finished(RejectedExitCode);
        }

        if (!TryPrepare(parsed.Command, out var wire, out var exitAfterSuccess, out var hangUp, out var errors))
        {
            WriteErrors(errors);
            return CliRunResult.Finished(RejectedExitCode);
        }

        var releaseStartup = true;
        var startup = new InstanceStartup(_mutexName, _pipeName, _timeout);
        try
        {
            var decision = await startup.DecideAsync(cancellationToken).ConfigureAwait(false);
            if (!decision.IsPrimary && decision.ExitCode is not 0)
            {
                if (!string.IsNullOrWhiteSpace(decision.Message))
                {
                    _error.WriteLine(decision.Message);
                }

                return CliRunResult.Finished(decision.ExitCode ?? NotAcceptedExitCode);
            }

            var reply = await SendAsync(wire, cancellationToken).ConfigureAwait(false);
            if (!reply.Ok)
            {
                WriteRejection(reply);
                return CliRunResult.Finished(NotAcceptedExitCode);
            }

            if (hangUp)
            {
                _completion.Request(QueueCompletion.DisconnectModem);
            }

            if (decision.IsPrimary && !exitAfterSuccess)
            {
                releaseStartup = false;
                return CliRunResult.Hosting(0, startup);
            }

            return CliRunResult.Finished(0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CliRunResult.Finished(NotAcceptedExitCode);
        }
        finally
        {
            if (releaseStartup)
            {
                await startup.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Turns a parsed command into the existing pipe command.
    /// A download address that fails <see cref="IntentValidator"/> is rejected here, before any JSON is written.
    /// </summary>
    private static bool TryPrepare(
        CliCommand command,
        [NotNullWhen(true)] out HostCommand? wire,
        out bool exitAfterSuccess,
        out bool hangUp,
        out IReadOnlyList<string> errors)
    {
        switch (command)
        {
            case DownloadCommand download:
                var validation = IntentValidator.Validate(download.Intent);
                if (!validation.Succeeded || validation.Intent is null)
                {
                    wire = null;
                    exitAfterSuccess = false;
                    hangUp = false;
                    errors = validation.Errors;
                    return false;
                }

                wire = new AddDownload(validation.Intent.Url);
                exitAfterSuccess = download.ExitAfterSuccess;
                hangUp = download.HangUpAfterSuccess;
                errors = [];
                return true;

            case StartQueueCommand:
                wire = new StartQueue(MainQueueName);
                exitAfterSuccess = false;
                hangUp = false;
                errors = [];
                return true;

            default:
                wire = null;
                exitAfterSuccess = false;
                hangUp = false;
                errors = ["A command requires /d or /s."];
                return false;
        }
    }

    private async Task<PipeReply> SendAsync(HostCommand command, CancellationToken cancellationToken)
    {
        var client = new PipeClient(_pipeName, _timeout);
        return await client.SendAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private void WriteErrors(IReadOnlyList<string> errors)
    {
        if (errors.Count == 0)
        {
            _error.WriteLine("The command was rejected.");
            return;
        }

        foreach (var error in errors)
        {
            _error.WriteLine(error);
        }
    }

    private void WriteRejection(PipeReply reply)
    {
        _error.WriteLine(
            string.IsNullOrWhiteSpace(reply.Error)
                ? InstanceDecision.HostNotAcceptingMessage
                : reply.Error);
    }

    /// <summary>
    /// Accepts a completion request and does not open a connection.
    /// </summary>
    private sealed class NoConnectionCompletion : ICompletionActions
    {
        public static NoConnectionCompletion Instance { get; } = new();

        private NoConnectionCompletion()
        {
        }

        public void Request(QueueCompletion action)
        {
            if (!Enum.IsDefined(action))
            {
                throw new ArgumentOutOfRangeException(nameof(action), action, "Completion action is not defined.");
            }
        }
    }
}

/// <summary>
/// Receives a queue completion action after a command succeeds.
/// Hang-up is <see cref="QueueCompletion.DisconnectModem"/>. Calling this does not open a connection.
/// <see cref="CommandLineParser"/> does not use this type.
/// </summary>
public interface ICompletionActions
{
    /// <summary>Requests <paramref name="action"/> once the working instance has accepted the command.</summary>
    void Request(QueueCompletion action);
}

/// <summary>
/// Outcome of one command. Dispose it to release a host this process created.
/// </summary>
public sealed class CliRunResult : IAsyncDisposable
{
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private InstanceStartup? _host;

    private CliRunResult(int exitCode, InstanceStartup? host)
    {
        ExitCode = exitCode;
        _host = host;
        if (host is null)
        {
            _stopped.TrySetResult();
        }
    }

    /// <summary>Process exit code for this command.</summary>
    public int ExitCode { get; }

    /// <summary>True when this process created the host and must keep it.</summary>
    public bool KeepsHost => _host is not null;

    /// <summary>The command finished and this process is not hosting.</summary>
    public static CliRunResult Finished(int exitCode)
    {
        return new CliRunResult(exitCode, null);
    }

    /// <summary>The command was accepted and <paramref name="host"/> stays up until dispose.</summary>
    public static CliRunResult Hosting(int exitCode, InstanceStartup host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return new CliRunResult(exitCode, host);
    }

    /// <summary>Completes when the host is disposed, or when <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        await _stopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stops the pipe and releases the lock when this process created the host.</summary>
    public async ValueTask DisposeAsync()
    {
        var host = Interlocked.Exchange(ref _host, null);
        try
        {
            if (host is not null)
            {
                await host.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _stopped.TrySetResult();
        }
    }
}
