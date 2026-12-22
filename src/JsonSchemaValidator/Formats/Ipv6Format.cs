namespace JsonSchemaValidator;

/// <summary>
/// The <c>ipv6</c> format of the JSON Schema Validation standard for 2020-12, section 7.3.4.
/// A valid value is an address in one of the text forms of RFC 4291 section 2.2.
/// </summary>
internal static class Ipv6Format
{
    /// <summary>
    /// Says whether the text is an IPv6 address with nothing before or after.
    /// RFC 4291 section 2.2 allows eight groups of one to four hexadecimal digits, one "::" for one or more groups of zeros,
    /// and a dotted quad for the last two groups.
    /// A zone identifier, a prefix length, brackets and whitespace are refused.
    /// A leading zero in the dotted quad is refused, because the official test data requires it.
    /// </summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return InternetProtocolAddressGrammar.IsIpv6(
            text,
            0,
            text.Length,
            minimumGroupsReplacedByCompression: 1,
            allowLeadingZerosInDottedQuad: false);
    }
}
