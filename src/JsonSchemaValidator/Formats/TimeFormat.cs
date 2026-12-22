namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>time</c> format of section 7.3.1 of the Validation standard.
/// A valid value matches the <c>full-time</c> production of RFC 3339 section 5.6.
/// </summary>
internal static class TimeFormat
{
    /// <summary>
    /// Says whether <paramref name="text"/> is a valid RFC 3339 <c>full-time</c>.
    /// </summary>
    /// <remarks>
    /// The grammar is <c>partial-time time-offset</c> from RFC 3339 section 5.6. The offset is required.
    /// The "Z" may be lower case, as the note in RFC 3339 section 5.6 allows.
    /// A second of 60 is a leap second. RFC 3339 section 5.7 places it at 23:59:60 in UTC,
    /// so the offset is applied before the check. A time has no date, so the end-of-month rule is not checked.
    /// </remarks>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> characters = text;
        int position = 0;

        if (!Rfc3339Grammar.TryReadFullTime(characters, ref position, out Rfc3339Time time))
        {
            return false;
        }

        if (position != characters.Length)
        {
            return false;
        }

        if (time.Second != 60)
        {
            return true;
        }

        return Rfc3339Grammar.IsLastMinuteOfUtcDay(time.Hour * 60 + time.Minute - time.OffsetMinutes);
    }
}
