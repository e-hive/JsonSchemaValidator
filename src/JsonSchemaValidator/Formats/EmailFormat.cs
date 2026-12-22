namespace JsonSchemaValidator;

/// <summary>
/// The <c>email</c> format of the JSON Schema Validation standard for 2020-12, section 7.3.2.
/// A valid value matches the "Mailbox" rule of RFC 5321 section 4.1.2.
/// </summary>
internal static class EmailFormat
{
    /// <summary>
    /// Says whether the text is a mailbox: a local part, "@", then a domain or an address literal.
    /// RFC 5321 section 4.1.2: <c>Mailbox = Local-part "@" ( Domain / address-literal )</c>.
    /// Only ASCII is allowed. A domain that is not an address literal must be a valid <c>hostname</c>.
    /// </summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return MailboxGrammar.IsMailbox(text, allowInternationalized: false, HostnameFormat.IsValid);
    }
}
