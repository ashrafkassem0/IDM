namespace Idm.Engine.Connections;

/// <summary>
/// Identity of one pooled connection: scheme, host, port, proxy id, and secret id.
/// Scheme and host compare without regard to case. The secret id names a vault entry.
/// This value has no password field, and <see cref="ToString"/> never prints a password.
/// </summary>
public readonly record struct ConnectionKey
{
    /// <summary>
    /// Stores the endpoint identity. <paramref name="proxyId"/> and <paramref name="secretId"/>
    /// are identifiers. Pass the vault id, never the password text.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="scheme"/> or <paramref name="host"/> is blank, or an id that was supplied is blank.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="port"/> is outside 1 through 65535.
    /// </exception>
    public ConnectionKey(string scheme, string host, int port, string? proxyId = null, string? secretId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");
        }

        if (proxyId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(proxyId);
        }

        if (secretId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(secretId);
        }

        Scheme = scheme;
        Host = host;
        Port = port;
        ProxyId = proxyId;
        SecretId = secretId;
    }

    /// <summary>URI scheme, such as https or ftp.</summary>
    public string Scheme { get; }

    /// <summary>Target host.</summary>
    public string Host { get; }

    /// <summary>Target port.</summary>
    public int Port { get; }

    /// <summary>Proxy identifier, when the connection uses a proxy. This is not a password.</summary>
    public string? ProxyId { get; }

    /// <summary>Vault identifier for the login secret. The password text is not stored here.</summary>
    public string? SecretId { get; }

    /// <summary>
    /// Scheme and host use ordinal case-insensitive comparison.
    /// Port, proxy id, and secret id compare as exact values.
    /// </summary>
    public bool Equals(ConnectionKey other) =>
        string.Equals(Scheme, other.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
        && Port == other.Port
        && string.Equals(ProxyId, other.ProxyId, StringComparison.Ordinal)
        && string.Equals(SecretId, other.SecretId, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Scheme, StringComparer.OrdinalIgnoreCase);
        hash.Add(Host, StringComparer.OrdinalIgnoreCase);
        hash.Add(Port);
        hash.Add(ProxyId, StringComparer.Ordinal);
        hash.Add(SecretId, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Diagnostic text. Includes the secret id when one was stored.
    /// That id is not a password, and this text has no password field to print.
    /// </summary>
    public override string ToString() =>
        $"ConnectionKey {Scheme}://{Host}:{Port} proxy={ProxyId ?? "-"} secretId={SecretId ?? "-"}";
}
