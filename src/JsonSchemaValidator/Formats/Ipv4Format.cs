namespace JsonSchemaValidator;

/// <summary>
/// The <c>ipv4</c> format of the JSON Schema Validation standard for 2020-12, section 7.3.4.
/// A valid value is the "dotted-quad" of RFC 2673 section 3.2.
/// </summary>
internal static class Ipv4Format
{
    /// <summary>
    /// Says whether the text is four decimal numbers from 0 to 255 joined by dots, with nothing before or after.
    /// RFC 2673 section 3.2 writes each number as one to three ASCII digits, so leading zeros are allowed.
    /// Hexadecimal, octal, shortened forms, signs, whitespace, prefix lengths and non-ASCII digits are refused.
    /// </summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return InternetProtocolAddressGrammar.IsDottedQuad(text, 0, text.Length, allowLeadingZeros: true);
    }
}
