using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonSchemaValidator;

/// <summary>How a keyword holds schemas: one schema, an array of schemas, an object whose member values are schemas, or either of the first two.</summary>
internal enum SubschemaShape
{
    Schema,
    ArrayOfSchemas,
    ObjectOfSchemas,

    /// <summary>
    /// One schema, or an array of schemas. Section 9.3.1.1 of the 2019-09 Core standard: "The value of "items" MUST be either a valid
    /// JSON Schema or an array of valid JSON Schemas."
    /// </summary>
    SchemaOrArrayOfSchemas,

    /// <summary>
    /// An object whose member values are schemas or arrays. A member whose value is an array is not a schema. Section 6.5.7 of the
    /// draft-07 Validation standard: "Each dependency value MUST be an array or a valid JSON Schema."
    /// </summary>
    ObjectOfSchemasOrArrays,

    /// <summary>
    /// An object whose member values are schemas, arrays or strings. Only a member whose value is an object is a schema. Section 5.8
    /// of the draft-03 standard: "If the dependency value is a string, then the instance object MUST have a property with the same
    /// name as the dependency value."
    /// </summary>
    ObjectOfSchemasArraysOrStrings,

    /// <summary>
    /// A type name, or an array whose items are type names or schemas. Only an item that is an object is a schema. Section 5.1 of
    /// the draft-03 standard: "Each item in the array MUST be a simple type definition or a schema."
    /// </summary>
    TypeNameOrArrayOfTypeNamesAndSchemas,
}

/// <summary>
/// One keyword whose value holds schemas, with the facts the registry and the compiler both need about it.
/// </summary>
/// <param name="Name">The keyword.</param>
/// <param name="Vocabulary">The vocabulary that defines it. The keyword holds schemas only when that vocabulary is in effect.</param>
/// <param name="Shape">How its value holds schemas.</param>
/// <param name="IsApplied">Whether evaluation applies its schemas. <c>$defs</c> and <c>contentSchema</c> hold schemas that are not applied.</param>
/// <param name="AppliedOnlyWith">
/// A keyword that must be in the same schema object for this one to be applied, or <see langword="null"/>.
/// Section 10.2.2 of the Core standard: <c>then</c> and <c>else</c> are not applied when <c>if</c> is not there.
/// </param>
/// <param name="AlwaysAppliesInPlace">
/// Whether evaluation always applies its schemas to the same place in the instance. A cycle of these and <c>$ref</c> never ends.
/// Section 9.4.1 of the Core standard.
/// </param>
/// <param name="OnlyUnderDialectMetaSchema">
/// Whether the keyword holds schemas only in a schema resource whose meta-schema is the dialect's own meta-schema.
/// Appendix A of the Validation standard: <c>definitions</c> behaves as <c>$defs</c> when the default meta-schema is used. The library
/// gives <c>dependencies</c> the same condition in 2020-12 and 2019-09. Under any other meta-schema the keyword is an unknown keyword.
/// </param>
/// <param name="AppliedOnlyWithArray">
/// Whether the keyword named by <paramref name="AppliedOnlyWith"/> must also hold an array for this one to be applied.
/// Section 9.3.1.2 of the 2019-09 Core standard: "if "items" is absent or its annotation result is the boolean true,
/// "additionalItems" MUST be ignored", and <c>items</c> gives <c>true</c> when it is one schema.
/// </param>
/// <param name="AcceptsBoolean">
/// Whether the value may be a JSON boolean in a dialect that has no boolean schemas. It then behaves as the boolean schema of the
/// same value. Section 5.4.4.1 of the draft-04 Validation standard: "The value of "additionalProperties" MUST be a boolean or an object."
/// </param>
internal sealed record SubschemaKeyword(
    string Name,
    Vocabularies Vocabulary,
    SubschemaShape Shape,
    bool IsApplied,
    string? AppliedOnlyWith,
    bool AlwaysAppliesInPlace,
    bool OnlyUnderDialectMetaSchema,
    bool AppliedOnlyWithArray = false,
    bool AcceptsBoolean = false);

/// <summary>
/// The facts about one dialect that decide where its schemas, identifiers and references are: which keywords hold schemas,
/// which of those are applied, which keywords are identifiers and which are references. <see cref="SchemaRegistry"/> and
/// <see cref="SchemaCompiler"/> both read them from here, so that the two cannot disagree about where a schema is or whether it is applied.
/// The few rules of evaluation that differ between dialects are here as well, so that one code path serves every dialect.
/// </summary>
internal sealed class DialectDescription
{
    /// <summary>The 2020-12 dialect: sections 8 to 11 of the Core standard and sections 6 to 8 of the Validation standard.</summary>
    public static readonly DialectDescription Draft202012 = new(
        Dialect.Draft202012,
        name: "2020-12",
        VocabularyUris.Draft202012MetaSchemaUri,
        VocabularyUris.Draft202012VocabulariesByUri,
        VocabularyUris.Draft202012Default,
        [
            // The order is the order in which the registry finds schema locations, which is the order the compiler reads them.
            // Section 8.2.4 of the Core standard: $defs is in the Core vocabulary, which is always in effect. Its schemas are not applied.
            new("$defs", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: true),

            // Section 10 of the Core standard: the Applicator vocabulary.
            new("prefixItems", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("allOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("anyOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("oneOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("items", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("contains", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("propertyNames", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("if", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("then", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("else", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("not", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("dependentSchemas", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // dependencies is the keyword of draft-07 that dependentRequired and dependentSchemas replace. The 2020-12 meta-schema still
            // describes it, so under that meta-schema it works as in section 6.5.7 of the draft-07 Validation standard. Under any other
            // meta-schema it is an unknown keyword. The 2020-12 standard does not ask for this. It is the library's own choice.
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasOrArrays, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: true),

            // Section 11 of the Core standard: the Unevaluated vocabulary.
            new("unevaluatedItems", Vocabularies.Unevaluated, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("unevaluatedProperties", Vocabularies.Unevaluated, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Section 8.5 of the Validation standard: contentSchema is an annotation. Its schema is not applied.
            new("contentSchema", Vocabularies.Content, SubschemaShape.Schema, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // Section 8.2.2 of the Core standard: $anchor and $dynamicAnchor make plain-name fragments.
        anchorKeywords: ["$anchor", "$dynamicAnchor"],
        dynamicAnchorKeyword: "$dynamicAnchor",
        recursiveAnchorKeyword: null,
        // Section 8.2.3 of the Core standard.
        referenceKeywords: ["$ref", "$dynamicRef"],
        dynamicReferenceKeyword: "$dynamicRef",
        recursiveReferenceKeyword: null,
        // Section 8.2.2 of the Core standard: a letter or "_", then letters, digits, "-", "_" and ".".
        // "\z" ends the match at the end of the text. "$" would also match before a final line feed.
        anchorPattern: new Regex(@"^[A-Za-z_][-A-Za-z0-9._]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter or '_' and holds only letters, digits, '-', '_' and '.'",
        // Sections 10.3.1.1 and 10.3.1.2 of the Core standard: prefixItems applies by position, and items to the items after those.
        positionalItemsKeyword: "prefixItems",
        additionalItemsKeyword: "items",
        // Section 10.3.1.3 of the Core standard: the annotation of contains is the indexes of the items that matched,
        // and section 11.2 makes unevaluatedItems skip them.
        containsEvaluatesItems: true,
        // Section 7.2 of the Validation standard.
        formatAnnotationVocabulary: Vocabularies.FormatAnnotation,
        formatAssertionVocabulary: Vocabularies.FormatAssertion,
        // Section 7.3 of the Validation standard.
        formatNames:
        [
            "date-time", "date", "time", "duration", "email", "idn-email", "hostname", "idn-hostname", "ipv4", "ipv6",
            "uri", "uri-reference", "iri", "iri-reference", "uuid", "uri-template", "json-pointer", "relative-json-pointer", "regex",
        ],
        // Section 8 of the Core standard, its vocabularies in sections 8 to 11, the Validation standard's sections 6 to 9, and
        // definitions from Appendix A of the Validation standard. dependencies is here because the 2020-12 meta-schema describes it.
        keywords:
        [
            "$id", "$schema", "$vocabulary", "$anchor", "$dynamicAnchor", "$ref", "$dynamicRef", "$defs", "$comment",
            "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "dependentSchemas", "prefixItems", "items", "contains",
            "properties", "patternProperties", "additionalProperties", "propertyNames",
            "unevaluatedItems", "unevaluatedProperties",
            "type", "enum", "const", "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength",
            "pattern", "maxItems", "minItems", "uniqueItems", "maxContains", "minContains", "maxProperties", "minProperties", "required",
            "dependentRequired",
            "format",
            "contentEncoding", "contentMediaType", "contentSchema",
            "title", "description", "default", "deprecated", "readOnly", "writeOnly", "examples",
            "definitions", "dependencies",
        ],
        identifierKeyword: "$id",
        vocabularyKeyword: "$vocabulary",
        // Section 8.2.1 of the Core standard: "$id" MUST NOT contain a non-empty fragment.
        plainNameFragmentInIdentifier: false,
        // Section 8.2.3.1 of the Core standard: other keywords can appear alongside of "$ref".
        referenceIgnoresOtherKeywords: false,
        // Sections 8 to 11 of the Core standard and sections 6 to 9 of the Validation standard, which name the vocabulary of each
        // keyword. definitions and dependencies are not here, because no vocabulary names them. Their rows above say that they are
        // in effect only under the 2020-12 meta-schema.
        vocabulariesByKeyword: KeywordsByVocabulary(
            (Vocabularies.Core, ["$id", "$schema", "$vocabulary", "$anchor", "$dynamicAnchor", "$ref", "$dynamicRef", "$defs", "$comment"]),
            (Vocabularies.Applicator,
            [
                "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "dependentSchemas", "prefixItems", "items", "contains",
                "properties", "patternProperties", "additionalProperties", "propertyNames",
            ]),
            (Vocabularies.Unevaluated, ["unevaluatedItems", "unevaluatedProperties"]),
            (Vocabularies.Validation, ValidationVocabularyKeywords),
            (Vocabularies.FormatAnnotation | Vocabularies.FormatAssertion, ["format"]),
            (Vocabularies.Content, ["contentEncoding", "contentMediaType", "contentSchema"]),
            (Vocabularies.MetaData, ["title", "description", "default", "deprecated", "readOnly", "writeOnly", "examples"])),
        // Section 10.3 and 11 of the Core standard give the applicators annotations.
        applicatorsProduceAnnotations: true,
        // Section 4.3.1 of the Core standard: "Unknown keywords SHOULD be treated as annotations, where the value of the keyword
        // is the value of the annotation."
        unknownKeywordsAreAnnotations: true,
        normalizedMetaSchemaUriSection: "8.1.1");

    /// <summary>
    /// The 2019-09 dialect: sections 8 and 9 of the 2019-09 Core standard (draft-handrews-json-schema-02) and sections 6 to 9 of the
    /// 2019-09 Validation standard (draft-handrews-json-schema-validation-02).
    /// </summary>
    public static readonly DialectDescription Draft201909 = new(
        Dialect.Draft201909,
        name: "2019-09",
        VocabularyUris.Draft201909MetaSchemaUri,
        VocabularyUris.Draft201909VocabulariesByUri,
        VocabularyUris.Draft201909Default,
        [
            // The same order as 2020-12, keyword for keyword where the keyword exists in both.
            // Section 8.2.5 of the 2019-09 Core standard: $defs is in the Core vocabulary. Its schemas are not applied.
            // Appendix A of the 2019-09 Validation standard: definitions behaves as $defs under the default meta-schema.
            new("$defs", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: true),

            // Section 9 of the 2019-09 Core standard: the Applicator vocabulary. It has no prefixItems.
            new("allOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("anyOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("oneOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // Section 9.3.1.1: items is one schema or an array of schemas. Section 9.3.1.2: additionalItems applies only when items is an array.
            new("items", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "items", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AppliedOnlyWithArray: true),
            new("contains", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("propertyNames", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Section 9.2.2 of the 2019-09 Core standard: then and else have no effect when if is absent.
            new("if", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("then", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("else", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("not", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("dependentSchemas", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // The 2019-09 meta-schema also still describes dependencies, so the rule is the same as in 2020-12.
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasOrArrays, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: true),

            // Sections 9.3.1.3 and 9.3.2.4 of the 2019-09 Core standard: the unevaluated keywords are in the Applicator vocabulary.
            new("unevaluatedItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("unevaluatedProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Section 8.5 of the 2019-09 Validation standard: contentSchema is an annotation. Its schema is not applied.
            new("contentSchema", Vocabularies.Content, SubschemaShape.Schema, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // Section 8.2.3 of the 2019-09 Core standard: only $anchor makes plain-name fragments. $recursiveAnchor makes none.
        anchorKeywords: ["$anchor"],
        dynamicAnchorKeyword: null,
        recursiveAnchorKeyword: "$recursiveAnchor",
        // Section 8.2.4 of the 2019-09 Core standard.
        referenceKeywords: ["$ref", "$recursiveRef"],
        dynamicReferenceKeyword: null,
        recursiveReferenceKeyword: "$recursiveRef",
        // Section 8.2.3 of the 2019-09 Core standard: "MUST start with a letter ([A-Za-z]), followed by any number of letters,
        // digits ([0-9]), hyphens ("-"), underscores ("_"), colons (":"), or periods (".")".
        anchorPattern: new Regex(@"^[A-Za-z][-A-Za-z0-9_:.]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter and holds only letters, digits, '-', '_', ':' and '.'",
        // Sections 9.3.1.1 and 9.3.1.2 of the 2019-09 Core standard: an array in items applies by position,
        // and additionalItems to the items after those.
        positionalItemsKeyword: "items",
        additionalItemsKeyword: "additionalItems",
        // Section 9.3.1.3 of the 2019-09 Core standard names the annotations of items, additionalItems and unevaluatedItems
        // as the ones unevaluatedItems looks at. Section 9.3.1.4 gives contains no annotation.
        containsEvaluatesItems: false,
        // Section 7.2 of the 2019-09 Validation standard: one Format vocabulary. Format asserts when the program asks for it,
        // and when the program does not set AssertFormat and the meta-schema lists the vocabulary with true.
        formatAnnotationVocabulary: Vocabularies.Format,
        formatAssertionVocabulary: Vocabularies.None,
        // Section 7.3 of the 2019-09 Validation standard: the same 19 names as 2020-12.
        formatNames:
        [
            "date-time", "date", "time", "duration", "email", "idn-email", "hostname", "idn-hostname", "ipv4", "ipv6",
            "uri", "uri-reference", "iri", "iri-reference", "uuid", "uri-template", "json-pointer", "relative-json-pointer", "regex",
        ],
        // Section 8 of the 2019-09 Core standard and its Applicator vocabulary in section 9, the 2019-09 Validation standard's
        // sections 6 to 9, and definitions from its Appendix A. dependencies is here because the 2019-09 meta-schema describes it.
        keywords:
        [
            "$schema", "$vocabulary", "$id", "$anchor", "$recursiveAnchor", "$ref", "$recursiveRef", "$defs", "$comment",
            "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "dependentSchemas", "items", "additionalItems", "unevaluatedItems",
            "contains", "properties", "patternProperties", "additionalProperties", "unevaluatedProperties", "propertyNames",
            "type", "enum", "const", "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength",
            "pattern", "maxItems", "minItems", "uniqueItems", "maxContains", "minContains", "maxProperties", "minProperties", "required",
            "dependentRequired",
            "format",
            "contentEncoding", "contentMediaType", "contentSchema",
            "title", "description", "default", "deprecated", "readOnly", "writeOnly", "examples",
            "definitions", "dependencies",
        ],
        identifierKeyword: "$id",
        vocabularyKeyword: "$vocabulary",
        // Section 8.2.2 of the 2019-09 Core standard: "$id" MUST NOT contain a non-empty fragment.
        plainNameFragmentInIdentifier: false,
        // Section 8.2.4.1 of the 2019-09 Core standard: other keywords can appear alongside of "$ref".
        referenceIgnoresOtherKeywords: false,
        // Sections 8 and 9 of the 2019-09 Core standard and sections 6 to 9 of the 2019-09 Validation standard. definitions and
        // dependencies are not here, for the same reason as in 2020-12.
        vocabulariesByKeyword: KeywordsByVocabulary(
            (Vocabularies.Core, ["$schema", "$vocabulary", "$id", "$anchor", "$recursiveAnchor", "$ref", "$recursiveRef", "$defs", "$comment"]),
            (Vocabularies.Applicator,
            [
                "allOf", "anyOf", "oneOf", "not", "if", "then", "else", "dependentSchemas", "items", "additionalItems", "unevaluatedItems",
                "contains", "properties", "patternProperties", "additionalProperties", "unevaluatedProperties", "propertyNames",
            ]),
            (Vocabularies.Validation, ValidationVocabularyKeywords),
            (Vocabularies.Format, ["format"]),
            (Vocabularies.Content, ["contentEncoding", "contentMediaType", "contentSchema"]),
            (Vocabularies.MetaData, ["title", "description", "default", "deprecated", "readOnly", "writeOnly", "examples"])),
        // Section 9.3 of the 2019-09 Core standard gives the applicators annotations, except contains, section 9.3.1.4.
        applicatorsProduceAnnotations: true,
        normalizedMetaSchemaUriSection: "8.1.1");

    /// <summary>
    /// The draft-07 dialect: draft-handrews-json-schema-01 ("Core" below) and draft-handrews-json-schema-validation-01 ("Validation").
    /// It has no vocabularies. Every keyword of the two documents applies, and any other property is unknown and ignored. Core 4.3.1:
    /// "Unknown keywords SHOULD be ignored."
    /// </summary>
    public static readonly DialectDescription Draft07 = new(
        Dialect.Draft07,
        name: "draft-07",
        "http://json-schema.org/draft-07/schema",
        new Dictionary<string, Vocabularies>(StringComparer.Ordinal),
        // The library's flags for the draft-07 keywords. There is no Unevaluated keyword and no Format-Assertion vocabulary.
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Validation | Vocabularies.MetaData | Vocabularies.FormatAnnotation | Vocabularies.Content,
        [
            // Validation 9: "Each member value of this object MUST be a valid JSON Schema." Its schemas are not applied.
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 6.7.
            new("allOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("anyOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("oneOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // Validation 6.4.1: items is one schema or an array of schemas. Validation 6.4.2: "If "items" is an array of schemas,
            // validation succeeds if every instance element at a position greater than the size of "items" validates against
            // "additionalItems". Otherwise, "additionalItems" MUST be ignored".
            new("items", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "items", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AppliedOnlyWithArray: true),
            new("contains", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("propertyNames", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 6.6: "when "if" is not present, both "then" and "else" MUST be entirely ignored."
            new("if", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("then", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("else", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "if", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("not", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 6.5.7: a member of dependencies is an array of names or a schema. A schema applies only when the instance has
            // the property, so it is not always applied in place.
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasOrArrays, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // Core 8.2.3: plain names come from the fragment of "$id". No keyword of its own makes one.
        anchorKeywords: [],
        dynamicAnchorKeyword: null,
        recursiveAnchorKeyword: null,
        // Core 8.3.
        referenceKeywords: ["$ref"],
        dynamicReferenceKeyword: null,
        recursiveReferenceKeyword: null,
        // Core 8.2.3: "This value MUST begin with the number sign that specifies a fragment ("#"), then a letter ([A-Za-z]), followed by
        // any number of letters, digits ([0-9]), hyphens ("-"), underscores ("_"), colons (":"), or periods (".")."
        anchorPattern: new Regex(@"^[A-Za-z][-A-Za-z0-9_:.]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter and holds only letters, digits, '-', '_', ':' and '.'",
        // Validation 6.4.1 and 6.4.2, the same as 2019-09.
        positionalItemsKeyword: "items",
        additionalItemsKeyword: "additionalItems",
        // There is no unevaluatedItems, so nothing reads what contains evaluated.
        containsEvaluatesItems: false,
        // Validation 7.2: "Implementations MAY support the "format" keyword as a validation assertion. Should they choose to do so:
        // ... they SHOULD offer an option to disable validation for this keyword." AssertFormat is that option.
        formatAnnotationVocabulary: Vocabularies.FormatAnnotation,
        formatAssertionVocabulary: Vocabularies.None,
        // Validation 7.3.1 to 7.3.8.
        formatNames:
        [
            "date-time", "date", "time", "email", "idn-email", "hostname", "idn-hostname", "ipv4", "ipv6",
            "uri", "uri-reference", "iri", "iri-reference", "uri-template", "json-pointer", "relative-json-pointer", "regex",
        ],
        // Core 7, 8.2, 8.3 and 9, and Validation 6 to 10.
        keywords:
        [
            "$schema", "$id", "$ref", "$comment",
            "type", "enum", "const", "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength",
            "pattern", "items", "additionalItems", "maxItems", "minItems", "uniqueItems", "contains", "maxProperties", "minProperties",
            "required", "properties", "patternProperties", "additionalProperties", "dependencies", "propertyNames",
            "if", "then", "else", "allOf", "anyOf", "oneOf", "not",
            "format",
            "contentEncoding", "contentMediaType",
            "definitions",
            "title", "description", "default", "readOnly", "writeOnly", "examples",
        ],
        identifierKeyword: "$id",
        vocabularyKeyword: null,
        // Core 8.2.3: an "$id" that is only a plain-name fragment is a location-independent identifier.
        plainNameFragmentInIdentifier: true,
        // Core 8.3: "All other properties in a "$ref" object MUST be ignored."
        referenceIgnoresOtherKeywords: true,
        // Core 7: "The "$schema" keyword SHOULD be used in a root schema. It MUST NOT appear in subschemas."
        metaSchemaKeywordOnlyAtDocumentRoot: true,
        normalizedMetaSchemaUriSection: "7");

    /// <summary>
    /// The draft-06 dialect: draft-wright-json-schema-01 ("Core" below) and draft-wright-json-schema-validation-01 ("Validation").
    /// It is draft-07 without if, then, else, $comment, readOnly, writeOnly, contentMediaType and contentEncoding, and with fewer formats.
    /// Core 4.4 and 6.4: unknown keywords are ignored.
    /// </summary>
    public static readonly DialectDescription Draft06 = new(
        Dialect.Draft06,
        name: "draft-06",
        "http://json-schema.org/draft-06/schema",
        new Dictionary<string, Vocabularies>(StringComparer.Ordinal),
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Validation | Vocabularies.MetaData | Vocabularies.FormatAnnotation,
        [
            // Validation 7.1: "Each member value of this object MUST be a valid JSON Schema." Its schemas are not applied.
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 6.26 to 6.28.
            new("allOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("anyOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("oneOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // Validation 6.9 and 6.10, the same words as draft-07.
            new("items", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "items", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AppliedOnlyWithArray: true),
            new("contains", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("propertyNames", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("not", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 6.21, the same words as draft-07.
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasOrArrays, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // Core 9.2: plain names come from the fragment of "$id".
        anchorKeywords: [],
        dynamicAnchorKeyword: null,
        recursiveAnchorKeyword: null,
        // Core 8.
        referenceKeywords: ["$ref"],
        dynamicReferenceKeyword: null,
        recursiveReferenceKeyword: null,
        // Core 9.2: "The fragment identifier MUST begin with a letter ([A-Za-z]), followed by any number of letters, digits ([0-9]),
        // hyphens ("-"), underscores ("_"), colons (":"), or periods (".")."
        anchorPattern: new Regex(@"^[A-Za-z][-A-Za-z0-9_:.]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter and holds only letters, digits, '-', '_', ':' and '.'",
        positionalItemsKeyword: "items",
        additionalItemsKeyword: "additionalItems",
        containsEvaluatesItems: false,
        // Validation 8.2: "Implementations MAY support the "format" keyword. Should they choose to do so: ... they SHOULD offer an
        // option to disable validation for this keyword." AssertFormat is that option.
        formatAnnotationVocabulary: Vocabularies.FormatAnnotation,
        formatAssertionVocabulary: Vocabularies.None,
        // Validation 8.3.1 to 8.3.9.
        formatNames: ["date-time", "email", "hostname", "ipv4", "ipv6", "uri", "uri-reference", "uri-template", "json-pointer"],
        // Core 7, 8 and 9.2, and Validation 6 to 8.
        keywords:
        [
            "$schema", "$id", "$ref",
            "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength", "pattern",
            "items", "additionalItems", "maxItems", "minItems", "uniqueItems", "contains", "maxProperties", "minProperties", "required",
            "properties", "patternProperties", "additionalProperties", "dependencies", "propertyNames", "enum", "const", "type",
            "allOf", "anyOf", "oneOf", "not",
            "definitions", "title", "description", "default", "examples",
            "format",
        ],
        identifierKeyword: "$id",
        vocabularyKeyword: null,
        // Core 9.2: "subschemas can use "$id" to give themselves a document-local identifier. This is done by setting "$id" to a URI
        // reference consisting only of a fragment."
        plainNameFragmentInIdentifier: true,
        // Core 8: "All other properties in a "$ref" object MUST be ignored."
        referenceIgnoresOtherKeywords: true,
        // Core 7: "The "$schema" keyword SHOULD be used in a root schema. It MUST NOT appear in subschemas."
        metaSchemaKeywordOnlyAtDocumentRoot: true,
        normalizedMetaSchemaUriSection: "7");

    /// <summary>
    /// The draft-04 dialect: draft-zyp-json-schema-04 ("Core" below), draft-fge-json-schema-validation-00 ("Validation") and the JSON
    /// Reference draft it cites, draft-pbryan-zyp-json-ref-03. A schema is a JSON object. Core 5.6: "Implementations SHOULD ignore
    /// keywords they do not support."
    /// </summary>
    public static readonly DialectDescription Draft04 = new(
        Dialect.Draft04,
        name: "draft-04",
        "http://json-schema.org/draft-04/schema",
        new Dictionary<string, Vocabularies>(StringComparer.Ordinal),
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Validation | Vocabularies.MetaData | Vocabularies.FormatAnnotation,
        [
            // Validation 5.5.7: "Each member value of this object MUST be a valid JSON Schema." "This keyword plays no role in validation per se."
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 5.5.3 to 5.5.5.
            new("allOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("anyOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("oneOf", Vocabularies.Applicator, SubschemaShape.ArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // Validation 5.3.1.1: "The value of "additionalItems" MUST be either a boolean or an object." "The value of "items" MUST be
            // either an object or an array." 5.3.1.2: "if "items" is not present, or its value is an object, validation of the instance
            // always succeeds, regardless of the value of "additionalItems"".
            new("items", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "items", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AppliedOnlyWithArray: true, AcceptsBoolean: true),

            // Validation 5.4.4.1: "The value of "additionalProperties" MUST be a boolean or an object."
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AcceptsBoolean: true),
            new("not", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // Validation 5.4.5.1: "Each value of this object MUST be either an object or an array. If the value is an object, it MUST be a
            // valid JSON Schema."
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasOrArrays, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // Core 7.2.2: an "id" such as "#foo" names its schema with a plain-name fragment in the resolution scope around it.
        anchorKeywords: [],
        dynamicAnchorKeyword: null,
        recursiveAnchorKeyword: null,
        // Core 7.1: "JSON Schema uses JSON Reference [json-reference] as a mechanism for schema addressing."
        referenceKeywords: ["$ref"],
        dynamicReferenceKeyword: null,
        recursiveReferenceKeyword: null,
        // Core 7.2 gives no syntax for a plain name. The library uses the one draft-06 later wrote down: "The fragment identifier MUST
        // begin with a letter ([A-Za-z]), followed by any number of letters, digits ([0-9]), hyphens ("-"), underscores ("_"), colons
        // (":"), or periods (".")."
        anchorPattern: new Regex(@"^[A-Za-z][-A-Za-z0-9_:.]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter and holds only letters, digits, '-', '_', ':' and '.'",
        positionalItemsKeyword: "items",
        additionalItemsKeyword: "additionalItems",
        containsEvaluatesItems: false,
        // Validation 7.2: "they SHOULD offer an option to disable validation for this keyword." AssertFormat is that option.
        formatAnnotationVocabulary: Vocabularies.FormatAnnotation,
        formatAssertionVocabulary: Vocabularies.None,
        // Validation 7.3.1 to 7.3.6.
        formatNames: ["date-time", "email", "hostname", "ipv4", "ipv6", "uri"],
        // Core 6 and 7, and Validation 5 to 7.
        keywords:
        [
            "$schema", "id", "$ref",
            "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength", "pattern",
            "additionalItems", "items", "maxItems", "minItems", "uniqueItems",
            "maxProperties", "minProperties", "required", "additionalProperties", "properties", "patternProperties", "dependencies",
            "enum", "type", "allOf", "anyOf", "oneOf", "not", "definitions",
            "title", "description", "default",
            "format",
        ],
        identifierKeyword: "id",
        vocabularyKeyword: null,
        // Core 7.2.2: "#/schema1" with "id": "#foo" has the resolution scope "http://x.y.z/rootschema.json#foo".
        plainNameFragmentInIdentifier: true,
        // JSON Reference 3: "Any members other than "$ref" in a JSON Reference object SHALL be ignored."
        referenceIgnoresOtherKeywords: true,
        // Core 6.1: "This keyword MUST be located at the root of a JSON Schema." Core 3.4 calls the schema at the top of a document
        // the root schema, and the schemas nested in it subschemas.
        metaSchemaKeywordOnlyAtDocumentRoot: true,
        // Core 3.2: "A JSON Schema is a JSON document, and that document MUST be an object."
        booleanSchemas: false,
        // Core 7.2.2: "#/schema2/alsonested" with "id": "t/inner.json#a" has the resolution scope "http://x.y.z/t/inner.json#a".
        plainNameFragmentAfterPathInIdentifier: true,
        // Validation 5.1.2.1: "The value of "exclusiveMaximum" MUST be a boolean." 5.1.3.1 says the same of "exclusiveMinimum".
        exclusiveLimitsAreBooleans: true,
        // Core 3.5: "integer  A JSON number without a fraction or exponent part."
        integerIsWrittenWithoutFractionOrExponent: true,
        normalizedMetaSchemaUriSection: "6.1");

    /// <summary>
    /// The draft-03 dialect: draft-zyp-json-schema-03 ("the standard" below), one document for the core and validation. Its section 5
    /// lists the schema attributes. It says nothing of unknown attributes, and the library ignores them as the later drafts say.
    /// </summary>
    public static readonly DialectDescription Draft03 = new(
        Dialect.Draft03,
        name: "draft-03",
        "http://json-schema.org/draft-03/schema",
        new Dictionary<string, Vocabularies>(StringComparer.Ordinal),
        Vocabularies.Core | Vocabularies.Applicator | Vocabularies.Validation | Vocabularies.MetaData | Vocabularies.FormatAnnotation,
        [
            // The standard has no definitions. The official tests put schemas with "id" in it and expect them to be found, so it
            // holds schemas here as in draft-04. Its schemas are not applied.
            new("definitions", Vocabularies.Core, SubschemaShape.ObjectOfSchemas, IsApplied: false, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // 5.1: "The instance value is valid if it is of the same type as one of the simple type definitions, or valid by one of the
            // schemas, in the array." 5.25: disallow "takes the same values as the "type" attribute". Every schema is evaluated.
            new("type", Vocabularies.Validation, SubschemaShape.TypeNameOrArrayOfTypeNamesAndSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),
            new("disallow", Vocabularies.Validation, SubschemaShape.TypeNameOrArrayOfTypeNamesAndSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // 5.26: "This MAY also be an array, in which case, the instance MUST be valid for all the schemas in the array."
            new("extends", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: true, OnlyUnderDialectMetaSchema: false),

            // 5.5: items "MUST be a schema or an array of schemas." 5.6: additionalItems applies "when tuple definitions of the items is
            // provided", with "the same rules as "additionalProperties"", which 5.4 makes "a schema or a boolean".
            new("items", Vocabularies.Applicator, SubschemaShape.SchemaOrArrayOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("additionalItems", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: "items", AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AppliedOnlyWithArray: true, AcceptsBoolean: true),
            new("additionalProperties", Vocabularies.Applicator, SubschemaShape.Schema, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false, AcceptsBoolean: true),
            new("properties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
            new("patternProperties", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemas, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),

            // 5.8: a dependency value is a string, an array of strings, or a schema.
            new("dependencies", Vocabularies.Applicator, SubschemaShape.ObjectOfSchemasArraysOrStrings, IsApplied: true, AppliedOnlyWith: null, AlwaysAppliesInPlace: false, OnlyUnderDialectMetaSchema: false),
        ],
        // 5.27 makes "id" the URI of its schema. The official tests use "id": "#foo" as in draft-04.
        anchorKeywords: [],
        dynamicAnchorKeyword: null,
        recursiveAnchorKeyword: null,
        // 5.28: "When a validator encounters this attribute, it SHOULD replace the current schema with the schema referenced by the
        // value's URI".
        referenceKeywords: ["$ref"],
        dynamicReferenceKeyword: null,
        recursiveReferenceKeyword: null,
        // The standard gives no syntax for a plain name. The same rule as draft-04.
        anchorPattern: new Regex(@"^[A-Za-z][-A-Za-z0-9_:.]*\z", RegexOptions.CultureInvariant),
        anchorRule: "a name that starts with a letter and holds only letters, digits, '-', '_', ':' and '.'",
        positionalItemsKeyword: "items",
        additionalItemsKeyword: "additionalItems",
        containsEvaluatesItems: false,
        // 5.23: "Validators MAY (but are not required to) validate that the instance values conform to a format." AssertFormat decides.
        formatAnnotationVocabulary: Vocabularies.FormatAnnotation,
        formatAssertionVocabulary: Vocabularies.None,
        // 5.23, every name it lists. utc-millisec, style and phone have no checker, so they never fail.
        formatNames: ["date-time", "date", "time", "utc-millisec", "regex", "color", "style", "phone", "uri", "email", "ip-address", "ipv6", "host-name"],
        // Section 5, and definitions, which the official tests use.
        keywords:
        [
            "$schema", "id", "$ref",
            "type", "properties", "patternProperties", "additionalProperties", "items", "additionalItems", "required", "dependencies",
            "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "minItems", "maxItems", "uniqueItems", "pattern",
            "minLength", "maxLength", "enum", "default", "title", "description", "format", "divisibleBy", "disallow", "extends",
            "definitions",
        ],
        identifierKeyword: "id",
        vocabularyKeyword: null,
        plainNameFragmentInIdentifier: true,
        // 5.28: the referenced schema replaces the current one, so the other attributes beside "$ref" are ignored.
        referenceIgnoresOtherKeywords: true,
        // 5.29 says "$schema" "defines a URI of a JSON Schema that is the schema of the current schema", and sets no place for it. So a
        // subschema with an "id" of its own may name another dialect, as in 2019-09 and 2020-12.
        metaSchemaKeywordOnlyAtDocumentRoot: false,
        // Section 3: "A JSON Schema is a JSON object". 5.4 and 5.6 allow a boolean for additionalProperties and additionalItems.
        booleanSchemas: false,
        plainNameFragmentAfterPathInIdentifier: true,
        // 5.11 and 5.12: exclusiveMinimum and exclusiveMaximum say whether the instance can equal minimum and maximum.
        exclusiveLimitsAreBooleans: true,
        // 5.1: "integer Value MUST be an integer, no floating point numbers are allowed." The optional official test
        // zero-terminated-floats.json says 1.0 is not an integer in draft-03 and draft-04.
        integerIsWrittenWithoutFractionOrExponent: true,
        // 5.1: "any Value MAY be of any type including null." "If the property is not defined or is not in this list, then any type
        // of value is acceptable."
        anyTypeName: "any",
        unknownTypeNameAllowsAnyValue: true,
        // 5.7: "This attribute indicates if the instance must have a value, and not be undefined."
        requiredIsBooleanInPropertySchema: true,
        // The draft-03 meta-schema sets no minimum count of items for items, extends, type or disallow.
        schemaArraysMayBeEmpty: true,
        // 5.23: time is "hh:mm:ss", color is CSS 2.1, ip-address is an IPv4 address and host-name a host name.
        formatCheckersByName: new Dictionary<string, Func<string, bool>>(StringComparer.Ordinal)
        {
            ["time"] = Draft03TimeFormat.IsValid,
            ["color"] = ColorFormat.IsValid,
            ["ip-address"] = Ipv4Format.IsValid,
            ["host-name"] = HostnameFormat.IsValid,
        });

    private readonly Dictionary<string, SubschemaKeyword> subschemaKeywordsByName;
    private readonly HashSet<string> keywordSet;

    // The vocabulary that defines each keyword, for a dialect with vocabularies. It has no entry for definitions and dependencies,
    // which no vocabulary names. Null for a dialect without vocabularies, where every keyword of the dialect is in effect.
    private readonly IReadOnlyDictionary<string, Vocabularies>? vocabulariesByKeyword;

    private DialectDescription(
        Dialect dialect,
        string name,
        string metaSchemaUri,
        IReadOnlyDictionary<string, Vocabularies> vocabulariesByUri,
        Vocabularies defaultVocabularies,
        SubschemaKeyword[] subschemaKeywords,
        string[] anchorKeywords,
        string? dynamicAnchorKeyword,
        string? recursiveAnchorKeyword,
        string[] referenceKeywords,
        string? dynamicReferenceKeyword,
        string? recursiveReferenceKeyword,
        Regex anchorPattern,
        string anchorRule,
        string positionalItemsKeyword,
        string additionalItemsKeyword,
        bool containsEvaluatesItems,
        Vocabularies formatAnnotationVocabulary,
        Vocabularies formatAssertionVocabulary,
        string[] formatNames,
        string[] keywords,
        string identifierKeyword,
        string? vocabularyKeyword,
        bool plainNameFragmentInIdentifier,
        bool referenceIgnoresOtherKeywords,
        bool metaSchemaKeywordOnlyAtDocumentRoot = false,
        string? normalizedMetaSchemaUriSection = null,
        bool booleanSchemas = true,
        bool plainNameFragmentAfterPathInIdentifier = false,
        bool exclusiveLimitsAreBooleans = false,
        bool integerIsWrittenWithoutFractionOrExponent = false,
        string? anyTypeName = null,
        bool unknownTypeNameAllowsAnyValue = false,
        bool requiredIsBooleanInPropertySchema = false,
        bool schemaArraysMayBeEmpty = false,
        IReadOnlyDictionary<string, Func<string, bool>>? formatCheckersByName = null,
        IReadOnlyDictionary<string, Vocabularies>? vocabulariesByKeyword = null,
        bool applicatorsProduceAnnotations = false,
        bool unknownKeywordsAreAnnotations = false)
    {
        if (vocabulariesByKeyword is not null)
        {
            // Every keyword but definitions and dependencies has its vocabulary, and the vocabularies name no keyword the dialect lacks.
            // No vocabulary names those two. IsKeywordInEffect asks HoldsSchemas about them and never looks for their vocabulary here.
            foreach (string keyword in keywords)
            {
                if (keyword != "definitions" && keyword != "dependencies" && !vocabulariesByKeyword.ContainsKey(keyword))
                {
                    throw new InvalidOperationException($"The {name} dialect gives '{keyword}' no vocabulary. This is a fault in the library.");
                }
            }

            foreach (string keyword in vocabulariesByKeyword.Keys)
            {
                if (!keywords.Contains(keyword))
                {
                    throw new InvalidOperationException($"The {name} dialect gives '{keyword}' a vocabulary without listing it as a keyword. This is a fault in the library.");
                }
            }
        }

        this.vocabulariesByKeyword = vocabulariesByKeyword;
        ApplicatorsProduceAnnotations = applicatorsProduceAnnotations;
        UnknownKeywordsAreAnnotations = unknownKeywordsAreAnnotations;
        FormatNames = formatNames.ToHashSet(StringComparer.Ordinal);
        Dictionary<string, Func<string, bool>> checkers = new(StringComparer.Ordinal);
        foreach (string formatName in formatNames)
        {
            if (formatCheckersByName is not null && formatCheckersByName.TryGetValue(formatName, out Func<string, bool>? own))
            {
                checkers.Add(formatName, own);
            }
            else if (FormatKeyword.FindChecker(formatName) is Func<string, bool> shared)
            {
                checkers.Add(formatName, shared);
            }
        }

        FormatCheckers = checkers;
        MetaSchemaKeywordOnlyAtDocumentRoot = metaSchemaKeywordOnlyAtDocumentRoot;
        NormalizedMetaSchemaUriSection = normalizedMetaSchemaUriSection;
        BooleanSchemas = booleanSchemas;
        PlainNameFragmentAfterPathInIdentifier = plainNameFragmentAfterPathInIdentifier;
        ExclusiveLimitsAreBooleans = exclusiveLimitsAreBooleans;
        IntegerIsWrittenWithoutFractionOrExponent = integerIsWrittenWithoutFractionOrExponent;
        AnyTypeName = anyTypeName;
        UnknownTypeNameAllowsAnyValue = unknownTypeNameAllowsAnyValue;
        RequiredIsBooleanInPropertySchema = requiredIsBooleanInPropertySchema;
        SchemaArraysMayBeEmpty = schemaArraysMayBeEmpty;
        keywordSet = keywords.ToHashSet(StringComparer.Ordinal);
        Keywords = keywordSet;
        IdentifierKeyword = identifierKeyword;
        VocabularyKeyword = vocabularyKeyword;
        PlainNameFragmentInIdentifier = plainNameFragmentInIdentifier;
        ReferenceIgnoresOtherKeywords = referenceIgnoresOtherKeywords;

        // Every keyword the registry or the compiler reads by its role must be a keyword of the dialect.
        IEnumerable<string?> roles = subschemaKeywords.Select(keyword => keyword.Name)
            .Concat(anchorKeywords)
            .Concat(referenceKeywords)
            .Append(dynamicAnchorKeyword)
            .Append(recursiveAnchorKeyword)
            .Append(identifierKeyword)
            .Append(vocabularyKeyword)
            .Append(MetaSchemaKeyword)
            .Append(positionalItemsKeyword)
            .Append(additionalItemsKeyword);
        foreach (string? role in roles)
        {
            if (role is not null && !keywordSet.Contains(role))
            {
                throw new InvalidOperationException($"The {name} dialect uses '{role}' without listing it as a keyword. This is a fault in the library.");
            }
        }

        Dialect = dialect;
        Name = name;
        MetaSchemaUri = metaSchemaUri;
        VocabulariesByUri = vocabulariesByUri;
        DefaultVocabularies = defaultVocabularies;
        SubschemaKeywords = subschemaKeywords;
        subschemaKeywordsByName = subschemaKeywords.ToDictionary(keyword => keyword.Name, StringComparer.Ordinal);
        AnchorKeywords = anchorKeywords;
        DynamicAnchorKeyword = dynamicAnchorKeyword;
        RecursiveAnchorKeyword = recursiveAnchorKeyword;
        ReferenceKeywords = referenceKeywords;
        DynamicReferenceKeyword = dynamicReferenceKeyword;
        RecursiveReferenceKeyword = recursiveReferenceKeyword;
        AnchorPattern = anchorPattern;
        AnchorRule = anchorRule;
        PositionalItemsKeyword = positionalItemsKeyword;
        AdditionalItemsKeyword = additionalItemsKeyword;
        ContainsEvaluatesItems = containsEvaluatesItems;
        FormatAnnotationVocabulary = formatAnnotationVocabulary;
        FormatAssertionVocabulary = formatAssertionVocabulary;
    }

    public Dialect Dialect { get; }

    /// <summary>The name of the dialect in messages, such as "2020-12".</summary>
    public string Name { get; }

    /// <summary>The URI of the dialect's own meta-schema, normalised, with no fragment.</summary>
    public string MetaSchemaUri { get; }

    /// <summary>The vocabularies of the dialect, by their normalised URI. Section 8.1.2 of the Core standard.</summary>
    public IReadOnlyDictionary<string, Vocabularies> VocabulariesByUri { get; }

    /// <summary>The vocabularies in effect under a meta-schema that has no <c>$vocabulary</c>. Section 8.1.2.1 of the Core standard.</summary>
    public Vocabularies DefaultVocabularies { get; }

    /// <summary>The keywords whose values hold schemas, in the order the registry finds schema locations.</summary>
    public IReadOnlyList<SubschemaKeyword> SubschemaKeywords { get; }

    /// <summary>
    /// Every keyword the dialect defines. Any other property of a schema object is an unknown keyword in the dialect, and the
    /// registry and the compiler ignore it: it holds no schemas and checks nothing. Section 4.3.1 of the Core standard makes unknown
    /// keywords annotations, and section 4.3.1 of the draft-07 Core standard says "Unknown keywords SHOULD be ignored."
    /// </summary>
    public IReadOnlySet<string> Keywords { get; }

    /// <summary>The format names the dialect defines. Any other name is an unknown format in the dialect.</summary>
    public IReadOnlySet<string> FormatNames { get; }

    /// <summary>
    /// The checker of each format name of the dialect that has one. A name of <see cref="FormatNames"/> with no checker here never
    /// makes an instance not valid. The same name can have a different checker in another dialect, such as <c>time</c> in draft-03.
    /// </summary>
    public IReadOnlyDictionary<string, Func<string, bool>> FormatCheckers { get; }

    /// <summary>
    /// Whether <c>$schema</c> may appear only at the root of a schema document. In a schema resource of such a dialect, a
    /// <c>$schema</c> anywhere else makes the document not valid, with or without an identifier beside it, so no subschema of the
    /// resource can start a resource of another dialect. Section 7 of the draft-07 Core standard: "It MUST NOT appear in subschemas."
    /// When false, <c>$schema</c> may also appear at the root of a schema resource embedded in the document.
    /// </summary>
    public bool MetaSchemaKeywordOnlyAtDocumentRoot { get; }

    /// <summary>
    /// The section of the dialect's Core standard that says the URI in <c>$schema</c> must be normalized, or <see langword="null"/> when
    /// the text has no such rule, as in draft-03. The library refuses a URI that is not normalized only where there is one.
    /// </summary>
    public string? NormalizedMetaSchemaUriSection { get; }

    /// <summary>
    /// Whether a schema can be a JSON boolean. When false, a boolean is allowed only as the value of a keyword whose
    /// <see cref="SubschemaKeyword.AcceptsBoolean"/> is true. Section 3.2 of the draft-04 Core standard: "A JSON Schema is a JSON
    /// document, and that document MUST be an object."
    /// </summary>
    public bool BooleanSchemas { get; }

    /// <summary>
    /// Whether an identifier with a path and a plain-name fragment, such as <c>"t/inner.json#a"</c>, starts a schema resource at the
    /// URI without the fragment and names its schema there with the plain name. Section 7.2.2 of the draft-04 Core standard.
    /// </summary>
    public bool PlainNameFragmentAfterPathInIdentifier { get; }

    /// <summary>
    /// Whether <c>exclusiveMaximum</c> and <c>exclusiveMinimum</c> are booleans that make <c>maximum</c> and <c>minimum</c> strict,
    /// instead of numbers. Section 5.1.2 of the draft-04 Validation standard.
    /// </summary>
    public bool ExclusiveLimitsAreBooleans { get; }

    /// <summary>
    /// Whether the type <c>integer</c> is a number written without a fraction or an exponent, so that <c>1.0</c> is not one.
    /// Section 3.5 of the draft-04 Core standard. When false, <c>integer</c> is a number with a zero fractional part.
    /// </summary>
    public bool IntegerIsWrittenWithoutFractionOrExponent { get; }

    /// <summary>The type name that every value matches, or <see langword="null"/>. Section 5.1 of the draft-03 standard: <c>any</c>.</summary>
    public string? AnyTypeName { get; }

    /// <summary>
    /// Whether a type name the dialect does not list matches every value, instead of making the schema not valid. Section 5.1 of the
    /// draft-03 standard: "If the property is not defined or is not in this list, then any type of value is acceptable."
    /// </summary>
    public bool UnknownTypeNameAllowsAnyValue { get; }

    /// <summary>
    /// Whether <c>required</c> is a boolean in the schema of a property, read by the <c>properties</c> of the schema around it,
    /// instead of an array of names. Section 5.7 of the draft-03 standard.
    /// </summary>
    public bool RequiredIsBooleanInPropertySchema { get; }

    /// <summary>
    /// Whether a keyword whose value is an array of schemas may hold an empty array. The draft-03 meta-schema sets no minimum count of
    /// items for <c>items</c>, <c>extends</c>, <c>type</c> or <c>disallow</c>.
    /// </summary>
    public bool SchemaArraysMayBeEmpty { get; }

    /// <summary>The keyword that gives a schema resource its canonical URI. Section 8.2.1 of the Core standard.</summary>
    public string IdentifierKeyword { get; }

    /// <summary>
    /// Whether an identifier that is only a plain-name fragment, such as <c>"#foo"</c>, names its schema with that plain name in the
    /// schema resource it is in, without starting a resource of its own. Section 8.2.3 of the draft-07 Core standard calls it a
    /// "location-independent identifier". The name must match <see cref="AnchorPattern"/>.
    /// </summary>
    public bool PlainNameFragmentInIdentifier { get; }

    /// <summary>
    /// Whether a schema object with <c>$ref</c> is a reference and nothing else. Section 8.3 of the draft-07 Core standard: "All other
    /// properties in a "$ref" object MUST be ignored." See <see cref="SelectKeywords"/>.
    /// </summary>
    public bool ReferenceIgnoresOtherKeywords { get; }

    /// <summary>
    /// The keyword that names the meta-schema of a schema resource, the same in every dialect. Section 8.1.1 of the Core standard.
    /// It is read before the dialect is known, because it decides the dialect.
    /// </summary>
    public const string MetaSchemaKeyword = "$schema";

    /// <summary>
    /// The keyword a meta-schema lists its vocabularies with, or <see langword="null"/> for a dialect with no vocabularies, where
    /// every keyword of the dialect applies. Section 8.1.2 of the Core standard.
    /// </summary>
    public string? VocabularyKeyword { get; }

    /// <summary>The keywords that make plain-name fragments. Section 8.2.2 of the Core standard.</summary>
    public IReadOnlyList<string> AnchorKeywords { get; }

    /// <summary>
    /// The anchor keyword whose fragments a dynamic reference resolves through the dynamic scope, or <see langword="null"/> when the
    /// dialect has none. Section 8.2.3.2 of the Core standard.
    /// </summary>
    public string? DynamicAnchorKeyword { get; }

    /// <summary>
    /// The boolean keyword that lets a recursive reference resolve through the dynamic scope, or <see langword="null"/> when the
    /// dialect has none. It makes no fragment. Section 8.2.4.2.2 of the 2019-09 Core standard.
    /// </summary>
    public string? RecursiveAnchorKeyword { get; }

    /// <summary>The keywords whose values are references to schemas. Section 8.2.3 of the Core standard.</summary>
    public IReadOnlyList<string> ReferenceKeywords { get; }

    /// <summary>
    /// The reference keyword that resolves through <see cref="DynamicAnchorKeyword"/>, or <see langword="null"/>.
    /// Section 8.2.3.2 of the Core standard.
    /// </summary>
    public string? DynamicReferenceKeyword { get; }

    /// <summary>
    /// The reference keyword that resolves through <see cref="RecursiveAnchorKeyword"/>, or <see langword="null"/>.
    /// Section 8.2.4.2.1 of the 2019-09 Core standard.
    /// </summary>
    public string? RecursiveReferenceKeyword { get; }

    /// <summary>The text an anchor name must match.</summary>
    public Regex AnchorPattern { get; }

    /// <summary><see cref="AnchorPattern"/> in words, for messages.</summary>
    public string AnchorRule { get; }

    /// <summary>
    /// The keyword whose array of schemas applies to the items of an array by position: <c>prefixItems</c> in 2020-12,
    /// <c>items</c> in 2019-09 and the drafts before it. When its shape lets it be one schema, that schema applies to every item.
    /// </summary>
    public string PositionalItemsKeyword { get; }

    /// <summary>
    /// The keyword whose schema applies to every item after the ones <see cref="PositionalItemsKeyword"/> covers:
    /// <c>items</c> in 2020-12, whose section 10.3.1.2 says it behaves as the former <c>additionalItems</c>, and
    /// <c>additionalItems</c> in 2019-09 and the drafts before it.
    /// </summary>
    public string AdditionalItemsKeyword { get; }

    /// <summary>Whether the items <c>contains</c> matched count as evaluated for <c>unevaluatedItems</c>.</summary>
    public bool ContainsEvaluatesItems { get; }

    /// <summary>The vocabulary under which <c>format</c> is an annotation, and asserts when <see cref="ValidatorOptions.AssertFormat"/> is
    /// <see langword="true"/>, or is not set and <see cref="Vocabularies.FormatDeclaredTrue"/> is in effect.</summary>
    public Vocabularies FormatAnnotationVocabulary { get; }

    /// <summary>
    /// The vocabulary under which <c>format</c> always asserts and an unknown format makes the instance not valid, or
    /// <see cref="Vocabularies.None"/> when the dialect has none.
    /// </summary>
    public Vocabularies FormatAssertionVocabulary { get; }

    /// <summary>
    /// Whether <c>prefixItems</c>, <c>items</c>, <c>additionalItems</c>, <c>contains</c>, <c>properties</c>,
    /// <c>patternProperties</c>, <c>additionalProperties</c> and the unevaluated keywords produce annotations. Section 10.3 and 11
    /// of the Core standard, and section 9.3 of the 2019-09 Core standard. The drafts before 2019-09 define annotations only for
    /// the keywords whose value is the annotation, such as <c>title</c>. <c>contains</c> produces one only where
    /// <see cref="ContainsEvaluatesItems"/> is true.
    /// </summary>
    public bool ApplicatorsProduceAnnotations { get; }

    /// <summary>
    /// Whether a member that no vocabulary in effect defines is an annotation whose value is the member's value. Section 4.3.1 of
    /// the Core standard: "Unknown keywords SHOULD be treated as annotations". The 2019-09 and earlier standards say unknown keywords
    /// should be ignored, and the official annotation tests expect it from 2020-12 on. Where it is false, such a member has no unit
    /// in any output format.
    /// </summary>
    public bool UnknownKeywordsAreAnnotations { get; }

    /// <summary>
    /// Whether a member of a schema object in the resource is a keyword that a vocabulary in effect defines. Section 8.1.2 of the
    /// Core standard: the vocabularies a meta-schema declares are the ones available. Under the 2020-12 and 2019-09 meta-schemas
    /// <c>definitions</c> counts, as it holds schemas as <c>$defs</c> does, and <c>dependencies</c> counts, as it works as in draft-07.
    /// Under any other meta-schema of those dialects neither counts. In a dialect without vocabularies every keyword of the dialect counts.
    /// </summary>
    public bool IsKeywordInEffect(string name, SchemaResource resource)
    {
        if (!keywordSet.Contains(name))
        {
            return false;
        }

        if (FindSubschemaKeyword(name) is { OnlyUnderDialectMetaSchema: true } keyword)
        {
            return HoldsSchemas(keyword, resource);
        }

        return vocabulariesByKeyword is null || (resource.Vocabularies & vocabulariesByKeyword[name]) != 0;
    }

    /// <summary>Every dialect the library has.</summary>
    public static IReadOnlyList<DialectDescription> All { get; } = [Draft202012, Draft201909, Draft07, Draft06, Draft04, Draft03];

    // Section 6 of the Validation standard: the keywords of the Validation vocabulary, the same in 2020-12 and 2019-09.
    private static string[] ValidationVocabularyKeywords =>
    [
        "type", "enum", "const", "multipleOf", "maximum", "exclusiveMaximum", "minimum", "exclusiveMinimum", "maxLength", "minLength",
        "pattern", "maxItems", "minItems", "uniqueItems", "maxContains", "minContains", "maxProperties", "minProperties", "required",
        "dependentRequired",
    ];

    private static Dictionary<string, Vocabularies> KeywordsByVocabulary(params (Vocabularies Vocabulary, string[] Keywords)[] groups)
    {
        Dictionary<string, Vocabularies> result = new(StringComparer.Ordinal);
        foreach ((Vocabularies vocabulary, string[] keywords) in groups)
        {
            foreach (string keyword in keywords)
            {
                result.Add(keyword, vocabulary);
            }
        }

        return result;
    }

    /// <summary>The description of a dialect.</summary>
    public static DialectDescription For(Dialect dialect)
    {
        return All.FirstOrDefault(description => description.Dialect == dialect)
            ?? throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "The dialect is not one the library has.");
    }

    /// <summary>
    /// The dialect whose own meta-schema a normalised URI names, or <see langword="null"/>. The URI names it only with no fragment or
    /// an empty one, because an empty fragment is the JSON Pointer to the root. Section 5 of the Core standard.
    /// </summary>
    public static DialectDescription? ForMetaSchemaUri(UriReference metaSchemaUri)
    {
        if (!string.IsNullOrEmpty(metaSchemaUri.Fragment))
        {
            return null;
        }

        string text = metaSchemaUri.WithoutFragment().ToString();
        return All.FirstOrDefault(dialect => string.Equals(text, dialect.MetaSchemaUri, StringComparison.Ordinal));
    }

    /// <summary>
    /// The keywords of a schema object that count in the dialect. Unknown keywords are left out. When
    /// <see cref="ReferenceIgnoresOtherKeywords"/> is true and the object has <c>$ref</c>, only <c>$ref</c> is left, and at the root of
    /// a schema resource also <c>$schema</c>, because <c>$schema</c> is read first to know the dialect that makes <c>$ref</c> ignore
    /// the rest. The registry and the compiler both read a schema object through this method, so they cannot disagree.
    /// </summary>
    /// <param name="keywords">Every member of the schema object, the last one winning when a name appears twice.</param>
    /// <param name="isResourceRoot">Whether the schema object is the root of a schema resource.</param>
    public Dictionary<string, JsonElement> SelectKeywords(Dictionary<string, JsonElement> keywords, bool isResourceRoot)
    {
        if (ReferenceIgnoresOtherKeywords && keywords.TryGetValue("$ref", out JsonElement reference))
        {
            Dictionary<string, JsonElement> referenceOnly = new(StringComparer.Ordinal) { ["$ref"] = reference };
            if (isResourceRoot && keywords.TryGetValue(MetaSchemaKeyword, out JsonElement metaSchema))
            {
                referenceOnly[MetaSchemaKeyword] = metaSchema;
            }

            return referenceOnly;
        }

        foreach (string name in keywords.Keys)
        {
            if (!keywordSet.Contains(name))
            {
                return keywords.Where(member => keywordSet.Contains(member.Key)).ToDictionary(StringComparer.Ordinal);
            }
        }

        return keywords;
    }

    /// <summary>The keyword with this name when it holds schemas in the dialect, whatever the vocabularies, or <see langword="null"/>.</summary>
    public SubschemaKeyword? FindSubschemaKeyword(string name)
    {
        return subschemaKeywordsByName.GetValueOrDefault(name);
    }

    /// <summary>
    /// Whether a keyword holds schemas in a schema resource, given its vocabularies and its meta-schema. In 2020-12 and 2019-09,
    /// <c>definitions</c> and <c>dependencies</c> do so only under the dialect's own meta-schema.
    /// </summary>
    public static bool HoldsSchemas(SubschemaKeyword keyword, SchemaResource resource)
    {
        return (resource.Vocabularies & keyword.Vocabulary) != 0
            && (!keyword.OnlyUnderDialectMetaSchema || resource.UsesDialectMetaSchema);
    }

    /// <summary>Whether a keyword with this name holds schemas in a schema resource.</summary>
    public bool HoldsSchemas(string name, SchemaResource resource)
    {
        return FindSubschemaKeyword(name) is SubschemaKeyword keyword && HoldsSchemas(keyword, resource);
    }

    /// <summary>Whether evaluation applies the schemas of a keyword that holds schemas, in a schema object with these keywords.</summary>
    public static bool IsApplied(SubschemaKeyword keyword, IReadOnlyDictionary<string, JsonElement> keywords)
    {
        if (!keyword.IsApplied)
        {
            return false;
        }

        if (keyword.AppliedOnlyWith is null)
        {
            return true;
        }

        return keywords.TryGetValue(keyword.AppliedOnlyWith, out JsonElement other)
            && (!keyword.AppliedOnlyWithArray || other.ValueKind == JsonValueKind.Array);
    }
}
