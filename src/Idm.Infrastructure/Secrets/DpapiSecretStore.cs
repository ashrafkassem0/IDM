using System.Security.Cryptography;
using System.Text;
using Idm.Application.Secrets;
using Idm.Domain.Secrets;

namespace Idm.Infrastructure.Secrets;

/// <summary>
/// Protects a site or proxy password with Windows DPAPI for the current user.
/// The protected bytes live in a file named by the identifier. The password text is not written
/// to a database row and is not passed to <see cref="ISecretLogger"/>.
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private readonly string _directory;
    private readonly ISecretLogger? _logger;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;

    /// <summary>
    /// Creates a store that protects secrets with <see cref="ProtectedData"/>
    /// and <see cref="DataProtectionScope.CurrentUser"/>.
    /// </summary>
    /// <param name="directory">Folder that holds the protected blobs. Tests pass a temporary folder.</param>
    /// <param name="logger">Receives a user message when protection fails. The message does not contain the password.</param>
    public DpapiSecretStore(string directory, ISecretLogger? logger = null)
        : this(directory, logger, ProtectForCurrentUser, UnprotectForCurrentUser)
    {
    }

    /// <summary>
    /// Test seam. Production uses <see cref="ProtectedData"/> with <see cref="DataProtectionScope.CurrentUser"/>.
    /// </summary>
    internal DpapiSecretStore(
        string directory,
        ISecretLogger? logger,
        Func<byte[], byte[]> protect,
        Func<byte[], byte[]> unprotect)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(protect);
        ArgumentNullException.ThrowIfNull(unprotect);

        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        _logger = logger;
        _protect = protect;
        _unprotect = unprotect;
    }

    /// <inheritdoc />
    public string Save(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        var id = Guid.NewGuid().ToString("N");
        var path = BlobPath(id);
        var plain = Encoding.UTF8.GetBytes(secret);
        byte[] protectedBytes;
        try
        {
            try
            {
                protectedBytes = _protect(plain);
            }
            catch (Exception exception) when (IsVaultFailure(exception))
            {
                throw Failure(SecretStoreException.SaveFailedMessage, exception);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        try
        {
            File.WriteAllBytes(path, protectedBytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(path);
            throw Failure(SecretStoreException.SaveFailedMessage, exception);
        }

        return id;
    }

    /// <inheritdoc />
    public string Read(string id)
    {
        if (!SecretId.IsValid(id))
        {
            throw Failure(
                SecretStoreException.ReadFailedMessage,
                new ArgumentException("The vault identifier is not valid.", nameof(id)));
        }

        var path = BlobPath(id);
        if (!File.Exists(path))
        {
            throw Failure(
                SecretStoreException.ReadFailedMessage,
                new FileNotFoundException(SecretStoreException.ReadFailedMessage));
        }

        var protectedBytes = File.ReadAllBytes(path);
        byte[] plain;
        try
        {
            plain = _unprotect(protectedBytes);
        }
        catch (Exception exception) when (IsVaultFailure(exception))
        {
            throw Failure(SecretStoreException.ReadFailedMessage, exception);
        }

        try
        {
            return Encoding.UTF8.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <inheritdoc />
    public void Delete(string id)
    {
        if (!SecretId.IsValid(id))
        {
            return;
        }

        var path = BlobPath(id);
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw Failure(SecretStoreException.DeleteFailedMessage, exception);
        }
    }

    private string BlobPath(string id)
    {
        return Path.Combine(_directory, id + ".bin");
    }

    private Exception Failure(string message, Exception exception)
    {
        try
        {
            _logger?.Report(message);
        }
        catch (Exception)
        {
            // The user still receives message. The password is not added here.
        }

        return new SecretStoreException(message, exception);
    }

    private static bool IsVaultFailure(Exception exception) =>
        exception is CryptographicException
            or PlatformNotSupportedException
            or NotSupportedException;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A failed write must not leave a blob that looks saved.
        }
    }

    private static byte[] ProtectForCurrentUser(byte[] plain)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI requires Windows.");
        }

        return ProtectedData.Protect(plain, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }

    private static byte[] UnprotectForCurrentUser(byte[] protectedBytes)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI requires Windows.");
        }

        return ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
    }
}
