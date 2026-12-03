namespace Idm.Domain;

/// <summary>
/// Copies caller-supplied lists so a later edit of the original cannot change a stored value.
/// </summary>
internal static class ListCopies
{
    public static IReadOnlyList<string> Strings(IReadOnlyList<string> values, string paramName)
    {
        ArgumentNullException.ThrowIfNull(values);

        var copy = new string[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("An entry is missing.", paramName);
            }

            copy[index] = value;
        }

        return Array.AsReadOnly(copy);
    }

    public static IReadOnlyList<T> Items<T>(IReadOnlyList<T> values, string paramName)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(values);

        var copy = new T[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (value is null)
            {
                throw new ArgumentException("An entry is null.", paramName);
            }

            copy[index] = value;
        }

        return Array.AsReadOnly(copy);
    }
}
