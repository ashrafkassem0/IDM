namespace Idm.Engine.Protocols;

/// <summary>
/// The address uses a protocol whose connector is not implemented.
/// The message is safe to show to the user.
/// </summary>
public sealed class ProtocolNotSupportedException : Exception
{
    /// <summary>Creates an exception that says the connector is not implemented.</summary>
    public ProtocolNotSupportedException()
        : base("This protocol connector is not implemented.")
    {
    }

    /// <summary>Creates an exception with a message safe to show to the user.</summary>
    public ProtocolNotSupportedException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and the error that caused it.</summary>
    public ProtocolNotSupportedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
