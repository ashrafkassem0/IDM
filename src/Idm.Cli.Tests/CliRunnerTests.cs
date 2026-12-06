using System.IO.Pipes;
using System.Text;
using Idm.Application;
using Idm.Application.Ipc;
using Idm.Domain.Queues;
using Idm.Infrastructure.Ipc;
using Idm.Infrastructure.SingleInstance;
using Xunit;

namespace Idm.Cli.Tests;

public class CliRunnerTests
{
    private const string DownloadUrl = "https://example.com/a.bin";

    private const string AddDownloadLine = "{\"type\":\"AddDownload\",\"url\":\"https://example.com/a.bin\"}";

    [Fact(Timeout = 20_000)]
    public async Task ClientAgainstTestServerDeliversAddDownload()
    {
        await using var fixture = await ClientFixture.StartAsync();
        var error = new StringWriter();
        var completion = new RecordingCompletion();
        var runner = fixture.CreateRunner(completion, error);

        var code = await runner.RunAsync(["/d", DownloadUrl]);

        Assert.Equal(0, code);
        Assert.Empty(completion.Actions);
        var addLine = Assert.Single(fixture.Server.Lines, static line => line.Contains("AddDownload", StringComparison.Ordinal));
        Assert.Equal(AddDownloadLine, addLine);
        var parsed = HostCommandParser.Parse(addLine);
        var command = Assert.IsType<AddDownload>(parsed.Command);
        Assert.Equal(DownloadUrl, command.Url);
        Assert.Equal(AddDownload.TypeName, command.Type);
    }

    [Fact(Timeout = 20_000)]
    public async Task RejectedAddressExitsNonZeroAndDoesNotSendAddDownload()
    {
        const string rejected = "file://server/share/a.bin";
        await using var fixture = await ClientFixture.StartAsync();
        var error = new StringWriter();
        var completion = new RecordingCompletion();
        var runner = fixture.CreateRunner(completion, error);

        var code = await runner.RunAsync(["/d", rejected, "/h"]);

        Assert.NotEqual(0, code);
        Assert.Empty(completion.Actions);
        Assert.Contains("Scheme 'file' is not an accepted download scheme.", error.ToString(), StringComparison.Ordinal);
        Assert.All(fixture.Server.Lines, line =>
        {
            Assert.DoesNotContain("AddDownload", line, StringComparison.Ordinal);
            Assert.DoesNotContain(rejected, line, StringComparison.Ordinal);
            var parsed = HostCommandParser.Parse(line);
            Assert.IsNotType<AddDownload>(parsed.Command);
        });
    }

    [Fact(Timeout = 20_000)]
    public async Task HangUpRequestsDisconnectThroughTheCompletionInterface()
    {
        await using var fixture = await ClientFixture.StartAsync();
        var completion = new RecordingCompletion();
        var runner = fixture.CreateRunner(completion, new StringWriter());

        var code = await runner.RunAsync(["/d", DownloadUrl, "/h"]);

        Assert.Equal(0, code);
        var action = Assert.Single(completion.Actions);
        Assert.Equal(QueueCompletion.DisconnectModem, action);
        var addLine = Assert.Single(fixture.Server.Lines, static line => line.Contains("AddDownload", StringComparison.Ordinal));
        Assert.Equal(AddDownloadLine, addLine);
        Assert.DoesNotContain("HangUp", addLine, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Disconnect", addLine, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 20_000)]
    public async Task ExitSwitchDoesNotStopAnExistingHost()
    {
        await using var fixture = await ClientFixture.StartAsync();
        var runner = fixture.CreateRunner(null, new StringWriter());

        var code = await runner.RunAsync(["/d", DownloadUrl, "/q"]);

        Assert.Equal(0, code);
        Assert.Contains(AddDownloadLine, fixture.Server.Lines);
        var stillListening = await new PipeClient(fixture.PipeName, TimeSpan.FromSeconds(2)).PingAsync();
        Assert.True(stillListening.Ok);

        await using var second = new InstanceStartup(fixture.MutexName, fixture.PipeName, TimeSpan.FromSeconds(2));
        var decision = await second.DecideAsync();
        Assert.False(decision.IsPrimary);
        Assert.Equal(0, decision.ExitCode);
    }

    [Fact(Timeout = 20_000)]
    public async Task ExitAfterSuccessReleasesTheHostThisProcessCreated()
    {
        var mutexName = UniqueMutexName();
        var pipeName = UniquePipeName();
        var runner = new CliRunner(mutexName, pipeName, TimeSpan.FromSeconds(3), error: new StringWriter());

        var code = await runner.RunAsync(["/d", DownloadUrl, "/q"]);

        Assert.Equal(0, code);
        await using var next = new InstanceStartup(mutexName, pipeName, TimeSpan.FromSeconds(3));
        var decision = await next.DecideAsync();
        Assert.True(decision.IsPrimary);
        Assert.Null(decision.ExitCode);
    }

    [Fact(Timeout = 20_000)]
    public async Task CreatedHostKeepsTheLockAndThePipe()
    {
        var mutexName = UniqueMutexName();
        var pipeName = UniquePipeName();
        var runner = new CliRunner(mutexName, pipeName, TimeSpan.FromSeconds(3), error: new StringWriter());

        await using var result = await runner.ExecuteAsync(["/d", DownloadUrl]);

        Assert.Equal(0, result.ExitCode);
        Assert.True(result.KeepsHost);
        var alive = await new PipeClient(pipeName, TimeSpan.FromSeconds(2)).PingAsync();
        Assert.True(alive.Ok, alive.Error);

        await using var second = new InstanceStartup(mutexName, pipeName, TimeSpan.FromSeconds(2));
        var decision = await second.DecideAsync();
        Assert.False(decision.IsPrimary);
        Assert.Equal(0, decision.ExitCode);
    }

    [Fact(Timeout = 20_000)]
    public async Task StartSwitchDeliversStartQueue()
    {
        await using var fixture = await ClientFixture.StartAsync();
        var runner = fixture.CreateRunner(null, new StringWriter());

        var code = await runner.RunAsync(["/s"]);

        Assert.Equal(0, code);
        var line = Assert.Single(fixture.Server.Lines, static candidate => candidate.Contains("StartQueue", StringComparison.Ordinal));
        Assert.Equal("{\"type\":\"StartQueue\",\"queueName\":\"Main\"}", line);
        var parsed = HostCommandParser.Parse(line);
        var command = Assert.IsType<StartQueue>(parsed.Command);
        Assert.Equal(CliRunner.MainQueueName, command.QueueName);
    }

    private static string UniqueMutexName()
    {
        var name = $@"Local\Idm.Cli.Tests.{Guid.NewGuid():N}";
        Assert.NotEqual(InstanceGuard.DefaultName, name);
        return name;
    }

    private static string UniquePipeName()
    {
        var name = $"Idm.Cli.Test.{Guid.NewGuid():N}";
        Assert.NotEqual(PipeServer.DefaultPipeName, name);
        Assert.NotEqual(PipeClient.DefaultPipeName, name);
        return name;
    }

    private sealed class RecordingCompletion : ICompletionActions
    {
        public List<QueueCompletion> Actions { get; } = [];

        public void Request(QueueCompletion action)
        {
            Actions.Add(action);
        }
    }

    private sealed class ClientFixture : IAsyncDisposable
    {
        private readonly DedicatedMutex _mutex;

        private ClientFixture(string mutexName, string pipeName, DedicatedMutex mutex, RecordingPipeServer server)
        {
            MutexName = mutexName;
            PipeName = pipeName;
            _mutex = mutex;
            Server = server;
        }

        public string MutexName { get; }

        public string PipeName { get; }

        public RecordingPipeServer Server { get; }

        public static async Task<ClientFixture> StartAsync()
        {
            var mutexName = UniqueMutexName();
            var pipeName = UniquePipeName();
            var mutex = new DedicatedMutex(mutexName);
            var server = new RecordingPipeServer(pipeName);
            try
            {
                await server.StartAsync();
                return new ClientFixture(mutexName, pipeName, mutex, server);
            }
            catch
            {
                await server.DisposeAsync();
                mutex.Dispose();
                throw;
            }
        }

        public CliRunner CreateRunner(ICompletionActions? completion, TextWriter error)
        {
            return new CliRunner(MutexName, PipeName, TimeSpan.FromSeconds(3), completion, error);
        }

        public async ValueTask DisposeAsync()
        {
            await Server.DisposeAsync();
            _mutex.Dispose();
        }
    }

    /// <summary>
    /// Holds the test mutex on one thread for the whole async test.
    /// A pool thread that acquires and then returns to the pool can abandon the mutex.
    /// </summary>
    private sealed class DedicatedMutex : IDisposable
    {
        private readonly InstanceGuard _guard;
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _thread;
        private bool _disposed;

        public DedicatedMutex(string name)
        {
            _guard = new InstanceGuard(name);
            Exception? failure = null;
            var acquired = false;
            using var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() =>
            {
                try
                {
                    acquired = _guard.TryAcquire();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                ready.Set();
                if (!acquired || failure is not null)
                {
                    return;
                }

                _release.Wait();
                _guard.Dispose();
            })
            {
                IsBackground = true,
                Name = "IDM test mutex",
            };

            _thread.Start();
            ready.Wait();
            if (failure is not null || !acquired)
            {
                _guard.Dispose();
                if (failure is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                }

                throw new InvalidOperationException("The test mutex was already held.");
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _release.Set();
            if (_thread.IsAlive)
            {
                _thread.Join();
            }

            _release.Dispose();
        }
    }

    /// <summary>
    /// One JSON line per client, then <c>{"ok":true}</c>, the same frame <see cref="PipeServer"/> uses.
    /// </summary>
    private sealed class RecordingPipeServer : IAsyncDisposable
    {
        private readonly string _pipeName;
        private readonly List<string> _lines = [];
        private readonly object _gate = new();
        private readonly CancellationTokenSource _shutdown = new();
        private readonly TaskCompletionSource _listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private NamedPipeServerStream? _active;
        private Task? _run;
        private int _disposed;

        public RecordingPipeServer(string pipeName)
        {
            if (string.IsNullOrWhiteSpace(pipeName) || pipeName == PipeServer.DefaultPipeName)
            {
                throw new ArgumentException("Tests must not listen on the production pipe.", nameof(pipeName));
            }

            _pipeName = pipeName;
        }

        public IReadOnlyList<string> Lines
        {
            get
            {
                lock (_gate)
                {
                    return _lines.ToArray();
                }
            }
        }

        public Task StartAsync()
        {
            _run = RunAsync();
            return _listening.Task;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await _shutdown.CancelAsync();
            NamedPipeServerStream? active;
            lock (_gate)
            {
                active = _active;
            }

            active?.Dispose();

            if (_run is not null)
            {
                try
                {
                    await _run;
                }
                catch (OperationCanceledException)
                {
                }
            }

            _shutdown.Dispose();
        }

        private async Task RunAsync()
        {
            try
            {
                while (!_shutdown.IsCancellationRequested)
                {
                    var pipe = CreatePipe();
                    lock (_gate)
                    {
                        _active = pipe;
                    }

                    try
                    {
                        var pending = pipe.WaitForConnectionAsync(_shutdown.Token);
                        _listening.TrySetResult();
                        await pending;
                        await HandleAsync(pipe, _shutdown.Token);
                    }
                    catch (Exception exception) when (IsShutdown(exception))
                    {
                        break;
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (ReferenceEquals(_active, pipe))
                            {
                                _active = null;
                            }
                        }

                        await pipe.DisposeAsync();
                    }
                }
            }
            catch (Exception exception) when (IsShutdown(exception))
            {
            }
            finally
            {
                _listening.TrySetCanceled(CancellationToken.None);
            }
        }

        private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(
                pipe,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024,
                leaveOpen: true);
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                return;
            }

            Record(line);
            var reply = "{\"ok\":true}\n"u8.ToArray();
            await pipe.WriteAsync(reply, cancellationToken);
            await pipe.FlushAsync(cancellationToken);
            DisconnectQuietly(pipe);
        }

        private void Record(string line)
        {
            lock (_gate)
            {
                _lines.Add(line);
            }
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

        private bool IsShutdown(Exception exception)
        {
            return _shutdown.IsCancellationRequested
                && exception is OperationCanceledException or ObjectDisposedException or IOException or InvalidOperationException;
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
    }
}
