namespace JsonSchemaValidator;

/// <summary>
/// The <c>iri</c> format of JSON Schema Validation 2020-12 section 7.3.5:
/// a string that matches <c>IRI</c> from RFC 3987 section 2.2, so a scheme is required.
/// </summary>
internal static class IriFormat
{
    /// <summary>True when <paramref name="text"/> is an IRI as RFC 3987 section 2.2 defines it.</summary>
    public static bool IsValid(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: true, international: true);
    }
}
