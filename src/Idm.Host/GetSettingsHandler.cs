using System.Text.Json;
using Idm.Application.Settings;
using Idm.Domain.Settings;
using Idm.Infrastructure.Persistence;

namespace Idm.Host;

/// <summary>
/// Answers the native-messaging command <see cref="CommandName"/> from the settings store.
/// The reply carries capture extensions, sites that must not start automatically, and the force and prevent keys.
/// This type does not download a file and does not open a socket.
/// </summary>
public sealed class GetSettingsHandler : IDisposable
{
    /// <summary>JSON property that names the command.</summary>
    public const string CommandField = "command";

    /// <summary>Command the extension sends when it needs capture rules.</summary>
    public const string CommandName = "GetSettings";

    private readonly ISettingsStore _store;
    private readonly IdmDb? _database;

    /// <summary>Reads settings from <paramref name="store"/>.</summary>
    public GetSettingsHandler(ISettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    private GetSettingsHandler(IdmDb database)
        : this(new SqliteSettingsStore(database))
    {
        _database = database;
    }

    /// <summary>
    /// Reads <paramref name="store"/> and, when its capture list is empty, the extensions stored on categories.
    /// This handler closes <paramref name="database"/> when it is disposed.
    /// </summary>
    public GetSettingsHandler(ISettingsStore store, IdmDb database)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(database);
        _store = store;
        _database = database;
    }

    /// <summary>
    /// Opens the same settings database the desktop app uses.
    /// The caller disposes this handler to close that file.
    /// </summary>
    public static GetSettingsHandler OpenUserSettings()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var path = Path.Combine(folder, "IDM", "idm.sqlite");
        return new GetSettingsHandler(new IdmDb(path));
    }

    /// <summary>True when <paramref name="message"/> asks for capture settings.</summary>
    public static bool Matches(NativeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.TryGetString(CommandField, out var command)
            && string.Equals(command, CommandName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Loads capture extensions, the do-not-start site list, and the two keys.
    /// Missing keys come back as Ctrl to force and Alt to prevent.
    /// </summary>
    public CaptureSettingsSnapshot Handle()
    {
        var settings = _store.Load();
        var extensions = settings.CaptureExtensions;
        if (extensions.Count == 0 && _database is not null)
        {
            extensions = ReadCategoryExtensions();
        }

        return new CaptureSettingsSnapshot(
            extensions,
            settings.SiteExceptions,
            settings.ForceCaptureKey,
            settings.PreventCaptureKey);
    }

    private IReadOnlyList<string> ReadCategoryExtensions()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extensions = new List<string>();
        using var command = _database!.Connection.CreateCommand();
        command.CommandText = "SELECT Extensions FROM Categories;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(0))
            {
                continue;
            }

            string[]? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<string[]>(reader.GetString(0));
            }
            catch (JsonException)
            {
                continue;
            }

            if (parsed is null)
            {
                continue;
            }

            foreach (var extension in parsed)
            {
                var core = extension.Trim().TrimStart('.');
                if (core.Length == 0 || !seen.Add(core))
                {
                    continue;
                }

                extensions.Add(core);
            }
        }

        return extensions;
    }

    /// <summary>Closes the database this handler opened, if it opened one.</summary>
    public void Dispose() => _database?.Dispose();
}

/// <summary>
/// Capture rules returned to the extension. The lists are the ones stored in settings.
/// </summary>
public sealed class CaptureSettingsSnapshot
{
    /// <summary>Copies the four capture fields the extension needs.</summary>
    public CaptureSettingsSnapshot(
        IReadOnlyList<string> captureExtensions,
        IReadOnlyList<string> siteExceptions,
        string forceKey,
        string preventKey)
    {
        ArgumentNullException.ThrowIfNull(captureExtensions);
        ArgumentNullException.ThrowIfNull(siteExceptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(forceKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(preventKey);

        CaptureExtensions = captureExtensions;
        SiteExceptions = siteExceptions;
        ForceKey = forceKey;
        PreventKey = preventKey;
    }

    /// <summary>Extensions captured from the browser.</summary>
    public IReadOnlyList<string> CaptureExtensions { get; }

    /// <summary>Sites that must not start automatically.</summary>
    public IReadOnlyList<string> SiteExceptions { get; }

    /// <summary>Modifier that forces capture.</summary>
    public string ForceKey { get; }

    /// <summary>Modifier that leaves the click to the browser.</summary>
    public string PreventKey { get; }
}
