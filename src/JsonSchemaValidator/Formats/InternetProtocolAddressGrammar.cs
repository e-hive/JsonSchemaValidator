namespace JsonSchemaValidator;

/// <summary>
/// Scanners for the textual forms of IPv4 and IPv6 addresses.
/// The <c>ipv4</c> and <c>ipv6</c> formats use them, and so do the address literals of the <c>email</c> and <c>idn-email</c> formats.
/// Every method reads the characters from <c>start</c> up to, but not including, <c>end</c>.
/// </summary>
internal static class InternetProtocolAddressGrammar
{
    /// <summary>
    /// Says whether the range is four decimal numbers from 0 to 255 joined by dots.
    /// RFC 2673 section 3.2: <c>dotted-quad = decbyte "." decbyte "." decbyte "." decbyte</c>, <c>decbyte = 1*3DIGIT</c>, and each number is 0 to 255.
    /// RFC 5321 section 4.1.3 has the same shape: <c>IPv4-address-literal = Snum 3("." Snum)</c>, <c>Snum = 1*3DIGIT</c>.
    /// Both rules allow leading zeros. A caller that must refuse them passes <c>false</c> for <paramref name="allowLeadingZeros"/>.
    /// </summary>
    public static bool IsDottedQuad(string text, int start, int end, bool allowLeadingZeros)
    {
        int position = start;
        for (int part = 0; part < 4; part++)
        {
            if (part > 0)
            {
                if (position >= end || text[position] != '.')
                {
                    return false;
                }

                position++;
            }

            int digitsStart = position;
            int value = 0;
            while (position < end && position - digitsStart < 3 && char.IsAsciiDigit(text[position]))
            {
                value = (value * 10) + (text[position] - '0');
                position++;
            }

            int digitCount = position - digitsStart;
            if (digitCount == 0 || value > 255)
            {
                return false;
            }

            if (!allowLeadingZeros && digitCount > 1 && text[digitsStart] == '0')
            {
                return false;
            }
        }

        return position == end;
    }

    /// <summary>
    /// Says whether the range is an IPv6 address in one of the three text forms of RFC 4291 section 2.2.
    /// A group is one to four hexadecimal digits. Eight groups are needed in all.
    /// One <c>"::"</c> may stand for <paramref name="minimumGroupsReplacedByCompression"/> or more groups of zeros, and it may appear only once.
    /// The last two groups may be written as a dotted quad instead.
    /// RFC 4291 lets <c>"::"</c> stand for one group. RFC 5321 section 4.1.3 asks for at least two, so its callers pass 2.
    /// </summary>
    public static bool IsIpv6(string text, int start, int end, int minimumGroupsReplacedByCompression, bool allowLeadingZerosInDottedQuad)
    {
        if (start >= end)
        {
            return false;
        }

        int position = start;
        int groupCount = 0;
        bool compressionSeen = false;

        if (text[position] == ':')
        {
            // A leading colon is only allowed as the start of "::". RFC 4291 section 2.2, form 2.
            if (position + 1 >= end || text[position + 1] != ':')
            {
                return false;
            }

            compressionSeen = true;
            position += 2;
        }

        while (position < end)
        {
            int groupStart = position;
            while (position < end && char.IsAsciiHexDigit(text[position]))
            {
                position++;
            }

            if (position < end && text[position] == '.')
            {
                // The rest must be a dotted quad, which fills the last two groups. RFC 4291 section 2.2, form 3.
                if (!IsDottedQuad(text, groupStart, end, allowLeadingZerosInDottedQuad))
                {
                    return false;
                }

                groupCount += 2;
                position = end;
                break;
            }

            int digitCount = position - groupStart;
            if (digitCount == 0 || digitCount > 4)
            {
                return false;
            }

            groupCount++;
            if (groupCount > 8)
            {
                return false;
            }

            if (position == end)
            {
                break;
            }

            if (text[position] != ':')
            {
                return false;
            }

            position++;
            if (position < end && text[position] == ':')
            {
                // "::" may appear only once. RFC 4291 section 2.2, form 2.
                if (compressionSeen)
                {
                    return false;
                }

                compressionSeen = true;
                position++;
            }
            else if (position == end)
            {
                // A single trailing colon leaves the last group empty.
                return false;
            }
        }

        if (compressionSeen)
        {
            return groupCount + minimumGroupsReplacedByCompression <= 8;
        }

        return groupCount == 8;
    }
}
