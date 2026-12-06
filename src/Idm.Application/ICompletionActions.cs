using Idm.Domain.Queues;

namespace Idm.Application;

/// <summary>
/// Receives one completion action after a command succeeds or a scheduled grabber project ends.
/// Hang-up is <see cref="QueueCompletion.DisconnectModem"/>.
/// Leaving the program is <see cref="QueueCompletion.ExitProgram"/>.
/// Calling this does not open a connection and does not exit the process.
/// The command-line parser does not use this type.
/// </summary>
public interface ICompletionActions
{
    /// <summary>Requests <paramref name="action"/>.</summary>
    void Request(QueueCompletion action);
}
