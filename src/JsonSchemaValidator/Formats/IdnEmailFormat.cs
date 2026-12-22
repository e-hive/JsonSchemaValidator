namespace JsonSchemaValidator;

/// <summary>
/// The <c>idn-email</c> format of the JSON Schema Validation standard for 2020-12, section 7.3.2.
/// A valid value matches the "Mailbox" rule of RFC 5321 section 4.1.2 as RFC 6531 section 3.3 extends it.
/// </summary>
internal static class IdnEmailFormat
{
    /// <summary>
    /// Says whether the text is an internationalized mailbox.
    /// RFC 6531 section 3.3 adds any non-ASCII character to the characters of an atom and of a quoted string,
    /// and allows a U-label as a domain label.
    /// A domain that is not an address literal must be a valid <c>idn-hostname</c>.
    /// </summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return MailboxGrammar.IsMailbox(text, allowInternationalized: true, IdnHostnameFormat.IsValid);
    }
}
