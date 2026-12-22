using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// The vocabularies the library has, across its dialects. Section 8.1.2 of the Core standard lets a meta-schema
/// list the vocabularies in effect with <c>$vocabulary</c>. The value for a schema resource is kept on <see cref="SchemaResource"/>.
/// Each dialect maps its own vocabulary URIs to these flags, in <see cref="DialectDescription.VocabulariesByUri"/>.
/// </summary>
[Flags]
internal enum Vocabularies
{
    None = 0,
    Core = 1,
    Applicator = 2,

    /// <summary>The Unevaluated vocabulary of 2020-12. 2019-09 has its two keywords in the Applicator vocabulary.</summary>
    Unevaluated = 4,
    Validation = 8,
    MetaData = 16,

    /// <summary>The Format-Annotation vocabulary of 2020-12.</summary>
    FormatAnnotation = 32,

    /// <summary>The Format-Assertion vocabulary of 2020-12.</summary>
    FormatAssertion = 64,
    Content = 128,

    /// <summary>The one Format vocabulary of 2019-09. Section 7.2 of the 2019-09 Validation standard.</summary>
    Format = 256,

    /// <summary>
    /// Set together with <see cref="Format"/> when the meta-schema lists the 2019-09 Format vocabulary with <c>true</c>. Section 7.2.2
    /// of the 2019-09 Validation standard: <c>format</c> then asserts unless the program configures it not to. It is not a vocabulary
    /// of its own.
    /// </summary>
    FormatDeclaredTrue = 512,
}

/// <summary>The URIs of the vocabularies of each dialect, and the vocabularies a meta-schema lists.</summary>
internal static class VocabularyUris
{
    public const string Draft202012MetaSchemaUri = "https://json-schema.org/draft/2020-12/schema";

    public const string Draft201909MetaSchemaUri = "https://json-schema.org/draft/2019-09/schema";

    public static readonly IReadOnlyDictionary<string, Vocabularies> Draft202012VocabulariesByUri = new Dictionary<string, Vocabularies>(StringComparer.Ordinal)
    {
        ["https://json-schema.org/draft/2020-12/vocab/core"] = Vocabularies.Core,
        ["https://json-schema.org/draft/2020-12/vocab/applicator"] = Vocabularies.Applicator,
        ["https://json-schema.org/draft/2020-12/vocab/unevaluated"] = Vocabularies.Unevaluated,
        ["https://json-schema.org/draft/2020-12/vocab/validation"] = Vocabularies.Validation,
        ["https://json-schema.org/draft/2020-12/vocab/meta-data"] = Vocabularies.MetaData,
        ["https://json-schema.org/draft/2020-12/vocab/format-annotation"] = Vocabularies.FormatAnnotation,
        ["https://json-schema.org/draft/2020-12/vocab/format-assertion"] = Vocabularies.FormatAssertion,
        ["https://json-schema.org/draft/2020-12/vocab/content"] = Vocabularies.Content,
    };

    /// <summary>
    /// The six vocabularies of 2019-09: section 8 and 9 of the 2019-09 Core standard, sections 6 to 9 of the 2019-09 Validation standard.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Vocabularies> Draft201909VocabulariesByUri = new Dictionary<string, Vocabularies>(StringComparer.Ordinal)
    {
        ["https://json-schema.org/draft/2019-09/vocab/core"] = Vocabularies.Core,
        ["https://json-schema.org/draft/2019-09/vocab/applicator"] = Vocabularies.Applicator,
        ["https://json-schema.org/draft/2019-09/vocab/validation"] = Vocabularies.Validation,
        ["https://json-schema.org/draft/2019-09/vocab/meta-data"] = Vocabularies.MetaData,
        ["https://json-schema.org/draft/2019-09/vocab/format"] = Vocabularies.Format,
        ["https://json-schema.org/draft/2019-09/vocab/content"] = Vocabularies.Content,
    };

    /// <summary>
    /// The vocabularies of a 2020-12 meta-schema that has no <c>$vocabulary</c>. Section 8.1.2.1 of the Core standard says a validator
    /// should assume every vocabulary of the Core and Validation standards. Format-Assertion is not among them, because
    /// section 7.2.3 of the Validation standard makes it optional. <see cref="ValidatorOptions.AssertFormat"/> decides there.
    /// </summary>
    public const Vocabularies Draft202012Default =
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Unevaluated | Vocabularies.Validation
        | Vocabularies.MetaData | Vocabularies.FormatAnnotation | Vocabularies.Content;

    /// <summary>
    /// The vocabularies of a 2019-09 meta-schema that has no <c>$vocabulary</c>. Section 8 of the 2019-09 Core standard requires Core,
    /// section 9 says Applicator should be assumed, and sections 6, 8 and 9 of the 2019-09 Validation standard say the same of
    /// Validation, Content and Meta-Data. Section 7.1 says Format should be assumed "as if its URI were present with a value of false".
    /// </summary>
    public const Vocabularies Draft201909Default =
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Validation
        | Vocabularies.MetaData | Vocabularies.Format | Vocabularies.Content;

    /// <summary>
    /// Reads the vocabularies a meta-schema lists in <c>$vocabulary</c>, to find identifiers. Section 8.1.2 of the Core standard.
    /// A vocabulary the dialect does not have is left out. A value of the wrong shape is skipped here.
    /// <see cref="CheckVocabularies"/> refuses it when a schema that uses the meta-schema is evaluated.
    /// </summary>
    /// <param name="metaSchema">The root of the meta-schema.</param>
    /// <param name="dialect">The dialect the meta-schema gives the schemas that use it. Its vocabulary URIs are the ones read.</param>
    public static Vocabularies ReadVocabularies(JsonElement metaSchema, DialectDescription dialect)
    {
        // A dialect with no vocabularies, such as draft-07, applies every keyword it has. A "$vocabulary" there is an unknown keyword.
        if (dialect.VocabularyKeyword is not string vocabularyKeyword
            || metaSchema.ValueKind != JsonValueKind.Object
            || !JsonText.TryGetProperty(metaSchema, vocabularyKeyword, out JsonElement vocabulary)
            || vocabulary.ValueKind != JsonValueKind.Object)
        {
            return dialect.DefaultVocabularies;
        }

        Vocabularies result = Vocabularies.None;
        foreach (JsonProperty property in vocabulary.EnumerateObject())
        {
            string uri = UriReference.Parse(JsonText.GetName(property)).Normalize().ToString();
            if (dialect.VocabulariesByUri.TryGetValue(uri, out Vocabularies known) && property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                result |= known;

                // Two names can normalise to the Format vocabulary URI. One with true is enough, so the order of the members does not decide.
                if (known == Vocabularies.Format && property.Value.ValueKind == JsonValueKind.True)
                {
                    result |= Vocabularies.FormatDeclaredTrue;
                }
            }
        }

        // Section 8 of the Core standard: the Core vocabulary is mandatory at all times.
        return result | Vocabularies.Core;
    }

    /// <summary>
    /// Checks the <c>$vocabulary</c> of a meta-schema that a schema names with <c>$schema</c>. Returns the problem, or
    /// <see langword="null"/> when there is none. Section 8.1.2 of the Core standard: the property names must be normalized URIs with a scheme;
    /// a vocabulary listed with <c>true</c> that the library does not have must make the library refuse the schema; and
    /// <c>$vocabulary</c> must not appear in subschemas. Section 8: the Core vocabulary must be listed with <c>true</c>.
    /// Section 8.1.2 also says <c>$vocabulary</c> is ignored in a document that is not processed as a meta-schema, so these rules
    /// are checked only for a meta-schema. The 2019-09 Core standard has the same rules, in sections 8 and 8.1.2.
    /// </summary>
    /// <param name="metaSchema">
    /// The schema resource of the meta-schema. Its subschemas are checked, and not those of schema resources embedded in it,
    /// which are checked when a <c>$schema</c> names them. Its dialect is the dialect it gives the schemas that use it, so the
    /// vocabulary URIs of that dialect are the ones the library has here.
    /// </param>
    /// <param name="schemaRuleBypassOptions">The checks that are switched off.</param>
    public static string? CheckVocabularies(SchemaResource metaSchema, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        // A dialect with no vocabularies has no "$vocabulary" keyword, so nothing here is checked.
        if (metaSchema.Dialect.VocabularyKeyword is not string vocabularyKeyword)
        {
            return null;
        }

        foreach (SchemaLocation location in metaSchema.Locations)
        {
            if (location.Pointer != metaSchema.RootPointer
                && location.Element.ValueKind == JsonValueKind.Object
                && JsonText.TryGetProperty(location.Element, vocabularyKeyword, out _))
            {
                return $"It has '$vocabulary' in the subschema at '{location.Pointer}'. Section 8.1.2 of the JSON Schema Core standard allows "
                    + "'$vocabulary' only in the root schema of a meta-schema.";
            }
        }

        JsonElement root = metaSchema.Root;
        if (root.ValueKind != JsonValueKind.Object || !JsonText.TryGetProperty(root, vocabularyKeyword, out JsonElement vocabulary))
        {
            return null;
        }

        if (vocabulary.ValueKind != JsonValueKind.Object)
        {
            return "Its '$vocabulary' is not a JSON object.";
        }

        DialectDescription dialect = metaSchema.Dialect;
        bool coreListedTrue = false;
        bool coreListedFalse = false;
        (string Name, string Uri)? notNormalized = null;
        foreach (JsonProperty property in vocabulary.EnumerateObject())
        {
            string name = JsonText.GetName(property);
            if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return $"Its '$vocabulary' gives '{name}' a value that is not a boolean.";
            }

            if (!UriReference.IsUri(name))
            {
                return $"Its '$vocabulary' lists '{name}', which is not a URI with a scheme. Section 8.1.2 of the JSON Schema Core standard "
                    + "requires each vocabulary to be named by one.";
            }

            bool required = property.Value.ValueKind == JsonValueKind.True;
            string uri = UriReference.Parse(name).Normalize().ToString();
            if (!string.Equals(name, uri, StringComparison.Ordinal) && (notNormalized is null || string.CompareOrdinal(name, notNormalized.Value.Name) < 0))
            {
                notNormalized = (name, uri);
            }

            if (!dialect.VocabulariesByUri.TryGetValue(uri, out Vocabularies known))
            {
                if (required)
                {
                    return $"It requires the vocabulary '{name}', which this library does not have in the {dialect.Name} dialect.";
                }

                continue;
            }

            // Two names can normalise to the Core vocabulary URI. It must be listed with true, and no such name may have false, so
            // the order of the members does not decide.
            if (known == Vocabularies.Core)
            {
                coreListedTrue |= required;
                coreListedFalse |= !required;
            }
        }

        if (!coreListedTrue || coreListedFalse)
        {
            return "Its '$vocabulary' does not list the Core vocabulary with the value true. Section 8 of the JSON Schema Core standard requires it.";
        }

        // This comes last, because no member of the option lets the problems above through. The first name in ordinal order is
        // reported, so the message does not depend on the order of the members.
        if (notNormalized is null || (schemaRuleBypassOptions & SchemaRuleBypassOptions.SchemaUriNotNormalized) != 0)
        {
            return null;
        }

        return $"Its '$vocabulary' lists '{notNormalized.Value.Name}', which is not a normalized URI. Its normalized form is '{notNormalized.Value.Uri}'. "
            + $"{SchemaRegistry.BypassAdvice(SchemaRuleBypassOptions.SchemaUriNotNormalized)}.";
    }
}
