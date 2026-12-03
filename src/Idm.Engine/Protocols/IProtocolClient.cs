namespace Idm.Engine.Protocols;

/// <summary>
/// Reads a byte range from a download address.
/// HTTP implements this now. FTP can implement the same contract later.
/// </summary>
public interface IProtocolClient
{
    /// <summary>
    /// Opens a read of <paramref name="address"/> from <paramref name="start"/>
    /// through <paramref name="end"/> inclusive.
    /// A null end reads through the last byte the server provides.
    /// The caller disposes the result when it has finished the stream.
    /// </summary>
    Task<ProtocolReadResult> ReadRangeAsync(
        Uri address,
        long start,
        long? end,
        CancellationToken cancellationToken);
}
