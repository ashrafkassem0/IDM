using Idm.Application.Downloads;
using Idm.Domain.Downloads;

namespace Idm.Application.Secrets;

/// <summary>
/// Remembers a site or proxy password for one download.
/// The database row stores the vault identifier. The password text is not written to the row.
/// </summary>
public sealed class DownloadLogin
{
    private readonly ISecretStore _secrets;
    private readonly IDownloadRepository _downloads;

    /// <summary>Creates a login writer on <paramref name="secrets"/> and <paramref name="downloads"/>.</summary>
    public DownloadLogin(ISecretStore secrets, IDownloadRepository downloads)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(downloads);
        _secrets = secrets;
        _downloads = downloads;
    }

    /// <summary>
    /// Protects <paramref name="secret"/> and stores the identifier on <paramref name="job"/>.
    /// When protection fails, the row is left unchanged and the password is not written.
    /// </summary>
    public string Remember(DownloadJob job, IReadOnlyList<Segment> segments, string secret)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        var id = _secrets.Save(secret);
        var previous = job.SecretRefId;
        job.SecretRefId = id;
        try
        {
            if (_downloads.GetById(job.Id) is null)
            {
                _downloads.Add(job, segments);
            }
            else
            {
                _downloads.Update(job, segments);
            }
        }
        catch
        {
            job.SecretRefId = previous;
            TryDelete(id);
            throw;
        }

        if (previous is not null && !string.Equals(previous, id, StringComparison.Ordinal))
        {
            _secrets.Delete(previous);
        }

        return id;
    }

    /// <summary>
    /// Clears the identifier on <paramref name="job"/> and deletes the vault password.
    /// This is the removal of login data for the download.
    /// </summary>
    public void Forget(DownloadJob job, IReadOnlyList<Segment> segments)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(segments);

        var id = job.SecretRefId;
        job.SecretRefId = null;
        try
        {
            if (_downloads.GetById(job.Id) is not null)
            {
                _downloads.Update(job, segments);
            }
        }
        catch
        {
            job.SecretRefId = id;
            throw;
        }

        if (id is not null)
        {
            _secrets.Delete(id);
        }
    }

    private void TryDelete(string id)
    {
        try
        {
            _secrets.Delete(id);
        }
        catch (SecretStoreException)
        {
            // The row was not updated. The original failure is the one the caller sees.
        }
    }
}
