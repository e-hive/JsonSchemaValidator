namespace JsonSchemaValidator;

/// <summary>
/// The <c>uri</c> format of JSON Schema Validation 2020-12 section 7.3.5:
/// a string that matches <c>URI</c> from RFC 3986 section 3, so a scheme is required.
/// </summary>
internal static class UriFormat
{
    /// <summary>True when <paramref name="text"/> is a URI as RFC 3986 section 3 defines it.</summary>
    public static bool IsValid(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: true, international: false);
    }
}
