using System.Buffers;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// The <c>uri-template</c> format of JSON Schema Validation 2020-12 section 7.3.6:
/// a string that matches <c>URI-Template</c> from RFC 6570 section 2, at any level.
/// </summary>
internal static class UriTemplateFormat
{
    /// <summary>True when <paramref name="text"/> is a URI template as RFC 6570 section 2 defines it.</summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        ReadOnlySpan<char> template = text;
        int index = 0;
        while (index < template.Length)
        {
            char character = template[index];
            if (character == '{')
            {
                // expression = "{" [ operator ] variable-list "}" (RFC 6570 section 2.2).
                int closeIndex = template[(index + 1)..].IndexOf('}');
                if (closeIndex < 0 || !IsValidExpression(template.Slice(index + 1, closeIndex)))
                {
                    return false;
                }

                index += closeIndex + 2;
                continue;
            }

            if (character == '%')
            {
                if (!UriGrammar.StartsWithPercentEncoded(template[index..]))
                {
                    return false;
                }

                index += 3;
                continue;
            }

            if (char.IsAscii(character))
            {
                if (!IsLiteralAscii(character))
                {
                    return false;
                }

                index++;
                continue;
            }

            // literals allow ucschar and iprivate (RFC 6570 section 2.1). Reading by rune covers code
            // points above U+FFFF, and a lone surrogate is not valid.
            if (Rune.DecodeFromUtf16(template[index..], out Rune rune, out int consumed) != OperationStatus.Done)
            {
                return false;
            }

            if (!UriGrammar.IsUcschar(rune.Value) && !UriGrammar.IsIprivate(rune.Value))
            {
                return false;
            }

            index += consumed;
        }

        return true;
    }

    /// <summary>
    /// True for the ASCII part of <c>literals</c> (RFC 6570 section 2.1):
    /// %x21 / %x23-24 / %x26 / %x28-3B / %x3D / %x3F-5B / %x5D / %x5F / %x61-7A / %x7E.
    /// The test data also accepts the apostrophe, %x27, which the RFC's ABNF leaves out.
    /// "%" is handled by the caller as pct-encoded.
    /// </summary>
    private static bool IsLiteralAscii(char character)
    {
        return character is '!'
            or (>= '#' and <= '$')
            or '&'
            or '\''
            or (>= '(' and <= ';')
            or '='
            or (>= '?' and <= '[')
            or ']'
            or '_'
            or (>= 'a' and <= 'z')
            or '~';
    }

    /// <summary>
    /// Checks the text between "{" and "}": <c>[ operator ] variable-list</c> (RFC 6570 section 2.2 and 2.3).
    /// operator is op-level2, op-level3 or op-reserve.
    /// </summary>
    private static bool IsValidExpression(ReadOnlySpan<char> expression)
    {
        int index = 0;
        if (!expression.IsEmpty && expression[0] is '+' or '#' or '.' or '/' or ';' or '?' or '&' or '=' or ',' or '!' or '@' or '|')
        {
            index = 1;
        }

        // variable-list = varspec *( "," varspec ).
        while (true)
        {
            index = ReadVarspec(expression, index);
            if (index < 0)
            {
                return false;
            }

            if (index == expression.Length)
            {
                return true;
            }

            if (expression[index] != ',')
            {
                return false;
            }

            index++;
        }
    }

    /// <summary>
    /// Reads <c>varspec = varname [ modifier-level4 ]</c> (RFC 6570 section 2.3 and 2.4) from
    /// <paramref name="start"/>. Returns the index after it, or -1 when it is not valid.
    /// </summary>
    private static int ReadVarspec(ReadOnlySpan<char> expression, int start)
    {
        // varname = varchar *( ["."] varchar ).
        int index = ReadVarchar(expression, start);
        if (index < 0)
        {
            return -1;
        }

        while (index < expression.Length)
        {
            int next = expression[index] == '.' ? ReadVarchar(expression, index + 1) : ReadVarchar(expression, index);
            if (next < 0)
            {
                if (expression[index] == '.')
                {
                    return -1;
                }

                break;
            }

            index = next;
        }

        if (index == expression.Length)
        {
            return index;
        }

        // modifier-level4 = prefix / explode. explode = "*".
        if (expression[index] == '*')
        {
            return index + 1;
        }

        // prefix = ":" max-length, max-length = %x31-39 0*3DIGIT.
        if (expression[index] == ':')
        {
            index++;
            if (index >= expression.Length || expression[index] is < '1' or > '9')
            {
                return -1;
            }

            int digitsEnd = index + 1;
            while (digitsEnd < expression.Length && char.IsAsciiDigit(expression[digitsEnd]))
            {
                digitsEnd++;
            }

            return digitsEnd - index <= 4 ? digitsEnd : -1;
        }

        return index;
    }

    /// <summary>
    /// Reads one <c>varchar = ALPHA / DIGIT / "_" / pct-encoded</c> (RFC 6570 section 2.3) at
    /// <paramref name="index"/>. Returns the index after it, or -1 when there is none.
    /// </summary>
    private static int ReadVarchar(ReadOnlySpan<char> expression, int index)
    {
        if (index >= expression.Length)
        {
            return -1;
        }

        char character = expression[index];
        if (char.IsAsciiLetter(character) || char.IsAsciiDigit(character) || character == '_')
        {
            return index + 1;
        }

        return UriGrammar.StartsWithPercentEncoded(expression[index..]) ? index + 3 : -1;
    }
}
