namespace Idm.Engine.Protocols;

/// <summary>
/// MMS downloads are not available.
/// Every read fails with <see cref="ProtocolNotSupportedException"/> and does not open a connection.
/// </summary>
public sealed class MmsProtocolClient : IProtocolClient
{
    /// <summary>Text shown when a download needs the MMS connector.</summary>
    public const string NotImplementedMessage = "The MMS connector is not implemented.";

    /// <summary>
    /// Fails the read. No connection is opened.
    /// </summary>
    public Task<ProtocolReadResult> ReadRangeAsync(
        Uri address,
        long start,
        long? end,
        CancellationToken cancellationToken)
    {
        throw new ProtocolNotSupportedException(NotImplementedMessage);
    }
}
