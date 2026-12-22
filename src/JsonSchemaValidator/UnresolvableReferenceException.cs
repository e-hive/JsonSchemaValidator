namespace JsonSchemaValidator;

/// <summary>
/// A URI names a schema that was not given to the <see cref="Validator"/>.
/// </summary>
public sealed class UnresolvableReferenceException : Exception
{
    internal UnresolvableReferenceException(string reference, string? absoluteKeywordLocation, string message)
        : base(message)
    {
        Reference = reference;
        AbsoluteKeywordLocation = absoluteKeywordLocation;
    }

    /// <summary>
    /// The absolute URI that names no schema, as text. It is text because a schema may hold a URI
    /// that RFC 3986 allows and <see cref="Uri"/> refuses. Never <see langword="null"/>.
    /// </summary>
    public string Reference { get; }

    /// <summary>
    /// The location of the <c>$schema</c> or the reference keyword that holds the reference, in the
    /// form <see cref="OutputUnit.AbsoluteKeywordLocation"/> uses. It is <see langword="null"/> when
    /// the reference is the <c>schemaUri</c> argument of <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/> or <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement, OutputFormat)"/>, and only then.
    /// </summary>
    public string? AbsoluteKeywordLocation { get; }
}
