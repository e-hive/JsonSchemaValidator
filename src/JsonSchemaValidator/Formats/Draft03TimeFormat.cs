namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>time</c> format of section 5.23 of the draft-03 standard: "This SHOULD be a time in the format of hh:mm:ss."
/// It is not the <c>time</c> of 2020-12, which is an RFC 3339 <c>full-time</c> with an offset.
/// </summary>
internal static class Draft03TimeFormat
{
    /// <summary>
    /// Says whether <paramref name="text"/> is two digits of hour, ":", two digits of minute, ":" and two digits of second.
    /// </summary>
    /// <remarks>
    /// The digits are ASCII digits. The hour is 00 to 23 and the minute and the second are 00 to 59. The standard names no leap second
    /// and no fraction of a second, so neither is allowed.
    /// </remarks>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length != 8 || text[2] != ':' || text[5] != ':')
        {
            return false;
        }

        return TryReadTwoDigits(text, 0, out int hour) && hour <= 23
            && TryReadTwoDigits(text, 3, out int minute) && minute <= 59
            && TryReadTwoDigits(text, 6, out int second) && second <= 59;
    }

    private static bool TryReadTwoDigits(string text, int start, out int value)
    {
        value = 0;
        if (!char.IsAsciiDigit(text[start]) || !char.IsAsciiDigit(text[start + 1]))
        {
            return false;
        }

        value = ((text[start] - '0') * 10) + (text[start + 1] - '0');
        return true;
    }
}
