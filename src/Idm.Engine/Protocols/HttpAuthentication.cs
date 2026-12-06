using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Idm.Engine.Protocols;

/// <summary>How an HTTP request proves the caller's identity.</summary>
public enum HttpAuthenticationScheme
{
    /// <summary>HTTP Basic. The Authorization header is built from the vault secret.</summary>
    Basic,

    /// <summary>SPNEGO. The handler receives this through <see cref="CredentialCache"/>.</summary>
    Negotiate,

    /// <summary>NTLM. The handler receives this through <see cref="CredentialCache"/>.</summary>
    Ntlm,

    /// <summary>Kerberos. The handler receives this through <see cref="CredentialCache"/>.</summary>
    Kerberos,
}

/// <summary>
/// Applies a saved site login to the existing HTTP stack.
/// Basic reads the vault secret and sets the Authorization header.
/// Negotiate, NTLM, and Kerberos are placed on the handler's <see cref="CredentialCache"/>
/// so the handler builds those headers. This type does not build them and does not write the secret.
/// </summary>
[DebuggerDisplay("{Scheme} user={UserName} secretId={SecretId}")]
public sealed class HttpAuthentication
{
    private readonly object _gate = new();

    /// <summary>
    /// Stores the scheme, the account name, and the vault id.
    /// The password is not stored. <see cref="Apply"/> reads it from the store.
    /// </summary>
    /// <param name="scheme">Basic, or an integrated scheme the handler will send.</param>
    /// <param name="userName">Account name. For Basic it cannot contain a colon.</param>
    /// <param name="secretId">Vault identifier. This is not the password.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scheme"/> is not defined.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="userName"/> is blank or not usable, or <paramref name="secretId"/> is not a vault id.
    /// </exception>
    public HttpAuthentication(HttpAuthenticationScheme scheme, string userName, string secretId)
    {
        if (!Enum.IsDefined(scheme))
        {
            throw new ArgumentOutOfRangeException(nameof(scheme), scheme, "Authentication scheme is not defined.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        if (userName.IndexOfAny(['\r', '\n']) >= 0
            || (scheme == HttpAuthenticationScheme.Basic && userName.Contains(':', StringComparison.Ordinal)))
        {
            throw new ArgumentException("The user name is not valid.", nameof(userName));
        }

        if (!Idm.Domain.Secrets.SecretId.IsValid(secretId))
        {
            throw new ArgumentException("The vault identifier is not valid.", nameof(secretId));
        }

        Scheme = scheme;
        UserName = userName;
        SecretId = secretId;
    }

    /// <summary>Basic, or an integrated scheme.</summary>
    public HttpAuthenticationScheme Scheme { get; }

    /// <summary>Account name sent with the login. This is not the password.</summary>
    public string UserName { get; }

    /// <summary>Vault identifier. <see cref="ToString"/> may include this. It is not the password.</summary>
    public string SecretId { get; }

    /// <summary>
    /// Applies this login to one request on the shared handler.
    /// Basic sets <c>Authorization</c> from <paramref name="readSecret"/>.
    /// Negotiate, NTLM, and Kerberos assign a <see cref="CredentialCache"/> on <paramref name="handler"/>
    /// and leave the request header unset.
    /// </summary>
    /// <param name="readSecret">
    /// Store read. It is called with <see cref="SecretId"/> and returns the password.
    /// The password is not written to a log or to an exception message.
    /// </param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="address"/> is not an absolute http or https URI.</exception>
    /// <exception cref="InvalidOperationException">The saved password cannot be used.</exception>
    public void Apply(
        HttpRequestMessage request,
        SocketsHttpHandler handler,
        Uri address,
        Func<string, string> readSecret)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(readSecret);

        if (!address.IsAbsoluteUri
            || (!IsHttp(address.Scheme)))
        {
            throw new ArgumentException(
                "Authentication applies to an absolute http or https address.",
                nameof(address));
        }

        var password = ReadPassword(readSecret);
        if (Scheme == HttpAuthenticationScheme.Basic)
        {
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(UserName + ":" + password));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
            return;
        }

        var credential = new NetworkCredential(UserName, password);
        var prefix = AuthorityPrefix(address);
        var authType = CacheAuthType(Scheme);
        lock (_gate)
        {
            var cache = new CredentialCache();
            cache.Add(prefix, authType, credential);
            handler.Credentials = cache;
            handler.PreAuthenticate = false;
        }
    }

    /// <summary>
    /// Scheme, account name, and vault id.
    /// The password is not part of this text.
    /// </summary>
    public override string ToString() =>
        $"HttpAuthentication {Scheme} user={UserName} secretId={SecretId}";

    private string ReadPassword(Func<string, string> readSecret)
    {
        var password = readSecret(SecretId);
        if (string.IsNullOrEmpty(password) || password.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new InvalidOperationException("The saved password could not be used.");
        }

        return password;
    }

    private static string CacheAuthType(HttpAuthenticationScheme scheme) => scheme switch
    {
        HttpAuthenticationScheme.Negotiate => "Negotiate",
        HttpAuthenticationScheme.Ntlm => "NTLM",
        HttpAuthenticationScheme.Kerberos => "Kerberos",
        _ => throw new InvalidOperationException("Basic authentication is a request header."),
    };

    private static Uri AuthorityPrefix(Uri address)
    {
        return new UriBuilder(address.Scheme, address.IdnHost, address.Port)
        {
            Path = "/",
        }.Uri;
    }

    private static bool IsHttp(string scheme) =>
        string.Equals(scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
        || string.Equals(scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
}
