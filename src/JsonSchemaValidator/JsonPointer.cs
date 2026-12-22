using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// JSON Pointer text, as RFC 6901 defines it.
/// </summary>
internal static class JsonPointer
{
    /// <summary>Writes one name as a reference token: "~" becomes "~0" and "/" becomes "~1".</summary>
    public static string EscapeToken(string name)
    {
        if (!name.Contains('~') && !name.Contains('/'))
        {
            return name;
        }

        return name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }

    /// <summary>
    /// Splits a pointer into its reference tokens, with "~1" read as "/" and "~0" as "~", by RFC 6901 sections 3 and 4.
    /// Returns <see langword="false"/> when the text is not a JSON Pointer: it does not start with "/", or a "~" is not followed by "0" or "1".
    /// </summary>
    public static bool TryParse(string pointer, out List<string> tokens)
    {
        tokens = [];
        if (pointer.Length == 0)
        {
            return true;
        }

        if (pointer[0] != '/')
        {
            return false;
        }

        foreach (string escaped in pointer[1..].Split('/'))
        {
            StringBuilder builder = new(escaped.Length);
            for (int index = 0; index < escaped.Length; index++)
            {
                char character = escaped[index];
                if (character != '~')
                {
                    builder.Append(character);
                    continue;
                }

                if (index + 1 >= escaped.Length || escaped[index + 1] is not ('0' or '1'))
                {
                    return false;
                }

                builder.Append(escaped[index + 1] == '0' ? '~' : '/');
                index++;
            }

            tokens.Add(builder.ToString());
        }

        return true;
    }

    /// <summary>Adds one name to a pointer.</summary>
    public static string Append(string pointer, string name)
    {
        return pointer + "/" + EscapeToken(name);
    }

    /// <summary>Adds one array index to a pointer.</summary>
    public static string Append(string pointer, int index)
    {
        return pointer + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Writes a pointer in the URI fragment form of RFC 6901 section 6, without the leading "#".
    /// Every character a URI fragment cannot hold as it is, by RFC 3986, is percent-encoded from its UTF-8 bytes.
    /// </summary>
    public static string ToUriFragment(string pointer)
    {
        bool needsEncoding = false;
        foreach (char character in pointer)
        {
            if (!IsAllowedInFragment(character))
            {
                needsEncoding = true;
                break;
            }
        }

        if (!needsEncoding)
        {
            return pointer;
        }

        StringBuilder builder = new(pointer.Length + 16);
        Span<byte> bytes = stackalloc byte[4];
        for (int index = 0; index < pointer.Length; index++)
        {
            char character = pointer[index];
            if (IsAllowedInFragment(character))
            {
                builder.Append(character);
                continue;
            }

            int written;
            if (char.IsHighSurrogate(character) && index + 1 < pointer.Length && char.IsLowSurrogate(pointer[index + 1]))
            {
                written = Encoding.UTF8.GetBytes(pointer.AsSpan(index, 2), bytes);
                index++;
            }
            else if (char.IsSurrogate(character))
            {
                // Half of a surrogate pair has no UTF-8 form. The replacement character U+FFFD stands in for it.
                written = Encoding.UTF8.GetBytes("\uFFFD", bytes);
            }
            else
            {
                written = Encoding.UTF8.GetBytes(pointer.AsSpan(index, 1), bytes);
            }

            for (int byteIndex = 0; byteIndex < written; byteIndex++)
            {
                builder.Append('%').Append(bytes[byteIndex].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    private static bool IsAllowedInFragment(char character)
    {
        // RFC 3986: fragment = *( pchar / "/" / "?" ), pchar = unreserved / pct-encoded / sub-delims / ":" / "@".
        // "%" is not in the list, so a "%" in a pointer is encoded too.
        if (char.IsAsciiLetterOrDigit(character))
        {
            return true;
        }

        return character switch
        {
            '-' or '.' or '_' or '~' => true,
            '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=' => true,
            ':' or '@' or '/' or '?' => true,
            _ => false,
        };
    }
}
