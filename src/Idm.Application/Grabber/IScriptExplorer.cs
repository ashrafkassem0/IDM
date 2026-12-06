namespace Idm.Application.Grabber;

/// <summary>
/// Finds links that appear only after a page runs a script.
/// The grabber calls this only when the project turns JavaScript exploration on.
/// A later host can run the page in a browser behind this contract.
/// This contract does not reference a browser, so the engine and the filter tests stay free of a UI control.
/// </summary>
public interface IScriptExplorer
{
    /// <summary>
    /// Extra links from <paramref name="pageAddress"/>, or a timeout when the page does not finish within <paramref name="timeout"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="pageAddress"/> is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    ScriptExploration Explore(string pageAddress, TimeSpan timeout);
}

/// <summary>
/// Extra links from one page, or a timeout for that page.
/// A timeout carries no links.
/// </summary>
public abstract class ScriptExploration
{
    private ScriptExploration()
    {
    }

    /// <summary>Extra addresses. An empty list means the page added none.</summary>
    public static ScriptExploration ExtraLinks(IReadOnlyList<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        if (addresses.Count == 0)
        {
            return Found.None;
        }

        var copy = new string[addresses.Count];
        for (var index = 0; index < addresses.Count; index++)
        {
            var address = addresses[index];
            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("An extra link is missing.", nameof(addresses));
            }

            copy[index] = address;
        }

        return new Found(copy);
    }

    /// <summary>
    /// The page did not finish within <paramref name="limit"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is not positive.</exception>
    public static ScriptExploration Timeout(TimeSpan limit)
    {
        if (limit <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "The script timeout must be positive.");
        }

        return new TimedOut(limit);
    }

    /// <summary>Links a script added. Empty when the page added none.</summary>
    public sealed class Found : ScriptExploration
    {
        internal static readonly Found None = new([]);

        internal Found(IReadOnlyList<string> addresses)
        {
            Addresses = addresses;
        }

        /// <summary>Extra addresses from the page.</summary>
        public IReadOnlyList<string> Addresses { get; }
    }

    /// <summary>The page did not finish within <see cref="Limit"/>.</summary>
    public sealed class TimedOut : ScriptExploration
    {
        internal TimedOut(TimeSpan limit)
        {
            Limit = limit;
        }

        /// <summary>The timeout that elapsed.</summary>
        public TimeSpan Limit { get; }
    }
}

/// <summary>
/// Script explorer that adds no links.
/// It does not open a browser and it does not contact a site.
/// </summary>
public sealed class NullScriptExplorer : IScriptExplorer
{
    /// <summary>
    /// Returns an empty link list after checking <paramref name="timeout"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="pageAddress"/> is missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
    public ScriptExploration Explore(string pageAddress, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pageAddress);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The script timeout must be positive.");
        }

        return ScriptExploration.ExtraLinks([]);
    }
}
