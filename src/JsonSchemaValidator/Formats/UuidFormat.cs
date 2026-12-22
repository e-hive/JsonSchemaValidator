namespace JsonSchemaValidator;

/// <summary>
/// Checks the "uuid" format from JSON Schema Validation 2020-12 section 7.3.5.
/// The grammar is the string representation in RFC 4122 section 3.
/// </summary>
internal static class UuidFormat
{
    /// <summary>
    /// The hyphen positions in the RFC 4122 section 3 form 8-4-4-4-12.
    /// </summary>
    private static readonly int[] HyphenPositions = [8, 13, 18, 23];

    /// <summary>
    /// The length of the RFC 4122 section 3 string form.
    /// </summary>
    private const int UuidLength = 36;

    /// <summary>
    /// Returns true when the text is a UUID in the RFC 4122 section 3 string form.
    /// RFC 4122 section 3 says the hexadecimal digits are case insensitive on input, so both cases pass.
    /// The grammar does not constrain the version or variant digits, so any hexadecimal digit passes there.
    /// </summary>
    public static bool IsValid(string text)
    {
        if (text.Length != UuidLength)
        {
            return false;
        }

        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            bool hyphenExpected = Array.IndexOf(HyphenPositions, index) >= 0;
            if (hyphenExpected)
            {
                if (character != '-')
                {
                    return false;
                }
            }
            else if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
