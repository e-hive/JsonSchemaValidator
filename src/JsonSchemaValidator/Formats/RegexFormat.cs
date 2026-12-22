namespace JsonSchemaValidator;

/// <summary>
/// Checks the "regex" format from JSON Schema Validation 2020-12 section 7.3.8.
/// A valid value is a regular expression in the ECMA-262 dialect.
/// JSON Schema Core 2020-12 section 6.4 recommends Unicode support, so the check uses the rules for the "u" flag.
/// </summary>
internal static class RegexFormat
{
    /// <summary>
    /// Returns true when the text matches the ECMA-262 Pattern grammar with the "u" flag and has no early error.
    /// </summary>
    public static bool IsValid(string text)
    {
        return EcmaScriptPatternParser.IsValidPattern(text);
    }
}
