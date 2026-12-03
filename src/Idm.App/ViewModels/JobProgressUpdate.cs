namespace Idm.App.ViewModels;

/// <summary>
/// Bytes reported for one job already loaded into the window.
/// This value does not open a connection.
/// </summary>
public readonly record struct JobProgressUpdate(Guid JobId, long ReceivedBytes, long? TotalBytes);
