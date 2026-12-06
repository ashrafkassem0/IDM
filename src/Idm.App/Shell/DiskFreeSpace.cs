using System.IO;

namespace Idm.App.Shell;

/// <summary>
/// Free bytes on the drive that holds a save folder.
/// Reading the drive does not open a connection and does not write a file.
/// </summary>
public static class DiskFreeSpace
{
    /// <summary>
    /// Available bytes on the drive of <paramref name="folder"/>.
    /// A blank folder, a missing root, or a drive that cannot be read returns null.
    /// </summary>
    public static long? AvailableBytes(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady)
            {
                return null;
            }

            return drive.AvailableFreeSpace;
        }
        catch (Exception exception) when (exception is ArgumentException
            or IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or System.Security.SecurityException)
        {
            return null;
        }
    }
}
