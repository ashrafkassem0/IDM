namespace Idm.Application.Ipc;

/// <summary>
/// A command delivered to the single working instance.
/// The pipe transport is not part of this contract.
/// </summary>
public abstract record HostCommand
{
    public abstract string Type { get; }
}

/// <summary>
/// Checks that the working instance is accepting commands.
/// </summary>
public sealed record Ping : HostCommand
{
    public const string TypeName = "Ping";

    public override string Type => TypeName;
}

/// <summary>
/// Asks the working instance to add one download.
/// </summary>
public sealed record AddDownload(string Url) : HostCommand
{
    public const string TypeName = "AddDownload";

    public override string Type => TypeName;
}

/// <summary>
/// Asks the working instance to start one queue.
/// </summary>
public sealed record StartQueue(string QueueName) : HostCommand
{
    public const string TypeName = "StartQueue";

    public override string Type => TypeName;
}
