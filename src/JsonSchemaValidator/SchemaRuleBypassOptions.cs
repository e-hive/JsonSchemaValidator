namespace JsonSchemaValidator;

/// <summary>
/// The checks of the library's own that a program can switch off, one bit for each. By default the library refuses a schema that
/// breaks a rule of the standard. Each member lets one such schema through where its meaning is still clear.
/// No member switches off the check of a schema against its meta-schema, and no member changes a result for a schema that loads
/// with <see cref="None"/>. The members hold for every document added to the validator, a custom meta-schema included. When a
/// schema is refused and a member would let that value through, the message of the <see cref="InvalidSchemaException"/> names
/// the member.
/// </summary>
[Flags]
public enum SchemaRuleBypassOptions
{
    /// <summary>
    /// Every check is on. The default.
    /// </summary>
    None = 0,

    /// <summary>
    /// An identifier, <c>$id</c>, or <c>id</c> in draft-04 and draft-03, whose whole value is <c>#</c> and a JSON Pointer that starts
    /// with <c>/</c>, such as <c>"#/properties/blobs"</c>, is ignored. It names nothing, starts no schema resource and does not
    /// change the base URI. In 2020-12 and 2019-09 the dialect's own meta-schema refuses such a value too, so there this member has
    /// an effect only under a custom meta-schema that allows it.
    /// </summary>
    IdentifierWithPointerFragment = 1,

    /// <summary>
    /// A <c>$schema</c> at a place where the dialect does not allow one is ignored when its value names the dialect of the schema
    /// resource around it. One that names another dialect or a custom meta-schema is still refused.
    /// </summary>
    SchemaKeywordInSubschema = 2,

    /// <summary>
    /// In the value of <c>$ref</c> and <c>$dynamicRef</c>, each character after the first <c>#</c> that RFC 3986 does not allow in a
    /// fragment, such as <c>&lt;</c> or a space, is read as if it were percent-encoded as UTF-8. A <c>%</c> that is not followed by
    /// two hexadecimal digits is still refused, and so is such a character before the <c>#</c>. A <c>$recursiveRef</c> gains
    /// nothing, because the library accepts only the value <c>#</c> for it.
    /// </summary>
    ReferenceWithUnencodedCharacters = 4,

    /// <summary>
    /// A <c>$schema</c> URI, and a member name of the <c>$vocabulary</c> of a meta-schema, may be in a form that is not normalized by
    /// RFC 3986, such as <c>HTTP://json-schema.org/draft-07/schema#</c>. It names what its normalized form names. Without this member
    /// it is refused in every dialect whose text says that the URI must be normalized, which is every dialect but draft-03. An empty
    /// fragment at the end is part of a normalized URI.
    /// </summary>
    SchemaUriNotNormalized = 8,

    /// <summary>
    /// Every member together. Its number grows when a member is added in a later version of the library.
    /// </summary>
    All = IdentifierWithPointerFragment | SchemaKeywordInSubschema | ReferenceWithUnencodedCharacters | SchemaUriNotNormalized,
}
