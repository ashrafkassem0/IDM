namespace Idm.Application.Secrets;

/// <summary>
/// Stores a site or proxy password in the vault.
/// Callers receive an identifier. The password text is not a return value of <see cref="Save"/>
/// and is not written to a database row by this contract.
/// </summary>
public interface ISecretStore
{
    /// <summary>
    /// Protects <paramref name="secret"/> for the current user and returns its identifier.
    /// A protection failure throws <see cref="SecretStoreException"/>.
    /// The exception message is safe to show. The password is not in that message, and nothing is written.
    /// </summary>
    string Save(string secret);

    /// <summary>
    /// Returns the password for <paramref name="id"/>.
    /// A missing or unreadable secret throws <see cref="SecretStoreException"/> with a message safe to show.
    /// </summary>
    string Read(string id);

    /// <summary>
    /// Deletes the protected password for <paramref name="id"/>.
    /// Called when login data is removed. A missing entry is left as it is.
    /// An identifier this store did not create is ignored, so a legacy reference cannot address another file.
    /// </summary>
    void Delete(string id);
}

/// <summary>
/// Receives a vault failure that can be shown to the user and written to the log.
/// The message does not contain a password.
/// </summary>
public interface ISecretLogger
{
    /// <summary>Records <paramref name="message"/>. The text must not contain a password.</summary>
    void Report(string message);
}

/// <summary>
/// A vault failure the user can be shown.
/// <see cref="ToString"/> is the message only, so a log of this exception cannot include a password
/// carried by an inner failure.
/// </summary>
public sealed class SecretStoreException : Exception
{
    /// <summary>Shown when the password could not be protected.</summary>
    public const string SaveFailedMessage = "The password could not be saved for this Windows user.";

    /// <summary>Shown when the password could not be read back.</summary>
    public const string ReadFailedMessage = "The saved password could not be read for this Windows user.";

    /// <summary>Shown when the protected password could not be removed.</summary>
    public const string DeleteFailedMessage = "The saved password could not be removed for this Windows user.";

    /// <summary>
    /// Creates a failure whose <paramref name="message"/> is safe to show and to log.
    /// </summary>
    public SecretStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        ArgumentNullException.ThrowIfNull(innerException);
    }

    /// <summary>The user message. The inner failure is omitted.</summary>
    public override string ToString() => $"{GetType().Name}: {Message}";
}
