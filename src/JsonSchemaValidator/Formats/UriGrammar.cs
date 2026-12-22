using System.Buffers;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// A hand-written parser for the URI grammar of RFC 3986 and the IRI grammar of RFC 3987.
/// The uri, uri-reference, iri and iri-reference format checkers share it.
/// </summary>
internal static class UriGrammar
{
    // Characters each component allows besides unreserved, sub-delims and pct-encoded.
    private const string UserinfoExtra = ":";
    private const string RegNameExtra = "";
    private const string PathExtra = ":@/";
    private const string QueryOrFragmentExtra = ":@/?";
    private const string IpvFutureExtra = ":";

    /// <summary>
    /// Checks a whole string against <c>URI</c> or <c>URI-reference</c> from RFC 3986 section 4.1,
    /// or against <c>IRI</c> or <c>IRI-reference</c> from RFC 3987 section 2.2.
    /// </summary>
    /// <param name="text">The string to check.</param>
    /// <param name="requireScheme">True for <c>URI</c> and <c>IRI</c>. False also allows a relative reference (RFC 3986 section 4.2).</param>
    /// <param name="international">True for the RFC 3987 grammar, which adds <c>ucschar</c> and <c>iprivate</c>.</param>
    public static bool IsValid(string text, bool requireScheme, bool international)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> remaining = text;

        // The first "#" starts the fragment, because no earlier component allows "#" (RFC 3986 section 3.5).
        int hashIndex = remaining.IndexOf('#');
        if (hashIndex >= 0)
        {
            // RFC 3987 section 2.2: ifragment does not allow iprivate.
            if (!IsValidComponent(remaining[(hashIndex + 1)..], QueryOrFragmentExtra, international, allowPrivate: false))
            {
                return false;
            }

            remaining = remaining[..hashIndex];
        }

        // The first "?" starts the query, because the path and authority do not allow "?" (RFC 3986 section 3.4).
        int questionIndex = remaining.IndexOf('?');
        if (questionIndex >= 0)
        {
            // RFC 3987 section 2.2: iquery allows iprivate.
            if (!IsValidComponent(remaining[(questionIndex + 1)..], QueryOrFragmentExtra, international, allowPrivate: international))
            {
                return false;
            }

            remaining = remaining[..questionIndex];
        }

        int schemeLength = SchemeLength(remaining);
        bool hasScheme = schemeLength >= 0;
        if (hasScheme)
        {
            remaining = remaining[(schemeLength + 1)..];
        }
        else if (requireScheme)
        {
            return false;
        }

        // RFC 3986 section 3: "//" starts an authority, which ends at the next "/".
        if (remaining.StartsWith("//", StringComparison.Ordinal))
        {
            remaining = remaining[2..];
            int pathStart = remaining.IndexOf('/');
            if (pathStart < 0)
            {
                pathStart = remaining.Length;
            }

            // The rest is path-abempty: empty or starting with "/".
            return IsValidAuthority(remaining[..pathStart], international)
                && IsValidComponent(remaining[pathStart..], PathExtra, international, allowPrivate: false);
        }

        // RFC 3986 section 4.2: in a relative reference without an authority the path is
        // path-absolute, path-noscheme or path-empty. path-noscheme has no ":" in its first segment.
        if (!hasScheme && !remaining.StartsWith('/'))
        {
            int firstSegmentEnd = remaining.IndexOf('/');
            ReadOnlySpan<char> firstSegment = firstSegmentEnd < 0 ? remaining : remaining[..firstSegmentEnd];
            if (firstSegment.Contains(':'))
            {
                return false;
            }
        }

        // With a scheme the path is path-absolute, path-rootless or path-empty (RFC 3986 section 3).
        // A path that starts with "//" went to the authority branch above, so path-absolute holds here.
        return IsValidComponent(remaining, PathExtra, international, allowPrivate: false);
    }

    /// <summary>
    /// Checks <c>IPv6address</c> from RFC 3986 section 3.2.2.
    /// At most one "::" stands for one or more zero groups, and the last 32 bits may be an IPv4address.
    /// </summary>
    public static bool IsIpv6Address(ReadOnlySpan<char> text)
    {
        int doubleColonIndex = text.IndexOf("::", StringComparison.Ordinal);
        if (doubleColonIndex < 0)
        {
            return CountPieces(text, mayEndWithIpv4: true) == 8;
        }

        ReadOnlySpan<char> left = text[..doubleColonIndex];
        ReadOnlySpan<char> right = text[(doubleColonIndex + 2)..];
        if (right.Contains("::", StringComparison.Ordinal))
        {
            return false;
        }

        int leftCount = left.IsEmpty ? 0 : CountPieces(left, mayEndWithIpv4: false);
        int rightCount = right.IsEmpty ? 0 : CountPieces(right, mayEndWithIpv4: true);
        if (leftCount < 0 || rightCount < 0)
        {
            return false;
        }

        // "::" replaces at least one 16-bit group, so at most 7 groups are written out.
        return leftCount + rightCount <= 7;
    }

    /// <summary>
    /// Checks <c>IPv4address</c> from RFC 3986 section 3.2.2: four dec-octet values from 0 to 255
    /// separated by ".", with no leading zero.
    /// </summary>
    public static bool IsIpv4Address(ReadOnlySpan<char> text)
    {
        int octetCount = 0;
        while (true)
        {
            int dotIndex = text.IndexOf('.');
            ReadOnlySpan<char> octet = dotIndex < 0 ? text : text[..dotIndex];
            if (!IsDecOctet(octet))
            {
                return false;
            }

            octetCount++;
            if (dotIndex < 0)
            {
                return octetCount == 4;
            }

            if (octetCount == 4)
            {
                return false;
            }

            text = text[(dotIndex + 1)..];
        }
    }

    /// <summary>True for <c>ucschar</c> from RFC 3987 section 2.2.</summary>
    public static bool IsUcschar(int codePoint)
    {
        if (codePoint is >= 0xA0 and <= 0xD7FF or >= 0xF900 and <= 0xFDCF or >= 0xFDF0 and <= 0xFFEF)
        {
            return true;
        }

        // Planes 1 to 14 without the last two code points of each plane, and without U+E0000 to U+E0FFF.
        return codePoint is >= 0x10000 and <= 0xEFFFD
            && (codePoint & 0xFFFF) <= 0xFFFD
            && codePoint is not (>= 0xE0000 and <= 0xE0FFF);
    }

    /// <summary>True for <c>iprivate</c> from RFC 3987 section 2.2.</summary>
    public static bool IsIprivate(int codePoint)
    {
        return codePoint is >= 0xE000 and <= 0xF8FF or >= 0xF0000 and <= 0xFFFFD or >= 0x100000 and <= 0x10FFFD;
    }

    /// <summary>True for <c>unreserved</c> from RFC 3986 section 2.3.</summary>
    public static bool IsUnreserved(char character)
    {
        return char.IsAsciiLetter(character) || char.IsAsciiDigit(character) || character is '-' or '.' or '_' or '~';
    }

    /// <summary>True for <c>sub-delims</c> from RFC 3986 section 2.2.</summary>
    public static bool IsSubDelimiter(char character)
    {
        return character is '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';
    }

    /// <summary>
    /// True when <paramref name="text"/> starts with <c>pct-encoded</c> from RFC 3986 section 2.1:
    /// "%" followed by two hexadecimal digits.
    /// </summary>
    public static bool StartsWithPercentEncoded(ReadOnlySpan<char> text)
    {
        return text.Length >= 3 && text[0] == '%' && char.IsAsciiHexDigit(text[1]) && char.IsAsciiHexDigit(text[2]);
    }

    /// <summary>
    /// Returns the length of the scheme when the text starts with <c>scheme ":"</c> (RFC 3986 section 3.1),
    /// or -1 when it does not.
    /// </summary>
    private static int SchemeLength(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !char.IsAsciiLetter(text[0]))
        {
            return -1;
        }

        for (int index = 1; index < text.Length; index++)
        {
            char character = text[index];
            if (character == ':')
            {
                return index;
            }

            if (!char.IsAsciiLetter(character) && !char.IsAsciiDigit(character) && character is not ('+' or '-' or '.'))
            {
                return -1;
            }
        }

        return -1;
    }

    /// <summary>
    /// Checks <c>authority = [ userinfo "@" ] host [ ":" port ]</c> from RFC 3986 section 3.2,
    /// or <c>iauthority</c> from RFC 3987 section 2.2.
    /// </summary>
    private static bool IsValidAuthority(ReadOnlySpan<char> authority, bool international)
    {
        // userinfo does not allow "@", so the first "@" ends it (RFC 3986 section 3.2.1).
        int atIndex = authority.IndexOf('@');
        if (atIndex >= 0)
        {
            if (!IsValidComponent(authority[..atIndex], UserinfoExtra, international, allowPrivate: false))
            {
                return false;
            }

            authority = authority[(atIndex + 1)..];
        }

        ReadOnlySpan<char> port;
        if (authority.StartsWith('['))
        {
            // IP-literal = "[" ( IPv6address / IPvFuture ) "]" (RFC 3986 section 3.2.2).
            int closeIndex = authority.IndexOf(']');
            if (closeIndex < 0 || !IsValidIpLiteralContent(authority[1..closeIndex]))
            {
                return false;
            }

            ReadOnlySpan<char> afterHost = authority[(closeIndex + 1)..];
            if (afterHost.IsEmpty)
            {
                return true;
            }

            if (afterHost[0] != ':')
            {
                return false;
            }

            port = afterHost[1..];
        }
        else
        {
            // reg-name does not allow ":", so the first ":" starts the port (RFC 3986 section 3.2.2).
            // IPv4address is a subset of reg-name, so reg-name covers it.
            int colonIndex = authority.IndexOf(':');
            ReadOnlySpan<char> host = colonIndex < 0 ? authority : authority[..colonIndex];
            if (!IsValidComponent(host, RegNameExtra, international, allowPrivate: false))
            {
                return false;
            }

            port = colonIndex < 0 ? [] : authority[(colonIndex + 1)..];
        }

        // port = *DIGIT (RFC 3986 section 3.2.3). The grammar sets no upper limit.
        foreach (char character in port)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks the text between "[" and "]": <c>IPv6address</c>, or
    /// <c>IPvFuture = "v" 1*HEXDIG "." 1*( unreserved / sub-delims / ":" )</c> (RFC 3986 section 3.2.2).
    /// RFC 3987 keeps this production ASCII only.
    /// </summary>
    private static bool IsValidIpLiteralContent(ReadOnlySpan<char> text)
    {
        // ABNF quoted strings are case-insensitive (RFC 5234 section 2.3), so "v" and "V" both match.
        if (text.IsEmpty || text[0] is not ('v' or 'V'))
        {
            return IsIpv6Address(text);
        }

        int index = 1;
        while (index < text.Length && char.IsAsciiHexDigit(text[index]))
        {
            index++;
        }

        if (index == 1 || index >= text.Length || text[index] != '.')
        {
            return false;
        }

        ReadOnlySpan<char> rest = text[(index + 1)..];
        if (rest.IsEmpty)
        {
            return false;
        }

        foreach (char character in rest)
        {
            if (!IsUnreserved(character) && !IsSubDelimiter(character) && !IpvFutureExtra.Contains(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Counts the 16-bit groups in a ":"-separated list of <c>h16</c> pieces (RFC 3986 section 3.2.2).
    /// When allowed, the last piece may be an IPv4address, which counts as two groups.
    /// Returns -1 when a piece is not valid.
    /// </summary>
    private static int CountPieces(ReadOnlySpan<char> text, bool mayEndWithIpv4)
    {
        int count = 0;
        while (true)
        {
            int colonIndex = text.IndexOf(':');
            ReadOnlySpan<char> piece = colonIndex < 0 ? text : text[..colonIndex];
            bool isLast = colonIndex < 0;
            if (IsH16(piece))
            {
                count++;
            }
            else if (isLast && mayEndWithIpv4 && IsIpv4Address(piece))
            {
                count += 2;
            }
            else
            {
                return -1;
            }

            if (isLast)
            {
                return count;
            }

            text = text[(colonIndex + 1)..];
        }
    }

    /// <summary>True for <c>h16 = 1*4HEXDIG</c> (RFC 3986 section 3.2.2).</summary>
    private static bool IsH16(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || text.Length > 4)
        {
            return false;
        }

        foreach (char character in text)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True for <c>dec-octet</c> (RFC 3986 section 3.2.2): 0 to 255 with no leading zero.</summary>
    private static bool IsDecOctet(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || text.Length > 3)
        {
            return false;
        }

        foreach (char character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        if (text.Length > 1 && text[0] == '0')
        {
            return false;
        }

        int value = 0;
        foreach (char character in text)
        {
            value = (value * 10) + (character - '0');
        }

        return value <= 255;
    }

    /// <summary>
    /// Checks that every character of a component is <c>unreserved</c>, <c>sub-delims</c>,
    /// <c>pct-encoded</c> or one of <paramref name="extraAscii"/> (RFC 3986 section 3).
    /// With <paramref name="international"/> it also allows <c>ucschar</c>, and with
    /// <paramref name="allowPrivate"/> also <c>iprivate</c> (RFC 3987 section 2.2).
    /// It reads by rune, so code points above U+FFFF count, and a lone surrogate is not valid.
    /// </summary>
    private static bool IsValidComponent(ReadOnlySpan<char> text, string extraAscii, bool international, bool allowPrivate)
    {
        int index = 0;
        while (index < text.Length)
        {
            char character = text[index];
            if (character == '%')
            {
                if (!StartsWithPercentEncoded(text[index..]))
                {
                    return false;
                }

                index += 3;
                continue;
            }

            if (char.IsAscii(character))
            {
                if (!IsUnreserved(character) && !IsSubDelimiter(character) && !extraAscii.Contains(character))
                {
                    return false;
                }

                index++;
                continue;
            }

            if (!international)
            {
                return false;
            }

            if (Rune.DecodeFromUtf16(text[index..], out Rune rune, out int consumed) != OperationStatus.Done)
            {
                return false;
            }

            if (!IsUcschar(rune.Value) && !(allowPrivate && IsIprivate(rune.Value)))
            {
                return false;
            }

            index += consumed;
        }

        return true;
    }
}
