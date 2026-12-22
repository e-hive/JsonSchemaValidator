namespace JsonSchemaValidator;

/// <summary>
/// The <c>uri-reference</c> format of JSON Schema Validation 2020-12 section 7.3.5:
/// a string that matches <c>URI-reference</c> from RFC 3986 section 4.1, so a URI or a relative reference.
/// </summary>
internal static class UriReferenceFormat
{
    /// <summary>True when <paramref name="text"/> is a URI reference as RFC 3986 section 4.1 defines it.</summary>
    public static bool IsValid(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: false, international: false);
    }
}
