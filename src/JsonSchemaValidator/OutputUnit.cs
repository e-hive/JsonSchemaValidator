using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// One output unit, as section 12.3 of the JSON Schema Core standard for 2020-12 defines it.
/// Only the library makes one.
/// </summary>
public sealed class OutputUnit
{
    /// <summary>Makes an error unit of Basic output: <see cref="Valid"/> is <see langword="false"/> and it has no nested results.</summary>
    internal OutputUnit(string keywordLocation, string absoluteKeywordLocation, string instanceLocation, string? error)
        : this(false, keywordLocation, absoluteKeywordLocation, instanceLocation, error, null, [], [])
    {
    }

    internal OutputUnit(
        bool valid,
        string keywordLocation,
        string absoluteKeywordLocation,
        string instanceLocation,
        string? error,
        JsonElement? annotation,
        IReadOnlyList<OutputUnit> errors,
        IReadOnlyList<OutputUnit> annotations)
    {
        Valid = valid;
        KeywordLocation = keywordLocation;
        AbsoluteKeywordLocation = absoluteKeywordLocation;
        InstanceLocation = instanceLocation;
        Error = error;
        Annotation = annotation;
        Errors = errors;
        Annotations = annotations;
    }

    /// <summary>
    /// The standard's <c>valid</c>: the result of the keyword or schema the unit stands for. The list a unit is in does not
    /// say whether it passed. In Verbose output a failed branch of an <c>anyOf</c> that passed is in
    /// <see cref="Annotations"/>, and a passing keyword under a failed schema is in <see cref="Errors"/>, so a program must
    /// read this property.
    /// </summary>
    public bool Valid { get; }

    /// <summary>
    /// A JSON Pointer to the keyword or schema the unit stands for, following the path evaluation took, as plain text
    /// that is not percent-encoded. Example: <c>/items/$ref/required</c>. When the unit stands for a schema, such as the
    /// boolean schema <c>false</c>, it is the location of that schema. For the schema a <c>$ref</c> or <c>$dynamicRef</c>
    /// names, it ends in <c>$ref</c> or <c>$dynamicRef</c>. Never <see langword="null"/>.
    /// </summary>
    public string KeywordLocation { get; }

    /// <summary>
    /// A full URI with a JSON Pointer fragment, percent-encoded as RFC 6901 section 6 says.
    /// Example: <c>https://example.com/polygon#/$defs/point/required</c>. When the unit stands for a schema, it is the
    /// schema's own location. Half of a surrogate pair has no UTF-8 form, so the fragment has U+FFFD in its place, and two
    /// names that differ only there give the same location. Never <see langword="null"/>.
    /// </summary>
    public string AbsoluteKeywordLocation { get; }

    /// <summary>
    /// A JSON Pointer to the place in the instance, as plain text. The empty string is the whole
    /// instance. Never <see langword="null"/>.
    /// </summary>
    public string InstanceLocation { get; }

    /// <summary>
    /// A message in English, never empty. It is set on every error unit of Basic output, and on every failed unit of
    /// Detailed and Verbose output that stands for a keyword or for the schema false. It is <see langword="null"/> on
    /// every other unit. The standard does not fix the wording, so a program must not depend on it.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// The standard's <c>annotation</c>: the value the keyword produced. Section 12.3.4 of the Core standard: "by default, it
    /// is the keyword's value". In Basic and Detailed output it is set only for an annotation that is retained. In Verbose
    /// output it is set for every annotation a keyword produced, also on a unit whose <see cref="Valid"/> is
    /// <see langword="false"/>. Under <c>propertyNames</c> it is never set. <see langword="null"/> means no annotation. A JSON
    /// <c>null</c> value is a present <see cref="JsonElement"/> whose <see cref="JsonElement.ValueKind"/> is
    /// <see cref="JsonValueKind.Null"/>. Its raw text is RFC 8259 JSON, with no comments and no trailing commas, also when the
    /// schema was parsed with them allowed. It does not depend on the instance's <see cref="JsonDocument"/>.
    /// The keyword that produced it is the last reference token of <see cref="KeywordLocation"/>.
    /// </summary>
    public JsonElement? Annotation { get; }

    /// <summary>
    /// The standard's <c>errors</c> on a unit: the nested results of section 12.3.5 of the Core standard, when this unit's
    /// <see cref="Valid"/> is <see langword="false"/>. Never <see langword="null"/>. Empty in Basic output, and empty when
    /// <see cref="Valid"/> is <see langword="true"/>.
    /// </summary>
    public IReadOnlyList<OutputUnit> Errors { get; }

    /// <summary>
    /// The standard's <c>annotations</c> on a unit: the nested results when this unit's <see cref="Valid"/> is
    /// <see langword="true"/>. Never <see langword="null"/>. Empty in Basic output, and empty when <see cref="Valid"/> is
    /// <see langword="false"/>.
    /// </summary>
    public IReadOnlyList<OutputUnit> Annotations { get; }
}
