using Idm.Domain.Settings;

namespace Idm.Application.Settings;

/// <summary>
/// Stable names of the settings rows. Each stored value is one JSON document.
/// </summary>
public static class SettingsKeys
{
    /// <summary>JSON array of capture extensions, such as <c>["mp4","mkv"]</c>.</summary>
    public const string CaptureExtensions = "capture-extensions";

    /// <summary>JSON array of sites that must not start automatically. An entry may contain <c>*</c>.</summary>
    public const string SitesNoAutoStart = "sites-no-auto-start";

    /// <summary>JSON array of connection exceptions with a host and a max connection count.</summary>
    public const string ConnectionExceptions = "connection-exceptions";

    /// <summary>JSON TimeSpan string for the connection timeout, such as <c>"00:00:30"</c>.</summary>
    public const string ConnectionTimeout = "connection-timeout";

    /// <summary>JSON number for the global connection limit, such as <c>8</c>.</summary>
    public const string GlobalConnectionLimit = "global-connection-limit";

    /// <summary>
    /// JSON <c>null</c> when the quota is unlimited, or an object with an amount in bytes and a window.
    /// </summary>
    public const string Quota = "quota";

    /// <summary>JSON boolean for silent mode.</summary>
    public const string SilentMode = "silent-mode";

    /// <summary>JSON string <c>"Light"</c> or <c>"Dark"</c>.</summary>
    public const string Theme = "theme";

    /// <summary>JSON string path of the completion wav. An empty string plays nothing.</summary>
    public const string CompletionSound = "completion-sound";

    /// <summary>JSON string path of the failure wav. An empty string plays nothing.</summary>
    public const string FailureSound = "failure-sound";

    /// <summary>JSON string for the modifier that forces capture. The default text is <c>Ctrl</c>.</summary>
    public const string ForceCaptureKey = "force-capture-key";

    /// <summary>JSON string for the modifier that leaves the click to the browser. The default text is <c>Alt</c>.</summary>
    public const string PreventCaptureKey = "prevent-capture-key";

    /// <summary>JSON array of grabber templates the user saved, each under its name.</summary>
    public const string UserProjectTemplates = "user-project-templates";

    /// <summary>JSON array of addresses that connect directly. An entry may contain <c>*</c>.</summary>
    public const string ProxyBypass = "proxy-bypass";

    /// <summary>JSON string for the automatic configuration script. An empty string means no script.</summary>
    public const string ProxyScript = "proxy-script";

    /// <summary>
    /// JSON string for the system proxy the caller already copied.
    /// An empty string means none was copied. This store does not read the operating system.
    /// </summary>
    public const string SystemProxy = "system-proxy";

    /// <summary>JSON array of manual proxies, one address per scheme. An entry has no password.</summary>
    public const string SchemeProxies = "scheme-proxies";

    /// <summary>JSON string path of the scanner executable. An empty string scans nothing.</summary>
    public const string AntivirusExecutable = "antivirus-executable";

    /// <summary>
    /// JSON string of scanner arguments.
    /// The token <c>[File]</c> is the finished file as one argument.
    /// An empty string means that path is the only argument.
    /// </summary>
    public const string AntivirusArguments = "antivirus-arguments";
}

/// <summary>
/// Reads and writes product settings. Each setting is one JSON value under <see cref="SettingsKeys"/>.
/// A missing or unreadable value returns that setting's default and does not change any other key.
/// Cookies and passwords are not part of this store.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads every setting.
    /// Capture extensions, sites that must not start automatically, and connection exceptions
    /// default to empty lists. The connection timeout defaults to <see cref="AppSettings.DefaultConnectionTimeout"/>,
    /// the global connection limit to <see cref="AppSettings.DefaultGlobalConnectionLimit"/>,
    /// the quota to unlimited (null), silent mode to false, the theme to <see cref="AppTheme.Light"/>,
    /// the completion and failure sound paths to empty,
    /// the force key to <see cref="AppSettings.DefaultForceCaptureKey"/>, and the prevent key to <see cref="AppSettings.DefaultPreventCaptureKey"/>.
    /// User project templates default to an empty list.
    /// Proxy bypass and per-scheme proxies default to empty lists.
    /// The configuration script and the copied system proxy default to empty.
    /// The scanner executable path and its argument template default to empty.
    /// </summary>
    AppSettings Load();

    /// <summary>
    /// Writes each field of <paramref name="settings"/> as its own JSON value.
    /// Rows whose keys are not part of this object are left unchanged.
    /// </summary>
    void Save(AppSettings settings);
}
