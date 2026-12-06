namespace Idm.Domain.Secrets;

/// <summary>
/// A vault identifier. This is not a password.
/// A valid identifier is 32 lowercase hexadecimal characters, the shape produced for a protected secret.
/// </summary>
public static class SecretId
{
    /// <summary>
    /// Returns true when <paramref name="id"/> is a vault identifier.
    /// Null and any other text, including a password, are not identifiers.
    /// </summary>
    public static bool IsValid(string? id)
    {
        if (id is null || id.Length != 32)
        {
            return false;
        }

        foreach (var character in id)
        {
            if (!char.IsAsciiHexDigit(character) || char.IsUpper(character))
            {
                return false;
            }
        }

        return true;
    }
}
