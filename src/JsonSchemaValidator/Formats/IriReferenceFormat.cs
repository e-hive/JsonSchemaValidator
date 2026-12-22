namespace JsonSchemaValidator;

/// <summary>
/// The <c>iri-reference</c> format of JSON Schema Validation 2020-12 section 7.3.5:
/// a string that matches <c>IRI-reference</c> from RFC 3987 section 2.2, so an IRI or a relative reference.
/// </summary>
internal static class IriReferenceFormat
{
    /// <summary>True when <paramref name="text"/> is an IRI reference as RFC 3987 section 2.2 defines it.</summary>
    public static bool IsValid(string text)
    {
        return UriGrammar.IsValid(text, requireScheme: false, international: true);
    }
}
