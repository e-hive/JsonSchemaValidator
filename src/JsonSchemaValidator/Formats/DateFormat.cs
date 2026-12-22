namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>date</c> format of section 7.3.1 of the Validation standard.
/// A valid value matches the <c>full-date</c> production of RFC 3339 section 5.6.
/// </summary>
internal static class DateFormat
{
    /// <summary>
    /// Says whether <paramref name="text"/> is a valid RFC 3339 <c>full-date</c>.
    /// </summary>
    /// <remarks>
    /// The grammar is <c>date-fullyear "-" date-month "-" date-mday</c> from RFC 3339 section 5.6.
    /// The day must exist in the month and year, from the table in RFC 3339 section 5.7.
    /// </remarks>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> characters = text;
        int position = 0;

        if (!Rfc3339Grammar.TryReadFullDate(characters, ref position, out _, out _, out _))
        {
            return false;
        }

        return position == characters.Length;
    }
}
