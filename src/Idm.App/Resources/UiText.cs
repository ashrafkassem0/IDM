using System.Collections;
using System.Globalization;
using System.Resources;
using Idm.Engine.Protocols;

namespace Idm.App.Resources;

/// <summary>
/// Arabic UI text. English resources fill a key the Arabic file does not define.
/// The key name is never shown. A missing pair becomes <see cref="Unavailable"/>.
/// </summary>
public static class UiText
{
    /// <summary>Shown when neither resource file defines the key.</summary>
    public const string Unavailable = "رسالة غير متوفرة";

    private static readonly Dictionary<string, string> _arabic = Load("Idm.App.Resources.Strings.ar.resources");
    private static readonly Dictionary<string, string> _english = Load("Idm.App.Resources.Strings.en.resources");

    /// <summary>
    /// Makes Arabic the current culture and the UI culture for this process.
    /// The lookup itself always reads Arabic first, then English.
    /// </summary>
    public static void UseArabic()
    {
        var arabic = CultureInfo.GetCultureInfo("ar");
        CultureInfo.CurrentCulture = arabic;
        CultureInfo.CurrentUICulture = arabic;
        CultureInfo.DefaultThreadCurrentCulture = arabic;
        CultureInfo.DefaultThreadCurrentUICulture = arabic;
    }

    /// <summary>
    /// Returns the Arabic text for <paramref name="key"/>.
    /// When Arabic has no value, returns the English text.
    /// When both are missing, returns <see cref="Unavailable"/> rather than <paramref name="key"/>.
    /// </summary>
    public static string Get(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return Unavailable;
        }

        if (_arabic.TryGetValue(key, out var arabic))
        {
            return arabic;
        }

        if (_english.TryGetValue(key, out var english))
        {
            return english;
        }

        return Unavailable;
    }

    /// <summary>
    /// Translates an engine failure to UI text.
    /// Resume and protocol failures use their codes, such as <c>ResumeNotSupported</c>.
    /// <see cref="Exception.Message"/> is not the user text.
    /// </summary>
    public static string ForException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var code = CodeOf(exception);
        return code is null ? Get("Startup.Failed") : Get(code);
    }

    private static string? CodeOf(Exception exception)
    {
        return exception switch
        {
            ResumeRejectedException rejected => Enum.GetName(rejected.Reason),
            ProtocolNotSupportedException => "ProtocolNotSupported",
            _ => null,
        };
    }

    private static Dictionary<string, string> Load(string name)
    {
        var assembly = typeof(UiText).Assembly;
        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            var names = string.Join(", ", assembly.GetManifestResourceNames());
            throw new InvalidOperationException($"Resource '{name}' was not found. Manifest resources: {names}");
        }

        using var reader = new ResourceReader(stream);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in reader)
        {
            if (entry.Key is string key && entry.Value is string value && !string.IsNullOrWhiteSpace(value))
            {
                values.Add(key, value);
            }
        }

        return values;
    }
}
