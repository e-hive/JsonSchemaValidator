namespace JsonSchemaValidator;

/// <summary>
/// A schema that was given to a <see cref="Validator"/> is itself broken.
/// </summary>
public sealed class InvalidSchemaException : Exception
{
    internal InvalidSchemaException(Uri retrievalUri, string message, IReadOnlyList<OutputUnit> errors, Exception? innerException)
        : base(message, innerException)
    {
        RetrievalUri = retrievalUri;
        Errors = errors;
    }

    /// <summary>
    /// The retrieval URI the broken schema document was added with.
    /// </summary>
    public Uri RetrievalUri { get; }

    /// <summary>
    /// When the schema is not valid against its meta-schema, the failures, with the schema as the
    /// instance. Empty for every other cause.
    /// </summary>
    public IReadOnlyList<OutputUnit> Errors { get; }
}
