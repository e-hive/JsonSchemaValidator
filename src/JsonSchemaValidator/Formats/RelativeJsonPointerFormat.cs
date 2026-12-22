namespace JsonSchemaValidator;

/// <summary>
/// Checks the "relative-json-pointer" format from JSON Schema Validation 2020-12 section 7.3.7.
/// The grammar is draft-handrews-relative-json-pointer-01 section 3, the draft that 2020-12 cites.
/// </summary>
internal static class RelativeJsonPointerFormat
{
    /// <summary>
    /// Returns true when the text is a Relative JSON Pointer.
    /// Section 3 of the draft: a non-negative-integer followed by either a JSON Pointer or "#".
    /// A non-negative-integer is "0" or an ASCII digit 1 to 9 followed by ASCII digits.
    /// </summary>
    public static bool IsValid(string text)
    {
        if (text.Length == 0 || !char.IsAsciiDigit(text[0]))
        {
            return false;
        }

        int index = 1;
        if (text[0] != '0')
        {
            while (index < text.Length && char.IsAsciiDigit(text[index]))
            {
                index++;
            }
        }

        if (index == text.Length)
        {
            return true;
        }

        if (text[index] == '#')
        {
            return index + 1 == text.Length;
        }

        if (text[index] != '/')
        {
            return false;
        }

        return JsonPointerFormat.IsValidReferenceTokens(text, index);
    }
}
