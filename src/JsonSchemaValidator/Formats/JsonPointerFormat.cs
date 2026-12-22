namespace JsonSchemaValidator;

/// <summary>
/// Checks the "json-pointer" format from JSON Schema Validation 2020-12 section 7.3.7.
/// The grammar is RFC 6901 section 3, applied to the string after JSON unescaping as RFC 6901 section 5 describes.
/// </summary>
internal static class JsonPointerFormat
{
    /// <summary>
    /// Returns true when the text is a JSON Pointer by RFC 6901 section 3.
    /// The text is either empty or a sequence of "/" followed by a reference token.
    /// </summary>
    public static bool IsValid(string text)
    {
        if (text.Length == 0)
        {
            return true;
        }

        if (text[0] != '/')
        {
            return false;
        }

        return IsValidReferenceTokens(text, 0);
    }

    /// <summary>
    /// Checks the part of the text from the start index on, which must begin with "/".
    /// RFC 6901 section 3 allows any character in a reference token except that "~" must be followed by "0" or "1".
    /// The range %x7F-10FFFF in RFC 6901 section 3 is read as numbers, so a lone surrogate passes.
    /// </summary>
    internal static bool IsValidReferenceTokens(string text, int startIndex)
    {
        for (int index = startIndex; index < text.Length; index++)
        {
            if (text[index] != '~')
            {
                continue;
            }

            if (index + 1 >= text.Length)
            {
                return false;
            }

            char next = text[index + 1];
            if (next != '0' && next != '1')
            {
                return false;
            }

            index++;
        }

        return true;
    }
}
