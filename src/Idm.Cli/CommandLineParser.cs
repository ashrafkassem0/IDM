using System.Text;
using Idm.Domain.Intake;

namespace Idm.Cli;

/// <summary>
/// Reads the documented IDM switches into a command.
/// A single argument that contains whitespace is treated as a command line; otherwise each argument is one shell token.
/// This type does not open a named pipe, a socket, or a file.
/// <c>/q</c> and <c>/h</c> are stored on the command and are not executed here.
/// </summary>
public static class CommandLineParser
{
    private enum SwitchKind
    {
        Download,
        Path,
        FileName,
        StartQueue,
        Silent,
        Queue,
        ExitAfterSuccess,
        HangUp,
    }

    /// <summary>
    /// Parses <paramref name="args"/> into a download command or a start-queue command.
    /// </summary>
    public static CommandLineParseResult Parse(params string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return CommandLineParseResult.Failure("A command requires /d or /s.");
        }

        if (args.Length == 1 && args[0] is not null && HasWhiteSpace(args[0]))
        {
            if (!TrySplit(args[0], out var tokens, out var splitError))
            {
                return CommandLineParseResult.Failure(splitError!);
            }

            return ParseTokens(tokens);
        }

        return ParseTokens(args);
    }

    private static CommandLineParseResult ParseTokens(IReadOnlyList<string> args)
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? url = null;
        string? localPath = null;
        string? localFileName = null;
        var sawDownload = false;
        var sawPath = false;
        var sawFile = false;
        var sawStart = false;
        var silent = false;
        var requestsQueued = false;
        var exitAfterSuccess = false;
        var hangUpAfterSuccess = false;

        for (var index = 0; index < args.Count; index++)
        {
            var raw = args[index];
            if (string.IsNullOrWhiteSpace(raw))
            {
                errors.Add("A command argument is empty.");
                continue;
            }

            var token = raw.Trim();
            if (!token.StartsWith('/'))
            {
                errors.Add($"Unexpected argument '{token}'.");
                continue;
            }

            if (!TryClassify(token, out var kind, out var canonical))
            {
                errors.Add($"Unknown switch {token}.");
                continue;
            }

            if (!seen.Add(canonical))
            {
                errors.Add($"Switch {canonical} is repeated.");
                if (TakesValue(kind))
                {
                    SkipValue(args, ref index);
                }

                continue;
            }

            switch (kind)
            {
                case SwitchKind.Download:
                    sawDownload = true;
                    if (!TryReadValue(args, ref index, out var urlValue) || string.IsNullOrWhiteSpace(urlValue))
                    {
                        errors.Add("/d requires a URL.");
                        break;
                    }

                    if (!TryShapeUrl(urlValue, out var shaped, out var shapeError))
                    {
                        errors.Add(shapeError!);
                        break;
                    }

                    url = shaped;
                    break;

                case SwitchKind.Path:
                    sawPath = true;
                    if (!TryReadValue(args, ref index, out var pathValue) || string.IsNullOrWhiteSpace(pathValue))
                    {
                        errors.Add("/p requires a local path.");
                        break;
                    }

                    localPath = pathValue.Trim();
                    break;

                case SwitchKind.FileName:
                    sawFile = true;
                    if (!TryReadValue(args, ref index, out var fileValue) || string.IsNullOrWhiteSpace(fileValue))
                    {
                        errors.Add("/f requires a local file name.");
                        break;
                    }

                    localFileName = fileValue.Trim();
                    break;

                case SwitchKind.StartQueue:
                    sawStart = true;
                    break;

                case SwitchKind.Silent:
                    silent = true;
                    break;

                case SwitchKind.Queue:
                    requestsQueued = true;
                    break;

                case SwitchKind.ExitAfterSuccess:
                    exitAfterSuccess = true;
                    break;

                case SwitchKind.HangUp:
                    hangUpAfterSuccess = true;
                    break;
            }
        }

        var sawModifier = sawDownload || sawPath || sawFile || silent || requestsQueued || exitAfterSuccess || hangUpAfterSuccess;
        if (sawStart && (sawModifier || errors.Count > 0))
        {
            errors.Add("/s starts the queue by itself.");
        }

        if (!sawDownload)
        {
            if (requestsQueued)
            {
                errors.Add("/a works only together with /d.");
            }

            if (hangUpAfterSuccess)
            {
                errors.Add("/h works only together with /d.");
            }

            if (silent)
            {
                errors.Add("/n works only together with /d.");
            }

            if (exitAfterSuccess)
            {
                errors.Add("/q works only together with /d.");
            }

            if (sawFile)
            {
                errors.Add("/f works only together with /d.");
            }

            if (sawPath)
            {
                errors.Add("/p works only together with /d.");
            }
        }

        if (errors.Count > 0)
        {
            return CommandLineParseResult.Failure(errors.ToArray());
        }

        if (sawStart)
        {
            return CommandLineParseResult.Success(new StartQueueCommand());
        }

        if (sawDownload && url is not null)
        {
            return CommandLineParseResult.Success(new DownloadCommand(
                url,
                localPath,
                localFileName,
                silent,
                requestsQueued,
                exitAfterSuccess,
                hangUpAfterSuccess));
        }

        return CommandLineParseResult.Failure("A command requires /d or /s.");
    }

    /// <summary>
    /// Keeps the address text for a later check. A missing scheme is rejected here.
    /// Allowed schemes and the host are left for that later check. Nothing is contacted.
    /// </summary>
    private static bool TryShapeUrl(string text, out string url, out string? error)
    {
        url = text.Trim();
        if (!HasScheme(url))
        {
            error = "The address is not absolute.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool HasScheme(string url)
    {
        var separator = url.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return false;
        }

        if (!char.IsAsciiLetter(url[0]))
        {
            return false;
        }

        for (var index = 1; index < separator; index++)
        {
            var character = url[index];
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryClassify(string token, out SwitchKind kind, out string canonical)
    {
        if (token.Equals("/d", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.Download;
            canonical = "/d";
            return true;
        }

        if (token.Equals("/p", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.Path;
            canonical = "/p";
            return true;
        }

        if (token.Equals("/f", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.FileName;
            canonical = "/f";
            return true;
        }

        if (token.Equals("/s", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.StartQueue;
            canonical = "/s";
            return true;
        }

        if (token.Equals("/q", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.ExitAfterSuccess;
            canonical = "/q";
            return true;
        }

        if (token.Equals("/h", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.HangUp;
            canonical = "/h";
            return true;
        }

        if (token.Equals("/n", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.Silent;
            canonical = "/n";
            return true;
        }

        if (token.Equals("/a", StringComparison.OrdinalIgnoreCase))
        {
            kind = SwitchKind.Queue;
            canonical = "/a";
            return true;
        }

        kind = default;
        canonical = string.Empty;
        return false;
    }

    private static bool TakesValue(SwitchKind kind)
    {
        return kind is SwitchKind.Download or SwitchKind.Path or SwitchKind.FileName;
    }

    private static bool TryReadValue(IReadOnlyList<string> args, ref int index, out string value)
    {
        var next = index + 1;
        if (next >= args.Count || IsSwitchToken(args[next]))
        {
            value = string.Empty;
            return false;
        }

        value = args[next] ?? string.Empty;
        index = next;
        return true;
    }

    private static void SkipValue(IReadOnlyList<string> args, ref int index)
    {
        TryReadValue(args, ref index, out _);
    }

    private static bool IsSwitchToken(string? token)
    {
        return !string.IsNullOrWhiteSpace(token) && token.TrimStart().StartsWith('/');
    }

    private static bool HasWhiteSpace(string text)
    {
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TrySplit(string commandLine, out List<string> tokens, out string? error)
    {
        tokens = [];
        error = null;
        var current = new StringBuilder();
        var inQuotes = false;
        var tokenStarted = false;

        foreach (var character in commandLine)
        {
            if (character == '"')
            {
                inQuotes = !inQuotes;
                tokenStarted = true;
                continue;
            }

            if (!inQuotes && char.IsWhiteSpace(character))
            {
                if (tokenStarted)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    tokenStarted = false;
                }

                continue;
            }

            current.Append(character);
            tokenStarted = true;
        }

        if (inQuotes)
        {
            error = "A quoted value is missing its closing quote.";
            tokens = [];
            return false;
        }

        if (tokenStarted)
        {
            tokens.Add(current.ToString());
        }

        return true;
    }
}

/// <summary>
/// A command produced from switches. The pipe transport is not part of this value.
/// </summary>
public abstract record CliCommand;

/// <summary>
/// Download one address. <see cref="ExitAfterSuccess"/> and <see cref="HangUpAfterSuccess"/> are flags only.
/// </summary>
public sealed record DownloadCommand : CliCommand
{
    /// <summary>
    /// Stores the download request. <paramref name="url"/> is kept as text for a later validation step.
    /// </summary>
    public DownloadCommand(
        string url,
        string? localPath,
        string? localFileName,
        bool silent,
        bool requestsQueued,
        bool exitAfterSuccess,
        bool hangUpAfterSuccess)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        Url = url;
        LocalPath = string.IsNullOrWhiteSpace(localPath) ? null : localPath;
        LocalFileName = string.IsNullOrWhiteSpace(localFileName) ? null : localFileName;
        Silent = silent;
        RequestsQueued = requestsQueued;
        ExitAfterSuccess = exitAfterSuccess;
        HangUpAfterSuccess = hangUpAfterSuccess;
        Intent = new DownloadIntent(Url, IntentSource.CommandLine, suggestedFileName: LocalFileName);
    }

    /// <summary>Address from <c>/d</c>, trimmed and still unchecked against the network.</summary>
    public string Url { get; }

    /// <summary>Save folder from <c>/p</c>, when one was supplied.</summary>
    public string? LocalPath { get; }

    /// <summary>Local file name from <c>/f</c>, when one was supplied.</summary>
    public string? LocalFileName { get; }

    /// <summary>True when <c>/n</c> requested silent mode for this process.</summary>
    public bool Silent { get; }

    /// <summary>True when <c>/a</c> requested the download to be stored as Queued and not started.</summary>
    public bool RequestsQueued { get; }

    /// <summary>True when <c>/q</c> was set. The parser does not exit.</summary>
    public bool ExitAfterSuccess { get; }

    /// <summary>True when <c>/h</c> was set. The parser does not hang up a connection.</summary>
    public bool HangUpAfterSuccess { get; }

    /// <summary>
    /// The same address and file name, shaped as a <see cref="DownloadIntent"/> for a later validation step.
    /// </summary>
    public DownloadIntent Intent { get; }
}

/// <summary>
/// Starts the queue in the scheduler. Produced only when <c>/s</c> is the whole command.
/// </summary>
public sealed record StartQueueCommand : CliCommand;

/// <summary>
/// Outcome of parsing one command line. Failure is a list of errors, not an exception.
/// </summary>
public sealed class CommandLineParseResult
{
    private static readonly IReadOnlyList<string> _noErrors = [];

    private CommandLineParseResult(CliCommand? command, IReadOnlyList<string> errors)
    {
        Command = command;
        Errors = errors;
    }

    /// <summary>True when <see cref="Command"/> is present.</summary>
    public bool Succeeded => Command is not null;

    /// <summary>The parsed command, when <see cref="Succeeded"/> is true.</summary>
    public CliCommand? Command { get; }

    /// <summary>Empty on success. One or more messages when the switches are rejected.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>A successful parse of <paramref name="command"/>.</summary>
    public static CommandLineParseResult Success(CliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new CommandLineParseResult(command, _noErrors);
    }

    /// <summary>A rejected command line. At least one error is required.</summary>
    public static CommandLineParseResult Failure(params string[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0)
        {
            throw new ArgumentException("A failed parse needs at least one error.", nameof(errors));
        }

        var copy = new string[errors.Length];
        for (var index = 0; index < errors.Length; index++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(errors[index]);
            copy[index] = errors[index];
        }

        return new CommandLineParseResult(null, copy);
    }
}
