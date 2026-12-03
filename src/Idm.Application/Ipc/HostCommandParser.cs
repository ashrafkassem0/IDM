using System.Text.Json;

namespace Idm.Application.Ipc;

/// <summary>
/// Parses one JSON object into a <see cref="HostCommand"/>.
/// Malformed client input returns a failed result and does not throw.
/// </summary>
public static class HostCommandParser
{
    private const string TypePropertyName = "type";
    private const string UrlPropertyName = "url";
    private const string QueueNamePropertyName = "queueName";

    public static HostCommandParseResult Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return HostCommandParseResult.Failure("Command JSON is empty.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return HostCommandParseResult.Failure("Command JSON must be an object.");
            }

            var root = document.RootElement;
            if (!TryGetString(root, TypePropertyName, out var type))
            {
                return HostCommandParseResult.Failure("Command JSON is missing the type field.");
            }

            return type switch
            {
                Ping.TypeName => HostCommandParseResult.Success(new Ping()),
                AddDownload.TypeName => ParseAddDownload(root),
                StartQueue.TypeName => ParseStartQueue(root),
                _ => HostCommandParseResult.Failure("Unknown command type."),
            };
        }
        catch (JsonException)
        {
            return HostCommandParseResult.Failure("Command JSON is malformed.");
        }
    }

    private static HostCommandParseResult ParseAddDownload(JsonElement root)
    {
        if (!TryGetString(root, UrlPropertyName, out var url))
        {
            return HostCommandParseResult.Failure("AddDownload requires a url string.");
        }

        return HostCommandParseResult.Success(new AddDownload(url));
    }

    private static HostCommandParseResult ParseStartQueue(JsonElement root)
    {
        if (!TryGetString(root, QueueNamePropertyName, out var queueName))
        {
            return HostCommandParseResult.Failure("StartQueue requires a queueName string.");
        }

        return HostCommandParseResult.Success(new StartQueue(queueName));
    }

    private static bool TryGetString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var text = property.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        value = text;
        return true;
    }
}

/// <summary>
/// Outcome of parsing one command line. Failure is a result, not an exception.
/// </summary>
public sealed record HostCommandParseResult
{
    private HostCommandParseResult(HostCommand? command, string? error)
    {
        Command = command;
        Error = error;
    }

    public bool Succeeded => Command is not null;

    public HostCommand? Command { get; }

    public string? Error { get; }

    public static HostCommandParseResult Success(HostCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new HostCommandParseResult(command, null);
    }

    public static HostCommandParseResult Failure(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new HostCommandParseResult(null, error);
    }
}
