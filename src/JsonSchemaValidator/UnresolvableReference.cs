namespace JsonSchemaValidator;

/// <summary>
/// A reference in an added schema that names no schema, from <see cref="Validator.GetUnresolvableReferences"/>.
/// </summary>
public sealed class UnresolvableReference
{
    internal UnresolvableReference(string reference, string absoluteKeywordLocation)
    {
        Reference = reference;
        ReferenceWithoutFragment = reference.Split('#', 2)[0];
        AbsoluteKeywordLocation = absoluteKeywordLocation;
    }

    /// <summary>
    /// The absolute URI that names no schema, as text. It is text because a schema may hold a URI
    /// that RFC 3986 allows and <see cref="Uri"/> refuses. It is the same text as
    /// <see cref="UnresolvableReferenceException.Reference"/>. Never <see langword="null"/>.
    /// </summary>
    public string Reference { get; }

    /// <summary>
    /// <see cref="Reference"/> without its fragment: the text before the first <c>#</c>, or all of it when it has none. It is the
    /// URI of the schema document to add. When only the fragment names nothing, it is the URI of a schema that was already added or
    /// is built in. Never <see langword="null"/>.
    /// </summary>
    public string ReferenceWithoutFragment { get; }

    /// <summary>
    /// The location of the <c>$schema</c> or the reference keyword that holds the reference, in the
    /// form <see cref="OutputUnit.AbsoluteKeywordLocation"/> uses. It is the same text as
    /// <see cref="UnresolvableReferenceException.AbsoluteKeywordLocation"/>. Never <see langword="null"/>.
    /// </summary>
    public string AbsoluteKeywordLocation { get; }
}
