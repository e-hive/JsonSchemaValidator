namespace JsonSchemaValidator;

/// <summary>
/// A broken schema that was added, from <see cref="Validator.GetInvalidSchemas"/>. Its members hold what those of the
/// <see cref="InvalidSchemaException"/> hold that <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/> throws for it.
/// </summary>
public sealed class InvalidSchema
{
    internal InvalidSchema(InvalidSchemaException exception)
    {
        RetrievalUri = exception.RetrievalUri;
        Message = exception.Message;
        Errors = exception.Errors;
    }

    /// <summary>
    /// The retrieval URI the broken schema document was added with. The same as
    /// <see cref="InvalidSchemaException.RetrievalUri"/>. Never <see langword="null"/>.
    /// </summary>
    public Uri RetrievalUri { get; }

    /// <summary>
    /// What is wrong with the schema, in English. The same text as the message of the exception. The exact text is not promised.
    /// Never <see langword="null"/>.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// When the schema is not valid against its meta-schema, the failures, with the schema as the instance. Empty for every
    /// other cause. The same as <see cref="InvalidSchemaException.Errors"/>. Never <see langword="null"/>.
    /// </summary>
    public IReadOnlyList<OutputUnit> Errors { get; }
}
