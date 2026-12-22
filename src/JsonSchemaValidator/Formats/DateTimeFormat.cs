namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>date-time</c> format of section 7.3.1 of the Validation standard.
/// A valid value matches the <c>date-time</c> production of RFC 3339 section 5.6.
/// </summary>
internal static class DateTimeFormat
{
    /// <summary>
    /// Says whether <paramref name="text"/> is a valid RFC 3339 <c>date-time</c>.
    /// </summary>
    /// <remarks>
    /// The grammar is <c>full-date "T" full-time</c> from RFC 3339 section 5.6.
    /// The "T" may be lower case, as the note in RFC 3339 section 5.6 allows.
    /// A second of 60 is a leap second. RFC 3339 section 5.7 allows it only at the end of a month,
    /// at 23:59:60 in UTC, so the offset is applied before the check.
    /// </remarks>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> characters = text;
        int position = 0;

        if (!Rfc3339Grammar.TryReadFullDate(characters, ref position, out int year, out int month, out int day))
        {
            return false;
        }

        if (position >= characters.Length || (characters[position] != 'T' && characters[position] != 't'))
        {
            return false;
        }

        position++;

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

        int utcMinuteOfDay = time.Hour * 60 + time.Minute - time.OffsetMinutes;
        if (!Rfc3339Grammar.IsLastMinuteOfUtcDay(utcMinuteOfDay))
        {
            return false;
        }

        return Rfc3339Grammar.IsLastDayOfMonthInUtc(year, month, day, utcMinuteOfDay);
    }
}

/// <summary>A time of day read from an RFC 3339 <c>full-time</c>, with its offset from UTC.</summary>
/// <param name="Hour">The <c>time-hour</c>, 0 to 23.</param>
/// <param name="Minute">The <c>time-minute</c>, 0 to 59.</param>
/// <param name="Second">The <c>time-second</c>, 0 to 60.</param>
/// <param name="OffsetMinutes">The <c>time-offset</c> in minutes east of UTC. "Z" is 0.</param>
internal readonly record struct Rfc3339Time(int Hour, int Minute, int Second, int OffsetMinutes);

/// <summary>
/// Scanners for the productions of RFC 3339 section 5.6, shared by the date and time format checkers.
/// Each scanner reads forward from a position and moves the position past what it read.
/// </summary>
internal static class Rfc3339Grammar
{
    private const int MinutesPerDay = 24 * 60;

    /// <summary>
    /// Reads <c>full-date = date-fullyear "-" date-month "-" date-mday</c> from RFC 3339 section 5.6.
    /// The day must exist in the month and year, as RFC 3339 section 5.7 requires.
    /// </summary>
    public static bool TryReadFullDate(ReadOnlySpan<char> characters, ref int position, out int year, out int month, out int day)
    {
        year = 0;
        month = 0;
        day = 0;

        // date-fullyear = 4DIGIT
        if (!TryReadTwoDigits(characters, position, out int century) || !TryReadTwoDigits(characters, position + 2, out int yearOfCentury))
        {
            return false;
        }

        year = century * 100 + yearOfCentury;
        position += 4;

        if (!TryReadCharacter(characters, ref position, '-'))
        {
            return false;
        }

        // date-month = 2DIGIT ; 01-12
        if (!TryReadTwoDigits(characters, position, out month) || month < 1 || month > 12)
        {
            return false;
        }

        position += 2;

        if (!TryReadCharacter(characters, ref position, '-'))
        {
            return false;
        }

        // date-mday = 2DIGIT ; 01-28, 01-29, 01-30, 01-31 based on month/year
        if (!TryReadTwoDigits(characters, position, out day) || day < 1 || day > DaysInMonth(year, month))
        {
            return false;
        }

        position += 2;
        return true;
    }

    /// <summary>
    /// Reads <c>full-time = partial-time time-offset</c> from RFC 3339 section 5.6.
    /// A second of 60 is accepted here. The caller applies the leap second rules of section 5.7.
    /// </summary>
    public static bool TryReadFullTime(ReadOnlySpan<char> characters, ref int position, out Rfc3339Time time)
    {
        time = default;

        // partial-time = time-hour ":" time-minute ":" time-second [time-secfrac]
        if (!TryReadTwoDigits(characters, position, out int hour) || hour > 23)
        {
            return false;
        }

        position += 2;

        if (!TryReadCharacter(characters, ref position, ':'))
        {
            return false;
        }

        if (!TryReadTwoDigits(characters, position, out int minute) || minute > 59)
        {
            return false;
        }

        position += 2;

        if (!TryReadCharacter(characters, ref position, ':'))
        {
            return false;
        }

        // time-second = 2DIGIT ; 00-58, 00-59, 00-60 based on leap second rules
        if (!TryReadTwoDigits(characters, position, out int second) || second > 60)
        {
            return false;
        }

        position += 2;

        // time-secfrac = "." 1*DIGIT
        if (position < characters.Length && characters[position] == '.')
        {
            position++;
            int firstDigit = position;
            while (position < characters.Length && char.IsAsciiDigit(characters[position]))
            {
                position++;
            }

            if (position == firstDigit)
            {
                return false;
            }
        }

        // time-offset = "Z" / time-numoffset
        if (position >= characters.Length)
        {
            return false;
        }

        int offsetMinutes;
        char offsetStart = characters[position];
        if (offsetStart == 'Z' || offsetStart == 'z')
        {
            position++;
            offsetMinutes = 0;
        }
        else if (offsetStart == '+' || offsetStart == '-')
        {
            // time-numoffset = ("+" / "-") time-hour ":" time-minute
            position++;
            if (!TryReadTwoDigits(characters, position, out int offsetHour) || offsetHour > 23)
            {
                return false;
            }

            position += 2;

            if (!TryReadCharacter(characters, ref position, ':'))
            {
                return false;
            }

            if (!TryReadTwoDigits(characters, position, out int offsetMinute) || offsetMinute > 59)
            {
                return false;
            }

            position += 2;
            offsetMinutes = offsetHour * 60 + offsetMinute;
            if (offsetStart == '-')
            {
                offsetMinutes = -offsetMinutes;
            }
        }
        else
        {
            return false;
        }

        time = new Rfc3339Time(hour, minute, second, offsetMinutes);
        return true;
    }

    /// <summary>
    /// Says whether a minute of the day, counted in UTC, is 23:59.
    /// RFC 3339 section 5.7 places a leap second at 23:59:60 UTC, shifted by the zone offset.
    /// The minute may fall on the day before or the day after, so it is reduced to one day first.
    /// </summary>
    public static bool IsLastMinuteOfUtcDay(int utcMinuteOfDay)
    {
        int minuteOfDay = ((utcMinuteOfDay % MinutesPerDay) + MinutesPerDay) % MinutesPerDay;
        return minuteOfDay == MinutesPerDay - 1;
    }

    /// <summary>
    /// Says whether a local date, moved into UTC, is the last day of its month.
    /// RFC 3339 section 5.7 allows a leap second only at the end of a month.
    /// </summary>
    /// <param name="year">The local year.</param>
    /// <param name="month">The local month.</param>
    /// <param name="day">The local day, already checked against the month.</param>
    /// <param name="utcMinuteOfDay">The local minute of the day less the offset. Below 0 means the UTC date is the day before. 1440 or more means the day after.</param>
    public static bool IsLastDayOfMonthInUtc(int year, int month, int day, int utcMinuteOfDay)
    {
        int lastDay = DaysInMonth(year, month);
        if (utcMinuteOfDay < 0)
        {
            // The day before day 1 is the last day of the month before. Any other day before is not a month end.
            return day == 1;
        }

        if (utcMinuteOfDay >= MinutesPerDay)
        {
            // The day after the last day is the first of the next month, and no month has one day.
            return day + 1 == lastDay;
        }

        return day == lastDay;
    }

    /// <summary>
    /// The number of days in a month, from the table in RFC 3339 section 5.7.
    /// A leap year follows the Gregorian rule of RFC 3339 Appendix C.
    /// </summary>
    public static int DaysInMonth(int year, int month)
    {
        return month switch
        {
            2 => IsLeapYear(year) ? 29 : 28,
            4 or 6 or 9 or 11 => 30,
            _ => 31,
        };
    }

    /// <summary>The Gregorian leap year rule of RFC 3339 Appendix C.</summary>
    public static bool IsLeapYear(int year)
    {
        return year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
    }

    /// <summary>
    /// Reads <c>2DIGIT</c> at a position without moving it. Only ASCII digits count, as RFC 5234 appendix B.1 defines DIGIT.
    /// </summary>
    public static bool TryReadTwoDigits(ReadOnlySpan<char> characters, int position, out int value)
    {
        value = 0;
        if (position < 0 || position + 2 > characters.Length)
        {
            return false;
        }

        char tens = characters[position];
        char units = characters[position + 1];
        if (!char.IsAsciiDigit(tens) || !char.IsAsciiDigit(units))
        {
            return false;
        }

        value = (tens - '0') * 10 + (units - '0');
        return true;
    }

    /// <summary>Reads one expected character and moves past it.</summary>
    public static bool TryReadCharacter(ReadOnlySpan<char> characters, ref int position, char expected)
    {
        if (position >= characters.Length || characters[position] != expected)
        {
            return false;
        }

        position++;
        return true;
    }
}
