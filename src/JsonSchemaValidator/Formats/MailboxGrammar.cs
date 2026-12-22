using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// A scanner for the "Mailbox" rule of RFC 5321 section 4.1.2, with the RFC 6531 section 3.3 extension when asked for.
/// The <c>email</c> and <c>idn-email</c> formats use it.
/// </summary>
internal static class MailboxGrammar
{
    /// <summary>The longest local part, in octets. RFC 5321 section 4.5.3.1.1.</summary>
    private const int MaximumLocalPartOctets = 64;

    /// <summary>
    /// Says whether the whole text is <c>Local-part "@" ( Domain / address-literal )</c>. RFC 5321 section 4.1.2.
    /// When <paramref name="allowInternationalized"/> is true, any non-ASCII character is also allowed in an atom and in a quoted string. RFC 6531 section 3.3.
    /// A domain that is not an address literal is passed to <paramref name="isValidDomain"/>.
    /// </summary>
    public static bool IsMailbox(string text, bool allowInternationalized, Func<string, bool> isValidDomain)
    {
        if (!TryScanLocalPart(text, allowInternationalized, out int localPartEnd))
        {
            return false;
        }

        if (localPartEnd >= text.Length || text[localPartEnd] != '@')
        {
            return false;
        }

        int domainStart = localPartEnd + 1;
        if (domainStart >= text.Length)
        {
            return false;
        }

        if (text[domainStart] == '[')
        {
            return IsAddressLiteral(text, domainStart, text.Length);
        }

        // RFC 5321 section 4.1.2: Domain = sub-domain *("." sub-domain). There is no trailing dot.
        if (text[^1] == '.')
        {
            return false;
        }

        return isValidDomain(text.Substring(domainStart));
    }

    /// <summary>
    /// Reads a local part from the start of the text and gives the position just after it.
    /// RFC 5321 section 4.1.2: <c>Local-part = Dot-string / Quoted-string</c>.
    /// The local part may be at most 64 octets long. RFC 5321 section 4.5.3.1.1.
    /// </summary>
    private static bool TryScanLocalPart(string text, bool allowInternationalized, out int localPartEnd)
    {
        bool scanned = text.Length > 0 && text[0] == '"'
            ? TryScanQuotedString(text, allowInternationalized, out localPartEnd)
            : TryScanDotString(text, allowInternationalized, out localPartEnd);

        return scanned && CountUtf8Octets(text, localPartEnd) <= MaximumLocalPartOctets;
    }

    /// <summary>
    /// Reads <c>Dot-string = Atom *("." Atom)</c> and <c>Atom = 1*atext</c>. RFC 5321 section 4.1.2.
    /// Every atom must have at least one character, so a leading dot, a trailing dot and two dots together are refused.
    /// </summary>
    private static bool TryScanDotString(string text, bool allowInternationalized, out int position)
    {
        position = 0;
        while (true)
        {
            int atomStart = position;
            while (position < text.Length)
            {
                int width = MeasureAtomCharacter(text, position, allowInternationalized);
                if (width == 0)
                {
                    break;
                }

                position += width;
            }

            if (position == atomStart)
            {
                return false;
            }

            if (position < text.Length && text[position] == '.')
            {
                position++;
                continue;
            }

            return true;
        }
    }

    /// <summary>
    /// Reads <c>Quoted-string = DQUOTE *QcontentSMTP DQUOTE</c>. RFC 5321 section 4.1.2.
    /// <c>qtextSMTP</c> is printable ASCII except the double quote and the backslash.
    /// <c>quoted-pairSMTP</c> is a backslash followed by one printable ASCII character or a space.
    /// RFC 6531 section 3.3 adds non-ASCII characters to <c>qtextSMTP</c> but not to <c>quoted-pairSMTP</c>.
    /// </summary>
    private static bool TryScanQuotedString(string text, bool allowInternationalized, out int position)
    {
        position = 1;
        while (position < text.Length)
        {
            char character = text[position];
            if (character == '"')
            {
                position++;
                return true;
            }

            if (character == '\\')
            {
                // quoted-pairSMTP = %d92 %d32-126
                if (position + 1 >= text.Length || !IsPrintableAsciiOrSpace(text[position + 1]))
                {
                    return false;
                }

                position += 2;
                continue;
            }

            if (IsPrintableAsciiOrSpace(character))
            {
                // qtextSMTP = %d32-33 / %d35-91 / %d93-126. The double quote and backslash are handled above.
                position++;
                continue;
            }

            int width = allowInternationalized ? MeasureNonAsciiScalar(text, position) : 0;
            if (width == 0)
            {
                return false;
            }

            position += width;
        }

        return false;
    }

    /// <summary>
    /// Gives the number of UTF-16 code units of the <c>atext</c> character at the position, or 0 if there is none.
    /// RFC 5322 section 3.2.3: <c>atext</c> is a letter, a digit, or one of <c>!#$%&amp;'*+-/=?^_`{|}~</c>.
    /// RFC 6531 section 3.3 adds every non-ASCII character.
    /// </summary>
    private static int MeasureAtomCharacter(string text, int position, bool allowInternationalized)
    {
        char character = text[position];
        if (char.IsAsciiLetterOrDigit(character))
        {
            return 1;
        }

        switch (character)
        {
            case '!':
            case '#':
            case '$':
            case '%':
            case '&':
            case '\'':
            case '*':
            case '+':
            case '-':
            case '/':
            case '=':
            case '?':
            case '^':
            case '_':
            case '`':
            case '{':
            case '|':
            case '}':
            case '~':
                return 1;
        }

        return allowInternationalized ? MeasureNonAsciiScalar(text, position) : 0;
    }

    /// <summary>
    /// Gives the number of UTF-16 code units of the non-ASCII Unicode scalar value at the position, or 0 if there is none.
    /// RFC 6532 section 3.1: <c>UTF8-non-ascii</c> is any well-formed UTF-8 sequence other than ASCII.
    /// A lone surrogate is not a scalar value and gives 0.
    /// </summary>
    private static int MeasureNonAsciiScalar(string text, int position)
    {
        if (text[position] < 0x80)
        {
            return 0;
        }

        if (!Rune.TryGetRuneAt(text, position, out Rune scalar))
        {
            return 0;
        }

        return scalar.Utf16SequenceLength;
    }

    /// <summary>Says whether the character is in <c>%d32-126</c>.</summary>
    private static bool IsPrintableAsciiOrSpace(char character)
    {
        return character >= ' ' && character <= '~';
    }

    /// <summary>
    /// Counts the UTF-8 octets of the text before the end position.
    /// The scanners only accept well-formed text, so every surrogate here is part of a pair.
    /// </summary>
    private static int CountUtf8Octets(string text, int end)
    {
        int octets = 0;
        int position = 0;
        while (position < end)
        {
            if (!Rune.TryGetRuneAt(text, position, out Rune scalar))
            {
                return int.MaxValue;
            }

            octets += scalar.Utf8SequenceLength;
            position += scalar.Utf16SequenceLength;
        }

        return octets;
    }

    /// <summary>
    /// Says whether the range is an address literal in square brackets. RFC 5321 section 4.1.3:
    /// <c>address-literal = "[" ( IPv4-address-literal / IPv6-address-literal / General-address-literal ) "]"</c>.
    /// <c>IPv6-address-literal = "IPv6:" IPv6-addr</c>. The tag is matched without regard to case, as RFC 5234 section 2.3 says for quoted strings in ABNF.
    /// A General-address-literal needs a tag registered with IANA. "IPv6" is the only one registered, so every other tag is refused.
    /// </summary>
    private static bool IsAddressLiteral(string text, int start, int end)
    {
        if (end - start < 2 || text[start] != '[' || text[end - 1] != ']')
        {
            return false;
        }

        int innerStart = start + 1;
        int innerEnd = end - 1;
        const string ipv6Tag = "IPv6:";
        if (innerEnd - innerStart >= ipv6Tag.Length
            && string.Compare(text, innerStart, ipv6Tag, 0, ipv6Tag.Length, StringComparison.OrdinalIgnoreCase) == 0)
        {
            // RFC 5321 section 4.1.3, IPv6-comp and IPv6v4-comp: "::" stands for at least two groups. Snum allows leading zeros.
            return InternetProtocolAddressGrammar.IsIpv6(
                text,
                innerStart + ipv6Tag.Length,
                innerEnd,
                minimumGroupsReplacedByCompression: 2,
                allowLeadingZerosInDottedQuad: true);
        }

        // IPv4-address-literal = Snum 3("." Snum). RFC 5321 section 4.1.3.
        return InternetProtocolAddressGrammar.IsDottedQuad(text, innerStart, innerEnd, allowLeadingZeros: true);
    }
}
