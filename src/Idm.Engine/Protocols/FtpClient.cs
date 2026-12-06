using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Idm.Domain.Secrets;

namespace Idm.Engine.Protocols;

/// <summary>
/// Control connection for one FTP transfer.
/// The production client opens a TCP socket. Tests supply a double.
/// </summary>
internal interface IFtpCommandChannel : IAsyncDisposable
{
    /// <summary>Reads the next FTP reply, including a multi-line reply.</summary>
    Task<string> ReadReplyAsync(CancellationToken cancellationToken);

    /// <summary>Sends one command line. The caller decides what is logged.</summary>
    Task SendCommandAsync(string command, CancellationToken cancellationToken);

    /// <summary>Connects the passive data socket described by the PASV reply.</summary>
    Task<Stream> OpenPassiveDataAsync(IPEndPoint endpoint, CancellationToken cancellationToken);
}

/// <summary>
/// Reads an FTP file from a byte offset.
/// Opens the control channel, sends USER and PASS, then PASV when passive mode is on,
/// then REST at the segment offset and RETR.
/// The PASS command is not written to <see cref="Trace"/> or to the optional command log.
/// </summary>
public sealed class FtpClient : IProtocolClient, IDisposable
{
    /// <summary>
    /// Command trace. Lines are the commands that were sent, except PASS.
    /// The password is never written here.
    /// </summary>
    internal static TraceSource Trace { get; } = new("Idm.Engine.Protocols.Ftp", SourceLevels.Information);

    private readonly string _userName;
    private readonly string _secretId;
    private readonly Func<string, string> _readSecret;
    private readonly bool _passive;
    private readonly IFtpCommandChannel? _channel;
    private readonly Action<string>? _commandLog;
    private int _disposed;

    /// <summary>
    /// Creates a client that logs in with <paramref name="userName"/> and the vault secret
    /// <paramref name="secretId"/>. When <paramref name="passive"/> is true, the transfer uses PASV.
    /// </summary>
    /// <param name="readSecret">
    /// Store read. It is called with <paramref name="secretId"/> and returns the password.
    /// The password is sent as PASS and is not logged.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="userName"/> is blank or not usable, or <paramref name="secretId"/> is not a vault id.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="readSecret"/> is null.</exception>
    public FtpClient(string userName, string secretId, Func<string, string> readSecret, bool passive = true)
        : this(userName, secretId, readSecret, passive, channel: null, commandLog: null)
    {
    }

    /// <summary>
    /// Creates a client on an already open control channel.
    /// <paramref name="commandLog"/> receives every command except PASS.
    /// </summary>
    internal FtpClient(
        string userName,
        string secretId,
        Func<string, string> readSecret,
        bool passive,
        IFtpCommandChannel? channel,
        Action<string>? commandLog)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        if (userName.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new ArgumentException("The user name is not valid.", nameof(userName));
        }

        if (!SecretId.IsValid(secretId))
        {
            throw new ArgumentException("The vault identifier is not valid.", nameof(secretId));
        }

        ArgumentNullException.ThrowIfNull(readSecret);
        _userName = userName;
        _secretId = secretId;
        _readSecret = readSecret;
        _passive = passive;
        _channel = channel;
        _commandLog = commandLog;
    }

    /// <summary>
    /// Account name and vault id. The password is not part of this text.
    /// </summary>
    public override string ToString() =>
        $"FtpClient user={_userName} secretId={_secretId} passive={_passive}";

    /// <summary>
    /// Opens the control channel, logs in, and reads <paramref name="address"/> from <paramref name="start"/>.
    /// When passive mode is on, PASV is sent before REST and RETR.
    /// REST uses <paramref name="start"/> as the segment offset.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="address"/> is null.</exception>
    /// <exception cref="ArgumentException">The address is not an absolute ftp URI with a file path.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The byte range is not valid.</exception>
    /// <exception cref="ObjectDisposedException">This client was disposed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The server refused a command, or passive mode is off so no data connection can be opened.
    /// The message does not contain the password.
    /// </exception>
    public async Task<ProtocolReadResult> ReadRangeAsync(
        Uri address,
        long start,
        long? end,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!address.IsAbsoluteUri)
        {
            throw new ArgumentException("The address must be absolute.", nameof(address));
        }

        if (!string.Equals(address.Scheme, Uri.UriSchemeFtp, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("FtpClient only reads ftp addresses.", nameof(address));
        }

        if (string.IsNullOrEmpty(address.Host))
        {
            throw new ArgumentException("The address host is empty.", nameof(address));
        }

        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Start must be zero or greater.");
        }

        if (end is long inclusiveEnd && inclusiveEnd < start)
        {
            throw new ArgumentOutOfRangeException(
                nameof(end),
                end,
                "End must be greater than or equal to start.");
        }

        var path = FilePath(address);
        var channel = _channel;
        var createdChannel = false;
        Stream? data = null;
        try
        {
            if (channel is null)
            {
                channel = await TcpFtpChannel.ConnectAsync(address, cancellationToken).ConfigureAwait(false);
                createdChannel = true;
            }

            await ExpectAsync(channel, 220, cancellationToken).ConfigureAwait(false);
            await SendAsync(channel, "USER " + _userName, cancellationToken).ConfigureAwait(false);
            var userReply = await ReadCodeAsync(channel, cancellationToken).ConfigureAwait(false);
            if (userReply == 331)
            {
                var password = ReadPassword();
                await SendAsync(channel, "PASS " + password, cancellationToken).ConfigureAwait(false);
                await ExpectAsync(channel, 230, cancellationToken).ConfigureAwait(false);
            }
            else if (userReply != 230)
            {
                throw new InvalidOperationException($"FTP replied {userReply.ToString(CultureInfo.InvariantCulture)}.");
            }

            await SendAsync(channel, "TYPE I", cancellationToken).ConfigureAwait(false);
            await ExpectAsync(channel, 200, cancellationToken).ConfigureAwait(false);

            if (!_passive)
            {
                throw new InvalidOperationException("FTP passive mode is off.");
            }

            await SendAsync(channel, "PASV", cancellationToken).ConfigureAwait(false);
            var passiveReply = await ExpectAsync(channel, 227, cancellationToken).ConfigureAwait(false);
            var endpoint = ParsePassiveEndpoint(passiveReply);
            data = await channel.OpenPassiveDataAsync(endpoint, cancellationToken).ConfigureAwait(false);

            var offset = start.ToString(CultureInfo.InvariantCulture);
            await SendAsync(channel, "REST " + offset, cancellationToken).ConfigureAwait(false);
            await ExpectAsync(channel, 350, cancellationToken).ConfigureAwait(false);
            await SendAsync(channel, "RETR " + path, cancellationToken).ConfigureAwait(false);
            var transferCode = await ReadCodeAsync(channel, cancellationToken).ConfigureAwait(false);
            if (transferCode is not 150 and not 125)
            {
                throw new InvalidOperationException(
                    $"FTP replied {transferCode.ToString(CultureInfo.InvariantCulture)}.");
            }

            var body = end is long last ? new LimitedStream(data, last - start + 1) : data;
            data = null;
            var transfer = new FtpTransfer(body, channel);
            createdChannel = false;
            return new ProtocolReadResult(body, transferCode, transfer, start, totalLength: null);
        }
        catch
        {
            if (data is not null)
            {
                await data.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (createdChannel && channel is not null)
            {
                await channel.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Rejects later reads. An open transfer keeps its own control channel.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        GC.SuppressFinalize(this);
    }

    private string ReadPassword()
    {
        var password = _readSecret(_secretId);
        if (string.IsNullOrEmpty(password) || password.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new InvalidOperationException("The saved password could not be used.");
        }

        return password;
    }

    private async Task SendAsync(IFtpCommandChannel channel, string command, CancellationToken cancellationToken)
    {
        // PASS is sent on the control channel and is never written to the log or the trace.
        if (!IsPassCommand(command))
        {
            _commandLog?.Invoke(command);
            Trace.TraceEvent(TraceEventType.Information, 0, command);
        }

        await channel.SendCommandAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsPassCommand(string command) =>
        command.Equals("PASS", StringComparison.OrdinalIgnoreCase)
        || command.StartsWith("PASS ", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> ExpectAsync(
        IFtpCommandChannel channel,
        int code,
        CancellationToken cancellationToken)
    {
        var reply = await channel.ReadReplyAsync(cancellationToken).ConfigureAwait(false);
        var actual = ReadCode(reply);
        if (actual != code)
        {
            throw new InvalidOperationException($"FTP replied {actual.ToString(CultureInfo.InvariantCulture)}.");
        }

        return reply;
    }

    private static async Task<int> ReadCodeAsync(IFtpCommandChannel channel, CancellationToken cancellationToken)
    {
        var reply = await channel.ReadReplyAsync(cancellationToken).ConfigureAwait(false);
        return ReadCode(reply);
    }

    private static int ReadCode(string reply)
    {
        if (reply.Length >= 3
            && int.TryParse(reply.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var code))
        {
            return code;
        }

        throw new InvalidOperationException("The FTP reply was not understood.");
    }

    private static IPEndPoint ParsePassiveEndpoint(string reply)
    {
        var open = reply.LastIndexOf('(');
        var close = reply.LastIndexOf(')');
        if (open < 0 || close <= open)
        {
            throw new InvalidOperationException("FTP passive reply did not include an endpoint.");
        }

        var parts = reply.Substring(open + 1, close - open - 1).Split(',');
        if (parts.Length != 6
            || !int.TryParse(parts[4].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var high)
            || !int.TryParse(parts[5].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var low)
            || high is < 0 or > 255
            || low is < 0 or > 255)
        {
            throw new InvalidOperationException("FTP passive reply did not include an endpoint.");
        }

        var addressText = string.Join(
            '.',
            parts[0].Trim(),
            parts[1].Trim(),
            parts[2].Trim(),
            parts[3].Trim());
        if (!IPAddress.TryParse(addressText, out var address))
        {
            throw new InvalidOperationException("FTP passive reply did not include an endpoint.");
        }

        var port = (high << 8) + low;
        if (port == 0)
        {
            throw new InvalidOperationException("FTP passive reply did not include an endpoint.");
        }

        return new IPEndPoint(address, port);
    }

    private static string FilePath(Uri address)
    {
        var path = Uri.UnescapeDataString(address.AbsolutePath);
        if (string.IsNullOrEmpty(path) || path == "/" || path.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new ArgumentException("The FTP address has no file path.", nameof(address));
        }

        return path;
    }

    private sealed class TcpFtpChannel : IFtpCommandChannel
    {
        private readonly TcpClient _control;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;

        private TcpFtpChannel(TcpClient control, Stream stream)
        {
            _control = control;
            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            _reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            _writer = new StreamWriter(stream, encoding, leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true,
            };
        }

        public static async Task<TcpFtpChannel> ConnectAsync(Uri address, CancellationToken cancellationToken)
        {
            var control = new TcpClient
            {
                NoDelay = true,
            };
            try
            {
                await control.ConnectAsync(address.IdnHost, address.Port, cancellationToken).ConfigureAwait(false);
                return new TcpFtpChannel(control, control.GetStream());
            }
            catch
            {
                control.Dispose();
                throw;
            }
        }

        public async Task<string> ReadReplyAsync(CancellationToken cancellationToken)
        {
            var first = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (!IsReplyLine(first))
            {
                throw new InvalidOperationException("The FTP reply was not understood.");
            }

            if (first[3] == ' ')
            {
                return first;
            }

            if (first[3] != '-')
            {
                throw new InvalidOperationException("The FTP reply was not understood.");
            }

            var code = first[..3];
            var text = new StringBuilder(first);
            for (var extra = 0; extra < 64; extra++)
            {
                var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                text.Append('\n');
                text.Append(line);
                if (line.Length >= 4 && line.StartsWith(code, StringComparison.Ordinal) && line[3] == ' ')
                {
                    return text.ToString();
                }
            }

            throw new InvalidOperationException("The FTP reply was not understood.");
        }

        public Task SendCommandAsync(string command, CancellationToken cancellationToken)
        {
            return _writer.WriteLineAsync(command.AsMemory(), cancellationToken);
        }

        public async Task<Stream> OpenPassiveDataAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
        {
            var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                await socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                _writer.Dispose();
                _reader.Dispose();
            }
            finally
            {
                _control.Dispose();
            }

            return ValueTask.CompletedTask;
        }

        private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
        {
            var line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null || line.Length > 4096)
            {
                throw new InvalidOperationException("The FTP reply was not understood.");
            }

            return line;
        }

        private static bool IsReplyLine(string line)
        {
            return line.Length >= 4
                && char.IsDigit(line[0])
                && char.IsDigit(line[1])
                && char.IsDigit(line[2]);
        }
    }

    private sealed class FtpTransfer : IDisposable, IAsyncDisposable
    {
        private readonly Stream _body;
        private readonly IFtpCommandChannel _channel;
        private int _disposed;

        public FtpTransfer(Stream body, IFtpCommandChannel channel)
        {
            _body = body;
            _channel = channel;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _body.Dispose();
            }
            finally
            {
                _channel.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await _body.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await _channel.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private sealed class LimitedStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public LimitedStream(Stream inner, long count)
        {
            _inner = inner;
            _remaining = count;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            if (_remaining <= 0 || buffer.IsEmpty)
            {
                return 0;
            }

            var allowed = (int)Math.Min(buffer.Length, _remaining);
            var read = _inner.Read(buffer[..allowed]);
            _remaining -= read;
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_remaining <= 0 || buffer.IsEmpty)
            {
                return 0;
            }

            var allowed = (int)Math.Min(buffer.Length, _remaining);
            var read = await _inner.ReadAsync(buffer[..allowed], cancellationToken).ConfigureAwait(false);
            _remaining -= read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
