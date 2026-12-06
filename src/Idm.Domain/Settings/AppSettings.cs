using Idm.Domain;
using Idm.Domain.Grabber;

namespace Idm.Domain.Settings;

/// <summary>Light or dark interface.</summary>
public enum AppTheme
{
    /// <summary>Light interface.</summary>
    Light,

    /// <summary>Dark interface.</summary>
    Dark,
}

/// <summary>
/// A transfer cap shared by every worker. Null on <see cref="AppSettings"/> means the cap is off.
/// </summary>
public sealed record Quota
{
    /// <summary>Stores a byte allowance and the length of the window it refills on.</summary>
    public Quota(long amountBytes, TimeSpan window)
    {
        if (amountBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountBytes), amountBytes, "The quota amount cannot be negative.");
        }

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), window, "The quota window must be longer than zero.");
        }

        AmountBytes = amountBytes;
        Window = window;
    }

    /// <summary>Bytes that may be written during <see cref="Window"/>.</summary>
    public long AmountBytes { get; }

    /// <summary>How long the allowance lasts before it refills.</summary>
    public TimeSpan Window { get; }
}

/// <summary>A host pattern and the most connections a matching download may hold.</summary>
public sealed record HostConnectionLimit
{
    /// <summary>
    /// Stores one connection exception. <paramref name="host"/> may contain <c>*</c>.
    /// </summary>
    public HostConnectionLimit(string host, int maxConnections)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (maxConnections < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConnections), maxConnections, "Max connections must be at least 1.");
        }

        Host = host;
        MaxConnections = maxConnections;
    }

    /// <summary>Host pattern, such as <c>*.example.com</c>.</summary>
    public string Host { get; }

    /// <summary>Most connections a matching host may use.</summary>
    public int MaxConnections { get; }
}

/// <summary>
/// One manual proxy for a single address scheme.
/// The value is text. It does not open a socket and it does not store a password.
/// </summary>
public sealed record SchemeProxy
{
    /// <summary>
    /// Stores the scheme and the proxy used for it.
    /// Both sides are trimmed. A blank side is rejected.
    /// </summary>
    /// <param name="scheme">Address scheme, such as <c>https</c> or <c>ftp</c>.</param>
    /// <param name="address">Proxy for that scheme. This is not a password.</param>
    public SchemeProxy(string scheme, string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        Scheme = scheme.Trim();
        Address = address.Trim();
    }

    /// <summary>Address scheme, such as <c>https</c> or <c>ftp</c>.</summary>
    public string Scheme { get; }

    /// <summary>Proxy for <see cref="Scheme"/>. This is not a password.</summary>
    public string Address { get; }
}

/// <summary>
/// Options kept on the settings object. Nothing is read from or written to disk.
/// Proxy bypass, the configuration script, the copied system proxy, and per-scheme proxies are stored here too.
/// </summary>
public sealed record AppSettings
{
    /// <summary>Connection timeout used when the caller omits one, or when a stored value cannot be read.</summary>
    public static readonly TimeSpan DefaultConnectionTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Global connection limit used when the caller omits one, or when a stored value cannot be read.</summary>
    public const int DefaultGlobalConnectionLimit = 8;

    /// <summary>Force key used when the caller omits one, or when a stored value cannot be read.</summary>
    public const string DefaultForceCaptureKey = "Ctrl";

    /// <summary>Prevent key used when the caller omits one, or when a stored value cannot be read.</summary>
    public const string DefaultPreventCaptureKey = "Alt";

    /// <summary>
    /// Stores capture extensions, site and connection exceptions, an optional quota, the theme, silent mode,
    /// the connection timeout, the global connection limit, and the optional completion and failure sounds.
    /// A null <paramref name="connectionTimeout"/> uses <see cref="DefaultConnectionTimeout"/>.
    /// A null <paramref name="globalConnectionLimit"/> uses <see cref="DefaultGlobalConnectionLimit"/>.
    /// A null or blank sound path stores an empty path, which means that event stays silent.
    /// A null or blank <paramref name="forceCaptureKey"/> uses <see cref="DefaultForceCaptureKey"/>.
    /// A null or blank <paramref name="preventCaptureKey"/> uses <see cref="DefaultPreventCaptureKey"/>.
    /// A null <paramref name="userTemplates"/> stores an empty list. Names in that list are unique, ignoring case.
    /// A null <paramref name="proxyBypass"/> or <paramref name="schemeProxies"/> stores an empty list.
    /// A null or blank <paramref name="proxyScript"/> stores an empty script, which means no script is configured.
    /// A null or blank <paramref name="systemProxy"/> stores an empty string, which means no system proxy was copied.
    /// A null or blank <paramref name="antivirusExecutablePath"/> stores an empty path, which means no scanner runs.
    /// A null or blank <paramref name="antivirusArgumentTemplate"/> stores an empty template.
    /// An empty template means the finished file is passed as the only argument.
    /// </summary>
    public AppSettings(
        IReadOnlyList<string> captureExtensions,
        IReadOnlyList<string> siteExceptions,
        IReadOnlyList<HostConnectionLimit> connectionExceptions,
        Quota? quota,
        AppTheme theme,
        bool silentMode,
        TimeSpan? connectionTimeout = null,
        int? globalConnectionLimit = null,
        string? completionSoundPath = null,
        string? failureSoundPath = null,
        string? forceCaptureKey = null,
        string? preventCaptureKey = null,
        IReadOnlyList<ProjectTemplate>? userTemplates = null,
        IReadOnlyList<string>? proxyBypass = null,
        string? proxyScript = null,
        string? systemProxy = null,
        IReadOnlyList<SchemeProxy>? schemeProxies = null,
        string? antivirusExecutablePath = null,
        string? antivirusArgumentTemplate = null)
    {
        if (!Enum.IsDefined(theme))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), theme, "Theme is not defined.");
        }

        var timeout = connectionTimeout ?? DefaultConnectionTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(connectionTimeout),
                timeout,
                "The connection timeout must be longer than zero.");
        }

        var connectionLimit = globalConnectionLimit ?? DefaultGlobalConnectionLimit;
        if (connectionLimit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(globalConnectionLimit),
                connectionLimit,
                "The global connection limit must be at least 1.");
        }

        CaptureExtensions = ListCopies.Strings(captureExtensions, nameof(captureExtensions));
        SiteExceptions = ListCopies.Strings(siteExceptions, nameof(siteExceptions));
        ConnectionExceptions = ListCopies.Items(connectionExceptions, nameof(connectionExceptions));
        Quota = quota;
        Theme = theme;
        SilentMode = silentMode;
        ConnectionTimeout = timeout;
        GlobalConnectionLimit = connectionLimit;
        CompletionSoundPath = NormalizeOptionalText(completionSoundPath);
        FailureSoundPath = NormalizeOptionalText(failureSoundPath);
        ForceCaptureKey = NormalizeCaptureKey(forceCaptureKey, DefaultForceCaptureKey);
        PreventCaptureKey = NormalizeCaptureKey(preventCaptureKey, DefaultPreventCaptureKey);
        UserTemplates = ProjectTemplate.Snapshot(userTemplates);
        ProxyBypass = ListCopies.Strings(proxyBypass ?? [], nameof(proxyBypass));
        ProxyScript = NormalizeOptionalText(proxyScript);
        SystemProxy = NormalizeOptionalText(systemProxy);
        SchemeProxies = ListCopies.Items(schemeProxies ?? [], nameof(schemeProxies));
        AntivirusExecutablePath = NormalizeOptionalText(antivirusExecutablePath);
        AntivirusArgumentTemplate = NormalizeOptionalText(antivirusArgumentTemplate);
    }

    /// <summary>
    /// Returns settings that store <paramref name="template"/> under its name.
    /// A template already saved under that name, ignoring case, is replaced.
    /// The input is copied, so a later depth change on it does not change the result.
    /// </summary>
    public AppSettings WithUserTemplate(ProjectTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        var snapshot = template.Copy();
        var merged = new List<ProjectTemplate>(UserTemplates.Count + 1);
        var replaced = false;
        foreach (var existing in UserTemplates)
        {
            if (!replaced && string.Equals(existing.Name, snapshot.Name, StringComparison.OrdinalIgnoreCase))
            {
                merged.Add(snapshot);
                replaced = true;
                continue;
            }

            merged.Add(existing.Copy());
        }

        if (!replaced)
        {
            merged.Add(snapshot);
        }

        return new AppSettings(
            CaptureExtensions,
            SiteExceptions,
            ConnectionExceptions,
            Quota,
            Theme,
            SilentMode,
            ConnectionTimeout,
            GlobalConnectionLimit,
            CompletionSoundPath,
            FailureSoundPath,
            ForceCaptureKey,
            PreventCaptureKey,
            merged,
            ProxyBypass,
            ProxyScript,
            SystemProxy,
            SchemeProxies,
            AntivirusExecutablePath,
            AntivirusArgumentTemplate);
    }

    /// <summary>Extensions captured from the browser.</summary>
    public IReadOnlyList<string> CaptureExtensions { get; }

    /// <summary>Sites that must not start automatically. An entry may contain <c>*</c>.</summary>
    public IReadOnlyList<string> SiteExceptions { get; }

    /// <summary>Per-host connection caps.</summary>
    public IReadOnlyList<HostConnectionLimit> ConnectionExceptions { get; }

    /// <summary>Byte allowance and its window. Null when the allowance is unlimited.</summary>
    public Quota? Quota { get; }

    /// <summary>Light or dark interface.</summary>
    public AppTheme Theme { get; }

    /// <summary>When set, start, progress, and completion prompts stay hidden.</summary>
    public bool SilentMode { get; }

    /// <summary>How long a connection may wait before it is given up.</summary>
    public TimeSpan ConnectionTimeout { get; }

    /// <summary>Most connections a download may open when the host has no exception.</summary>
    public int GlobalConnectionLimit { get; }

    /// <summary>
    /// Wav file played when a download completes.
    /// Empty until the user chooses a file, and an empty path means no sound is played.
    /// </summary>
    public string CompletionSoundPath { get; }

    /// <summary>
    /// Wav file played when a download fails.
    /// Empty until the user chooses a file, and an empty path means no sound is played.
    /// </summary>
    public string FailureSoundPath { get; }

    /// <summary>
    /// Modifier that sends a click even when the file extension is not watched.
    /// The default is <see cref="DefaultForceCaptureKey"/>.
    /// </summary>
    public string ForceCaptureKey { get; }

    /// <summary>
    /// Modifier that leaves the click to the browser.
    /// The default is <see cref="DefaultPreventCaptureKey"/>.
    /// </summary>
    public string PreventCaptureKey { get; }

    /// <summary>
    /// Grabber templates the user saved by name.
    /// Empty until the user saves one. Built-in templates are not copied into this list.
    /// </summary>
    public IReadOnlyList<ProjectTemplate> UserTemplates { get; }

    /// <summary>
    /// Addresses that connect directly. An entry may contain <c>*</c>.
    /// Empty until the user adds one.
    /// </summary>
    public IReadOnlyList<string> ProxyBypass { get; }

    /// <summary>
    /// Automatic configuration script.
    /// Empty until one is set, and an empty script means this step is skipped.
    /// </summary>
    public string ProxyScript { get; }

    /// <summary>
    /// System proxy string already copied by the caller.
    /// Empty until one is copied. This is not read from the operating system here.
    /// </summary>
    public string SystemProxy { get; }

    /// <summary>
    /// Manual proxy for each address scheme.
    /// Empty until the user adds one. No password is stored on an entry.
    /// </summary>
    public IReadOnlyList<SchemeProxy> SchemeProxies { get; }

    /// <summary>
    /// Executable started after a download is in its category folder.
    /// Empty until the user chooses one, and an empty path means no scanner runs.
    /// </summary>
    public string AntivirusExecutablePath { get; }

    /// <summary>
    /// Arguments for <see cref="AntivirusExecutablePath"/>.
    /// The token <c>[File]</c> stands for the finished file as one argument.
    /// Empty until the user sets one. An empty template passes only that path.
    /// </summary>
    public string AntivirusArgumentTemplate { get; }

    /// <summary>Blank text is stored empty.</summary>
    private static string NormalizeOptionalText(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    /// <summary>Blank keys stay on the documented default so capture still has a modifier.</summary>
    private static string NormalizeCaptureKey(string? key, string fallback)
        => string.IsNullOrWhiteSpace(key) ? fallback : key.Trim();
}
