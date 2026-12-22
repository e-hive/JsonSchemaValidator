namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>duration</c> format of section 7.3.1 of the Validation standard.
/// A valid value matches the <c>duration</c> production of RFC 3339 Appendix A.
/// </summary>
/// <remarks>
/// The grammar from RFC 3339 Appendix A is:
/// <code>
/// dur-second = 1*DIGIT "S"
/// dur-minute = 1*DIGIT "M" [dur-second]
/// dur-hour   = 1*DIGIT "H" [dur-minute]
/// dur-time   = "T" (dur-hour / dur-minute / dur-second)
/// dur-day    = 1*DIGIT "D"
/// dur-week   = 1*DIGIT "W"
/// dur-month  = 1*DIGIT "M" [dur-day]
/// dur-year   = 1*DIGIT "Y" [dur-month]
/// dur-date   = (dur-day / dur-month / dur-year) [dur-time]
/// duration   = "P" (dur-date / dur-time / dur-week)
/// </code>
/// So the date part is a run of consecutive units from "Y", "M", "D", and the time part is a run of
/// consecutive units from "H", "M", "S". No unit can be skipped inside a run, and weeks stand alone.
/// RFC 5234 section 2.3 makes quoted ABNF strings case-insensitive, so lower case letters are accepted.
/// </remarks>
internal static class DurationFormat
{
    private const string DateUnits = "YMD";
    private const string TimeUnits = "HMS";

    /// <summary>
    /// Says whether <paramref name="text"/> is a valid RFC 3339 Appendix A <c>duration</c>.
    /// </summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> characters = text;
        int position = 0;

        if (position >= characters.Length || ToAsciiUpper(characters[position]) != 'P')
        {
            return false;
        }

        position++;

        if (position >= characters.Length)
        {
            return false;
        }

        // duration = "P" dur-time
        if (ToAsciiUpper(characters[position]) == 'T')
        {
            return TryReadTime(characters, ref position) && position == characters.Length;
        }

        // duration = "P" dur-week, with dur-week = 1*DIGIT "W"
        int afterFirstNumber = SkipDigits(characters, position);
        if (afterFirstNumber == position || afterFirstNumber >= characters.Length)
        {
            return false;
        }

        if (ToAsciiUpper(characters[afterFirstNumber]) == 'W')
        {
            return afterFirstNumber + 1 == characters.Length;
        }

        // duration = "P" dur-date, with dur-date = (dur-day / dur-month / dur-year) [dur-time]
        if (!TryReadUnitRun(characters, ref position, DateUnits, 'T'))
        {
            return false;
        }

        if (position == characters.Length)
        {
            return true;
        }

        return TryReadTime(characters, ref position) && position == characters.Length;
    }

    /// <summary>
    /// Reads <c>dur-time = "T" (dur-hour / dur-minute / dur-second)</c> from RFC 3339 Appendix A.
    /// </summary>
    private static bool TryReadTime(ReadOnlySpan<char> characters, ref int position)
    {
        if (position >= characters.Length || ToAsciiUpper(characters[position]) != 'T')
        {
            return false;
        }

        position++;
        return TryReadUnitRun(characters, ref position, TimeUnits, stopCharacter: null);
    }

    /// <summary>
    /// Reads one or more components of the form <c>1*DIGIT unit</c>, where the units are consecutive
    /// letters of <paramref name="units"/> in order. This is the nesting of optional parts in RFC 3339 Appendix A,
    /// for example <c>dur-year = 1*DIGIT "Y" [dur-month]</c>. Reading stops at the end of the text or at
    /// <paramref name="stopCharacter"/>, which is left unread.
    /// </summary>
    private static bool TryReadUnitRun(ReadOnlySpan<char> characters, ref int position, string units, char? stopCharacter)
    {
        int previousUnitIndex = -1;
        while (position < characters.Length)
        {
            if (stopCharacter is char stop && ToAsciiUpper(characters[position]) == stop)
            {
                break;
            }

            int afterNumber = SkipDigits(characters, position);
            if (afterNumber == position || afterNumber >= characters.Length)
            {
                return false;
            }

            int unitIndex = units.IndexOf(ToAsciiUpper(characters[afterNumber]), StringComparison.Ordinal);
            if (unitIndex < 0)
            {
                return false;
            }

            // The first unit may be any of them. Each later one must be the very next unit.
            if (previousUnitIndex >= 0 && unitIndex != previousUnitIndex + 1)
            {
                return false;
            }

            previousUnitIndex = unitIndex;
            position = afterNumber + 1;
        }

        return previousUnitIndex >= 0;
    }

    /// <summary>
    /// Moves past <c>*DIGIT</c> and returns the new position. Only ASCII digits count, as RFC 5234 appendix B.1 defines DIGIT.
    /// </summary>
    private static int SkipDigits(ReadOnlySpan<char> characters, int position)
    {
        while (position < characters.Length && char.IsAsciiDigit(characters[position]))
        {
            position++;
        }

        return position;
    }

    /// <summary>Maps an ASCII lower case letter to upper case and leaves every other character alone.</summary>
    private static char ToAsciiUpper(char character)
    {
        return char.IsAsciiLetterLower(character) ? (char)(character - ('a' - 'A')) : character;
    }
}
