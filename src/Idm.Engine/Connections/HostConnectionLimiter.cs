namespace Idm.Engine.Connections;

/// <summary>
/// One host pattern and the most connections a matching host may hold.
/// A pattern may contain <c>*</c>, which matches any number of characters.
/// This value does not open a socket or a database.
/// </summary>
public readonly record struct HostConnectionException
{
    /// <summary>
    /// Stores one connection exception.
    /// </summary>
    /// <param name="pattern">Host pattern, such as <c>ftp.example.com</c> or <c>*.example.com</c>.</param>
    /// <param name="maxConnections">Most connections a matching host may use.</param>
    /// <exception cref="ArgumentException"><paramref name="pattern"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxConnections"/> is less than 1.</exception>
    public HostConnectionException(string pattern, int maxConnections)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        if (maxConnections < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConnections),
                maxConnections,
                "Max connections must be at least 1.");
        }

        Pattern = pattern;
        MaxConnections = maxConnections;
    }

    /// <summary>Host pattern. <c>*</c> matches any number of characters.</summary>
    public string Pattern { get; }

    /// <summary>Most connections a matching host may use.</summary>
    public int MaxConnections { get; }
}

/// <summary>
/// Resolves the connection cap for a host.
/// A pattern with no <c>*</c> beats a pattern that contains <c>*</c>.
/// Among patterns of the same kind, the longer pattern text wins.
/// When nothing matches, the global limit is used.
/// Comparison ignores case. This type does not open a socket or a database.
/// </summary>
public sealed class HostConnectionLimiter
{
    private readonly int _globalConnectionLimit;
    private readonly Rule[] _rules;

    /// <summary>
    /// Stores the global cap and the exception list as plain values.
    /// The list is copied. A later change to the caller's list is ignored.
    /// </summary>
    /// <param name="globalConnectionLimit">Cap used when no pattern matches. At least 1.</param>
    /// <param name="exceptions">Host patterns and the caps they set. An empty list means every host uses the global cap.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="globalConnectionLimit"/> is less than 1, or an exception allows fewer than 1 connection.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="exceptions"/> is null.</exception>
    /// <exception cref="ArgumentException">An exception pattern is blank.</exception>
    public HostConnectionLimiter(int globalConnectionLimit, IReadOnlyList<HostConnectionException> exceptions)
    {
        ArgumentNullException.ThrowIfNull(exceptions);
        if (globalConnectionLimit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(globalConnectionLimit),
                globalConnectionLimit,
                "The global connection limit must be at least 1.");
        }

        _globalConnectionLimit = globalConnectionLimit;
        _rules = new Rule[exceptions.Count];
        for (var index = 0; index < exceptions.Count; index++)
        {
            var exception = exceptions[index];
            var pattern = exception.Pattern;
            if (string.IsNullOrWhiteSpace(pattern))
            {
                throw new ArgumentException("A connection exception needs a host pattern.", nameof(exceptions));
            }

            if (exception.MaxConnections < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(exceptions),
                    exception.MaxConnections,
                    "Max connections must be at least 1.");
            }

            _rules[index] = new Rule(pattern, exception.MaxConnections);
        }
    }

    /// <summary>
    /// The most connections <paramref name="host"/> may hold.
    /// A literal pattern wins over every matching pattern that contains <c>*</c>.
    /// When several patterns of that same kind match, the longer pattern text wins.
    /// An equal length keeps the earlier exception.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="host"/> is blank.</exception>
    public int MaxConnectionsFor(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        var found = false;
        var bestLiteral = false;
        var bestLength = -1;
        var bestCap = _globalConnectionLimit;

        foreach (var rule in _rules)
        {
            if (!Matches(rule.Pattern, host))
            {
                continue;
            }

            var better = !found
                || (rule.Literal && !bestLiteral)
                || (rule.Literal == bestLiteral && rule.Length > bestLength);
            if (!better)
            {
                continue;
            }

            found = true;
            bestLiteral = rule.Literal;
            bestLength = rule.Length;
            bestCap = rule.MaxConnections;
        }

        return bestCap;
    }

    /// <summary>
    /// Whether one more connection may be rented for <paramref name="host"/>.
    /// False when <paramref name="alreadyRentedForHost"/> is already at <see cref="MaxConnectionsFor"/>.
    /// </summary>
    /// <param name="alreadyRentedForHost">
    /// Connections this host already holds, not counting the connection this rent would reuse.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="host"/> is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="alreadyRentedForHost"/> is negative.</exception>
    public bool CanRent(string host, int alreadyRentedForHost)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (alreadyRentedForHost < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(alreadyRentedForHost),
                alreadyRentedForHost,
                "Already rented connections cannot be negative.");
        }

        return alreadyRentedForHost < MaxConnectionsFor(host);
    }

    private static bool Matches(string pattern, string host)
    {
        var patternIndex = 0;
        var hostIndex = 0;
        var starIndex = -1;
        var hostAfterStar = 0;

        while (hostIndex < host.Length)
        {
            if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                starIndex = patternIndex;
                hostAfterStar = hostIndex;
                patternIndex++;
                continue;
            }

            if (patternIndex < pattern.Length && SameCharacter(pattern, patternIndex, host, hostIndex))
            {
                patternIndex++;
                hostIndex++;
                continue;
            }

            if (starIndex < 0)
            {
                return false;
            }

            hostAfterStar++;
            patternIndex = starIndex + 1;
            hostIndex = hostAfterStar;
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    private static bool SameCharacter(string pattern, int patternIndex, string host, int hostIndex)
        => string.Compare(
            pattern,
            patternIndex,
            host,
            hostIndex,
            1,
            StringComparison.OrdinalIgnoreCase) == 0;

    private readonly struct Rule
    {
        public Rule(string pattern, int maxConnections)
        {
            Pattern = pattern;
            MaxConnections = maxConnections;
            Literal = pattern.IndexOf('*') < 0;
            Length = pattern.Length;
        }

        public string Pattern { get; }

        public int MaxConnections { get; }

        public bool Literal { get; }

        public int Length { get; }
    }
}
