using System.Text.Json;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <see cref="ValidatorOptions.SchemaRuleBypassOptions"/>. Each member
/// switches off one check of the library's own. No member switches off the check against the meta-schema, and no member changes a
/// result for a schema that loads with <see cref="SchemaRuleBypassOptions.None"/>.
/// </summary>
public class SchemaRuleBypassOptionsTests
{
    private const string Main = "https://example.com/main.json";

    private const string MemberPrefix = "SchemaRuleBypassOptions.";

    /// <summary>A meta-schema with no rule of its own for the value of any keyword, in 2020-12 and in 2019-09.</summary>
    private const string OpenMetaSchema202012 = "https://example.com/meta/open-2020-12";

    private const string OpenMetaSchema201909 = "https://example.com/meta/open-2019-09";

    private const int MostFailuresShown = 50;

    private static readonly Dialect[] AllDialects = Enum.GetValues<Dialect>();

    private static readonly SchemaRuleBypassOptions[] BuiltMembers =
    [
        SchemaRuleBypassOptions.IdentifierWithPointerFragment,
        SchemaRuleBypassOptions.SchemaKeywordInSubschema,
        SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters,
        SchemaRuleBypassOptions.SchemaUriNotNormalized,
    ];

    private static readonly Dictionary<Dialect, string> MetaSchemaUris = new()
    {
        [Dialect.Draft202012] = "https://json-schema.org/draft/2020-12/schema",
        [Dialect.Draft201909] = "https://json-schema.org/draft/2019-09/schema",
        [Dialect.Draft07] = "http://json-schema.org/draft-07/schema#",
        [Dialect.Draft06] = "http://json-schema.org/draft-06/schema#",
        [Dialect.Draft04] = "http://json-schema.org/draft-04/schema#",
        [Dialect.Draft03] = "http://json-schema.org/draft-03/schema#",
    };

    private readonly ITestOutputHelper output;

    public SchemaRuleBypassOptionsTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>Text as a JSON string, with its quotes.</summary>
    private static string Json(string text)
    {
        return JsonSerializer.Serialize(text);
    }

    private static string IdentifierKeyword(Dialect dialect)
    {
        return dialect is Dialect.Draft04 or Dialect.Draft03 ? "id" : "$id";
    }

    /// <summary>A validator with the two open meta-schemas and one document at <see cref="Main"/>.</summary>
    private static Validator NewValidator(SchemaRuleBypassOptions options, string schemaText, Dialect defaultDialect = Dialect.Draft202012, bool? assertFormat = null)
    {
        Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = options, DefaultDialect = defaultDialect, AssertFormat = assertFormat });
        validator.AddSchema(new Uri(OpenMetaSchema202012), OpenMetaSchema(OpenMetaSchema202012, "2020-12"));
        validator.AddSchema(new Uri(OpenMetaSchema201909), OpenMetaSchema(OpenMetaSchema201909, "2019-09"));
        validator.AddSchema(new Uri(Main), schemaText);
        return validator;
    }

    private static string OpenMetaSchema(string uri, string version)
    {
        return $$"""
            {
              "$schema": "https://json-schema.org/draft/{{version}}/schema",
              "$id": "{{uri}}",
              "$vocabulary": {
                "https://json-schema.org/draft/{{version}}/vocab/core": true,
                "https://json-schema.org/draft/{{version}}/vocab/applicator": true,
                "https://json-schema.org/draft/{{version}}/vocab/validation": true
              }
            }
            """;
    }

    private static EvaluationResult Evaluate(Validator validator, string instanceJson, string schemaUri = Main)
    {
        return validator.Evaluate(new Uri(schemaUri), Parse(instanceJson));
    }

    private static void AssertValid(Validator validator, string instanceJson)
    {
        EvaluationResult result = Evaluate(validator, instanceJson);
        Assert.True(result.Valid, string.Join("\n", result.Errors.Select(unit => $"{unit.KeywordLocation}: {unit.Error}")));
        Assert.Empty(result.Errors);
    }

    private static void AssertNotValid(Validator validator, string instanceJson, string keywordLocation)
    {
        EvaluationResult result = Evaluate(validator, instanceJson);
        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == keywordLocation);
    }

    private static InvalidSchemaException AssertRefused(SchemaRuleBypassOptions options, string schemaText, SchemaRuleBypassOptions? namedMember, Dialect defaultDialect = Dialect.Draft202012)
    {
        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(NewValidator(options, schemaText, defaultDialect), "{}"));
        if (namedMember is null)
        {
            Assert.DoesNotContain(MemberPrefix, exception.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.EndsWith($" Correct the schema, or set {MemberPrefix}{namedMember}.", exception.Message, StringComparison.Ordinal);
        }

        return exception;
    }

    // Each member, in every dialect its rule covers.

    /// <summary>
    /// The member, the schema, and the location of the keyword that fails for <c>{ "a": 1 }</c>. In every schema <c>a</c> must be a string.
    /// </summary>
    public static TheoryData<SchemaRuleBypassOptions, string, string> SmallestSchemas()
    {
        TheoryData<SchemaRuleBypassOptions, string, string> rows = [];
        foreach (Dialect dialect in AllDialects)
        {
            string metaSchema = dialect switch
            {
                // The dialect's own meta-schema refuses a pointer in $id in these two.
                Dialect.Draft202012 => OpenMetaSchema202012,
                Dialect.Draft201909 => OpenMetaSchema201909,
                _ => MetaSchemaUris[dialect],
            };
            rows.Add(
                SchemaRuleBypassOptions.IdentifierWithPointerFragment,
                $$"""{ "$schema": "{{metaSchema}}", "properties": { "a": { "{{IdentifierKeyword(dialect)}}": "#/properties/a", "type": "string" } } }""",
                "/properties/a/type");
            rows.Add(
                SchemaRuleBypassOptions.SchemaKeywordInSubschema,
                $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$schema": "{{MetaSchemaUris[dialect]}}", "type": "string" } } }""",
                "/properties/a/type");
            rows.Add(
                SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters,
                $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$ref": "#/definitions/Option<a::B>" } }, "definitions": { "Option<a::B>": { "type": "string" } } }""",
                "/properties/a/$ref/type");

            // The text of draft-03 does not say that the URI must be normalized, so nothing is refused there.
            if (dialect != Dialect.Draft03)
            {
                rows.Add(
                    SchemaRuleBypassOptions.SchemaUriNotNormalized,
                    $$"""{ "$schema": "{{MetaSchemaUris[dialect].Replace("json-schema.org", "JSON-Schema.org", StringComparison.Ordinal)}}", "properties": { "a": { "type": "string" } } }""",
                    "/properties/a/type");
            }
        }

        rows.Add(
            SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters,
            $$"""{ "$schema": "{{MetaSchemaUris[Dialect.Draft202012]}}", "properties": { "a": { "$dynamicRef": "#/$defs/Option<a::B>" } }, "$defs": { "Option<a::B>": { "type": "string" } } }""",
            "/properties/a/$dynamicRef/type");
        return rows;
    }

    [Theory]
    [MemberData(nameof(SmallestSchemas))]
    public void A_schema_is_refused_by_default_and_loads_with_its_member_and_with_all(SchemaRuleBypassOptions member, string schemaText, string failingKeyword)
    {
        InvalidSchemaException exception = AssertRefused(SchemaRuleBypassOptions.None, schemaText, member);
        Assert.Equal(new Uri(Main), exception.RetrievalUri);
        Assert.Empty(exception.Errors);

        foreach (SchemaRuleBypassOptions other in BuiltMembers.Where(other => other != member))
        {
            AssertRefused(other, schemaText, member);
        }

        AssertRefused(SchemaRuleBypassOptions.All & ~member, schemaText, member);

        foreach (SchemaRuleBypassOptions options in new[] { member, SchemaRuleBypassOptions.All })
        {
            Validator validator = NewValidator(options, schemaText);
            AssertValid(validator, """{ "a": "text" }""");
            AssertNotValid(validator, """{ "a": 1 }""", failingKeyword);
        }
    }

    // IdentifierWithPointerFragment.

    public static TheoryData<Dialect, string> IdentifiersStillRefused()
    {
        TheoryData<Dialect, string> rows = [];
        foreach (Dialect dialect in new[] { Dialect.Draft07, Dialect.Draft06, Dialect.Draft04, Dialect.Draft03 })
        {
            foreach (string identifier in new[]
            {
                "other.json#/a", "https://example.com/other.json#/a", "?q#/a", "#a b", "#1x", "a b",

                // The characters and the escapes after "#" are not those of a JSON Pointer in a URI fragment.
                "#/a b", "#/a<b>", "#/a~2b", "#/a~", "#/a%FF", "#/a%2", "#%2Fa",
            })
            {
                rows.Add(dialect, identifier);
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(IdentifiersStillRefused))]
    public void Any_other_refused_identifier_is_still_refused(Dialect dialect, string identifier)
    {
        string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "{{IdentifierKeyword(dialect)}}": {{Json(identifier)}} } } }""";
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.IdentifierWithPointerFragment, SchemaRuleBypassOptions.All })
        {
            AssertRefused(options, schemaText, namedMember: null);
        }
    }

    // Section 8.2.1 of the 2020-12 Core standard, which the meta-schemas of 2020-12 and 2019-09 check with the pattern ^[^#]*#?$.
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    public void The_meta_schema_of_2020_12_and_2019_09_still_refuses_a_pointer_identifier(Dialect dialect)
    {
        string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$id": "#/properties/a" } } }""";
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.IdentifierWithPointerFragment, SchemaRuleBypassOptions.All })
        {
            InvalidSchemaException exception = AssertRefused(options, schemaText, namedMember: null);
            Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/properties/a/$id");
        }
    }

    [Theory]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void An_ignored_identifier_names_nothing_and_leaves_the_base_URI(Dialect dialect)
    {
        string id = IdentifierKeyword(dialect);

        // The ignored identifier spells the pointer of another schema, "b", which is an integer.
        string schemaText = $$"""
            {
              "$schema": "{{MetaSchemaUris[dialect]}}",
              "properties": {
                "a": { "{{id}}": "#/properties/b", "type": "string", "properties": { "inner": { "$ref": "other.json" } } },
                "b": { "type": "integer" },
                "c": { "$ref": "#/properties/b" },
                "d": { "{{id}}": "#/properties/b", "type": "object", "properties": { "inner": { "$ref": "other.json" }, "up": { "$ref": "#/properties/b" } } }
              }
            }
            """;
        Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = SchemaRuleBypassOptions.IdentifierWithPointerFragment });
        validator.AddSchema(new Uri(Main), schemaText);
        validator.AddSchema(new Uri("https://example.com/other.json"), $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "type": "boolean" }""");

        AssertValid(validator, """{ "a": "text", "b": 1, "c": 1, "d": { "inner": true, "up": 1 } }""");
        AssertNotValid(validator, """{ "c": "text" }""", "/properties/c/$ref/type");

        // The keyword locations stay in the document, because no resource starts at the ignored identifier.
        OutputUnit inner = Assert.Single(Evaluate(validator, """{ "d": { "inner": 1 } }""").Errors, unit => unit.KeywordLocation == "/properties/d/properties/inner/$ref/type");
        Assert.Equal("https://example.com/other.json#/type", inner.AbsoluteKeywordLocation);
        OutputUnit up = Assert.Single(Evaluate(validator, """{ "d": { "up": "text" } }""").Errors, unit => unit.KeywordLocation == "/properties/d/properties/up/$ref/type");
        Assert.Equal(Main + "#/properties/b/type", up.AbsoluteKeywordLocation);
        OutputUnit own = Assert.Single(Evaluate(validator, """{ "a": 1 }""").Errors, unit => unit.KeywordLocation == "/properties/a/type");
        Assert.Equal(Main + "#/properties/a/type", own.AbsoluteKeywordLocation);

        // The document can be reached by the pointer from the program too, and it names "b" and not "a".
        Assert.True(Evaluate(validator, "1", Main + "#/properties/b").Valid);
        Assert.False(Evaluate(validator, "\"text\"", Main + "#/properties/b").Valid);
    }

    [Theory]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void An_ignored_identifier_at_the_document_root_leaves_the_retrieval_URI_as_the_base(Dialect dialect)
    {
        string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "{{IdentifierKeyword(dialect)}}": "#/", "type": "string" }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.IdentifierWithPointerFragment);

        Validator validator = NewValidator(SchemaRuleBypassOptions.IdentifierWithPointerFragment, schemaText);
        AssertValid(validator, "\"text\"");
        Assert.Equal(Main + "#/type", Assert.Single(Evaluate(validator, "1").Errors).AbsoluteKeywordLocation);
    }

    // SchemaKeywordInSubschema.

    public static TheoryData<Dialect, string> SchemaKeywordValuesStillRefused()
    {
        TheoryData<Dialect, string> rows = [];
        foreach (Dialect dialect in AllDialects)
        {
            foreach (Dialect other in AllDialects.Where(other => other != dialect))
            {
                rows.Add(dialect, Json(MetaSchemaUris[other]));
            }

            rows.Add(dialect, Json(OpenMetaSchema202012));
            rows.Add(dialect, Json("https://example.com/not-added"));
            rows.Add(dialect, Json(MetaSchemaUris[dialect].TrimEnd('#') + "#/definitions"));
            rows.Add(dialect, Json("schema"));
            rows.Add(dialect, "12");
        }

        // The library does not know 2019-09 by http, nor draft-07 by https.
        rows.Add(Dialect.Draft201909, Json("http://json-schema.org/draft/2019-09/schema"));
        rows.Add(Dialect.Draft07, Json("https://json-schema.org/draft-07/schema#"));
        return rows;
    }

    [Theory]
    [MemberData(nameof(SchemaKeywordValuesStillRefused))]
    public void A_schema_keyword_that_does_not_name_the_dialect_around_it_is_still_refused(Dialect dialect, string valueJson)
    {
        string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$schema": {{valueJson}} } } }""";
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.SchemaKeywordInSubschema, SchemaRuleBypassOptions.All })
        {
            AssertRefused(options, schemaText, namedMember: null);
        }
    }

    // A custom meta-schema gives its dialect, and it is not the dialect. A value that is not a string gets past an open meta-schema.
    [Theory]
    [InlineData(OpenMetaSchema202012, Dialect.Draft202012)]
    [InlineData(OpenMetaSchema201909, Dialect.Draft201909)]
    public void Under_a_custom_meta_schema_only_the_URI_of_the_dialect_is_ignored(string metaSchemaUri, Dialect dialect)
    {
        string SchemaText(string valueJson) => $$"""{ "$schema": "{{metaSchemaUri}}", "properties": { "a": { "$schema": {{valueJson}}, "type": "string" } } }""";

        AssertRefused(SchemaRuleBypassOptions.None, SchemaText(Json(MetaSchemaUris[dialect])), SchemaRuleBypassOptions.SchemaKeywordInSubschema);
        AssertNotValid(NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, SchemaText(Json(MetaSchemaUris[dialect]))), """{ "a": 1 }""", "/properties/a/type");
        AssertRefused(SchemaRuleBypassOptions.All, SchemaText(Json(metaSchemaUri)), namedMember: null);
        AssertRefused(SchemaRuleBypassOptions.All, SchemaText("12"), namedMember: null);
    }

    public static TheoryData<Dialect, string> SpellingsOfTheDialect => new()
    {
        { Dialect.Draft202012, "https://json-schema.org/draft/2020-12/schema#" },
        { Dialect.Draft201909, "https://json-schema.org/draft/2019-09/schema#" },
        { Dialect.Draft07, "http://json-schema.org/draft-07/schema" },
        { Dialect.Draft07, "HTTP://JSON-Schema.org:80/draft-07/schema#" },
        { Dialect.Draft06, "http://json-schema.org/draft-06/schema" },
        { Dialect.Draft04, "http://json-schema.org/draft-04/schema" },
        { Dialect.Draft03, "http://json-schema.org/draft-03/schema" },
    };

    [Theory]
    [MemberData(nameof(SpellingsOfTheDialect))]
    public void The_value_is_compared_as_the_schema_keyword_of_a_document_root_is(Dialect dialect, string spelling)
    {
        string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$schema": "{{spelling}}", "type": "string" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
        AssertNotValid(NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, schemaText), """{ "a": 1 }""", "/properties/a/type");
    }

    [Theory]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    public void An_ignored_schema_keyword_may_stand_beside_a_reference_and_beside_an_identifier(Dialect dialect)
    {
        string uri = MetaSchemaUris[dialect];
        string id = IdentifierKeyword(dialect);
        string BesideReference(string value) => $$"""{ "$schema": "{{uri}}", "properties": { "a": { "$schema": "{{value}}", "$ref": "#/definitions/s" } }, "definitions": { "s": { "type": "string" } } }""";
        string besideReference = BesideReference(uri);
        AssertRefused(SchemaRuleBypassOptions.None, besideReference, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
        Validator validator = NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, besideReference);
        AssertValid(validator, """{ "a": "text" }""");
        AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/$ref/type");
        AssertRefused(SchemaRuleBypassOptions.All, BesideReference(MetaSchemaUris[Dialect.Draft03]), namedMember: null);

        // The identifier still starts its resource.
        string besideIdentifier = $$"""{ "$schema": "{{uri}}", "definitions": { "s": { "$schema": "{{uri}}", "{{id}}": "embedded.json", "type": "string" } }, "properties": { "a": { "$ref": "embedded.json" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, besideIdentifier, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
        validator = NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, besideIdentifier);
        AssertValid(validator, """{ "a": "text" }""");
        OutputUnit unit = Assert.Single(Evaluate(validator, """{ "a": 1 }""").Errors, unit => unit.KeywordLocation == "/properties/a/$ref/type");
        Assert.Equal("https://example.com/embedded.json#/type", unit.AbsoluteKeywordLocation);
    }

    public static TheoryData<Dialect, string> PlacesOfASubschema()
    {
        TheoryData<Dialect, string> rows = [];
        foreach (Dialect dialect in AllDialects)
        {
            string subschema = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "type": "object" }""";
            string definitions = dialect is Dialect.Draft202012 or Dialect.Draft201909 ? "$defs" : "definitions";
            rows.Add(dialect, $$"""{ "$ref": "#/{{definitions}}/s", "{{definitions}}": { "s": {{subschema}} } }""");
            rows.Add(dialect, $$"""{ "properties": { "never": {{subschema}} }, "type": "object" }""");
            rows.Add(dialect, dialect == Dialect.Draft03 ? $$"""{ "extends": [ {{subschema}} ] }""" : $$"""{ "allOf": [ {{subschema}} ] }""");
        }

        return rows;
    }

    // The root has no $schema, so its dialect comes from DefaultDialect.
    [Theory]
    [MemberData(nameof(PlacesOfASubschema))]
    public void An_ignored_schema_keyword_may_stand_in_any_subschema_when_the_dialect_comes_from_the_option(Dialect dialect, string schemaText)
    {
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaKeywordInSubschema, dialect);
        Validator validator = NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, schemaText, dialect);
        AssertValid(validator, "{}");
        Assert.False(Evaluate(validator, "1").Valid);

        // Under another default dialect the same $schema names another dialect.
        if (dialect != Dialect.Draft202012 && !schemaText.Contains("extends", StringComparison.Ordinal))
        {
            AssertRefused(SchemaRuleBypassOptions.All, schemaText, namedMember: null, Dialect.Draft202012);
        }
    }

    // Where a $schema is allowed it decides the dialect. "dependentRequired" is a keyword in 2019-09 and not in draft-07.
    [Theory]
    [InlineData(Dialect.Draft07, true)]
    [InlineData(Dialect.Draft201909, false)]
    [InlineData(Dialect.Draft202012, false)]
    public void A_schema_keyword_that_is_allowed_still_decides_the_dialect(Dialect embeddedDialect, bool expectedValid)
    {
        string schemaText = $$"""
            {
              "$schema": "{{MetaSchemaUris[Dialect.Draft202012]}}",
              "$ref": "embedded.json",
              "$defs": { "s": { "$id": "embedded.json", "$schema": "{{MetaSchemaUris[embeddedDialect]}}", "dependentRequired": { "a": [ "b" ] } } }
            }
            """;
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.SchemaKeywordInSubschema, SchemaRuleBypassOptions.All })
        {
            Assert.Equal(expectedValid, Evaluate(NewValidator(options, schemaText), """{ "a": 1 }""").Valid);
        }
    }

    // ReferenceWithUnencodedCharacters.

    public static TheoryData<string> CharactersReadAsPercentEncoded =>
    [
        " ", "<", ">", "\"", "{", "}", "|", "\\", "^", "`", "[", "]", "#",
        "\u00E9", "\u6F22", "\U0001F600", "\u0001", "\u007F",
    ];

    [Theory]
    [MemberData(nameof(CharactersReadAsPercentEncoded))]
    public void Each_character_a_fragment_cannot_hold_is_read_as_percent_encoded(string character)
    {
        // The names are "x?y", "~/?" and "%?", with the character in place of "?".
        (string Name, string Pointer)[] definitions =
        [
            ($"x{character}y", $"x{character}y"),
            ($"~/{character}", $"~0~1{character}"),
            ($"%{character}", $"%25{character}"),
        ];
        foreach (Dialect dialect in AllDialects)
        {
            foreach ((string name, string pointer) in definitions)
            {
                string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$ref": {{Json("#/definitions/" + pointer)}} } }, "definitions": { {{Json(name)}}: { "type": "string" } } }""";
                AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters);
                Validator validator = NewValidator(SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters, schemaText);
                AssertValid(validator, """{ "a": "text" }""");
                AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/$ref/type");
            }
        }
    }

    public static TheoryData<string> ReferencesStillRefused =>
    [
        // "%" with no two hexadecimal digits after it.
        "#/definitions/100%", "#/definitions/%<", "#/definitions/a%2", "#/definitions/%zz<b>", "#/definitions/%\u00E9",

        // Before the first "#", or with none.
        "a<b>.json#/definitions/s", "a b#/definitions/s<t>", "\u00E9.json#", "a<b>", "a|b", "a%.json#",
    ];

    [Theory]
    [MemberData(nameof(ReferencesStillRefused))]
    public void Any_other_refused_reference_is_still_refused(string reference)
    {
        foreach (Dialect dialect in AllDialects)
        {
            string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$ref": {{Json(reference)}} } } }""";
            foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters, SchemaRuleBypassOptions.All })
            {
                AssertRefused(options, schemaText, namedMember: null);
            }
        }
    }

    // Half of a surrogate pair has no UTF-8 form, so there is nothing to percent-encode it as.
    [Fact]
    public void A_reference_with_half_of_a_surrogate_pair_is_still_refused()
    {
        const string schemaText = """{ "properties": { "a": { "$ref": "#/$defs/\ud800<" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, namedMember: null);
        AssertRefused(SchemaRuleBypassOptions.All, schemaText, namedMember: null);
    }

    // Section 8.2.4.2.1 of the 2019-09 Core standard defines $recursiveRef only for "#", and the library refuses any other value.
    [Theory]
    [InlineData("#<")]
    [InlineData("#/$defs/a b")]
    [InlineData("##")]
    public void A_recursive_reference_gains_nothing(string reference)
    {
        string schemaText = $$"""{ "$schema": "{{OpenMetaSchema201909}}", "properties": { "a": { "$recursiveRef": "{{reference}}" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, namedMember: null);
        AssertRefused(SchemaRuleBypassOptions.All, schemaText, namedMember: null);
    }

    [Fact]
    public void Identifiers_and_the_schema_keyword_are_not_read_as_percent_encoded()
    {
        AssertRefused(SchemaRuleBypassOptions.All, """{ "$defs": { "a": { "$id": "a<b>" } } }""", namedMember: null);
        AssertRefused(SchemaRuleBypassOptions.All, """{ "$schema": "https://example.com/a<b>" }""", namedMember: null);
    }

    // The two places that refuse a reference: the one that follows the references evaluation can reach, and the one that compiles a whole document.
    [Fact]
    public void A_reference_that_is_not_reached_follows_the_same_rule()
    {
        const string schemaText = """{ "type": "object", "$defs": { "a": { "$ref": "#/$defs/b<c>" }, "b<c>": {} } }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters);
        AssertValid(NewValidator(SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters, schemaText), "{}");
        AssertRefused(SchemaRuleBypassOptions.All, """{ "type": "object", "$defs": { "a": { "$ref": "#/$defs/b%" } } }""", namedMember: null);
    }

    [Fact]
    public void A_reference_may_name_a_schema_in_another_document_and_one_that_names_nothing_is_reported()
    {
        Validator validator = NewValidator(SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters, """{ "$ref": "other.json#/$defs/b<c>" }""");
        validator.AddSchema(new Uri("https://example.com/other.json"), """{ "$defs": { "b<c>": { "type": "string" } } }""");
        AssertValid(validator, "\"text\"");
        OutputUnit unit = Assert.Single(Evaluate(validator, "1").Errors, unit => unit.KeywordLocation == "/$ref/type");
        Assert.Equal("https://example.com/other.json#/$defs/b%3Cc%3E/type", unit.AbsoluteKeywordLocation);

        UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(
            () => Evaluate(NewValidator(SchemaRuleBypassOptions.All, """{ "$ref": "#/$defs/no<ne>" }"""), "1"));
        Assert.Equal(Main + "#/$defs/no%3Cne%3E", exception.Reference);
    }

    // SchemaUriNotNormalized.

    private const string MetaSchemaDocument = "https://example.com/meta/document";

    /// <summary>The dialects whose text says the URI in $schema must be normalized. The draft-03 text does not.</summary>
    private static readonly Dialect[] DialectsThatRequireANormalizedUri = [.. AllDialects.Where(dialect => dialect != Dialect.Draft03)];

    /// <summary>A URI that is not normalized with its normalized form, one row for each kind of difference that RFC 3986 normalization removes.</summary>
    private static readonly (string Value, string Normalized)[] NotNormalizedUris =
    [
        // The scheme and the host in upper case.
        ("HTTPS://example.com/m/a", "https://example.com/m/a"),
        ("https://Example.COM/m/a", "https://example.com/m/a"),
        ("https://[2001:DB8::A]/m", "https://[2001:db8::a]/m"),

        // The default port of each scheme that has one here, one with a zero before it, and an empty port.
        ("https://example.com:443/m/a", "https://example.com/m/a"),
        ("http://example.com:80/m/a", "http://example.com/m/a"),
        ("ws://example.com:80/m/a", "ws://example.com/m/a"),
        ("wss://example.com:443/m/a", "wss://example.com/m/a"),
        ("ftp://example.com:21/m/a", "ftp://example.com/m/a"),
        ("https://example.com:0443/m/a", "https://example.com/m/a"),
        ("https://example.com:/m/a", "https://example.com/m/a"),

        // Dot segments, also percent-encoded ones.
        ("https://example.com/./m/a", "https://example.com/m/a"),
        ("https://example.com/m/x/../a", "https://example.com/m/a"),
        ("https://example.com/../m/a", "https://example.com/m/a"),
        ("https://example.com/%2E/m/a", "https://example.com/m/a"),
        ("urn:/a/..//m", "urn:/.//m"),

        // A hexadecimal digit in lower case.
        ("https://example.com/m%2fa", "https://example.com/m%2Fa"),
        ("https://example.com/m?q=%c3%A9", "https://example.com/m?q=%C3%A9"),

        // A percent-encoded unreserved character, in the user information, the host, the path and the query.
        ("https://%75ser@example.com/m", "https://user@example.com/m"),
        ("https://ex%61mple.com/m/a", "https://example.com/m/a"),
        ("https://example.com/m/%61", "https://example.com/m/a"),
        ("https://example.com/m/%7Ea", "https://example.com/m/~a"),
        ("https://example.com/m?%71=1", "https://example.com/m?q=1"),

        // An empty path after an authority.
        ("https://example.com", "https://example.com/"),
        ("https://example.com?q=1", "https://example.com/?q=1"),

        // Several at once, and one with an empty fragment, which stays.
        ("HTTPS://EXAMPLE.com:443/x/../m/%61", "https://example.com/m/a"),
        ("HTTPS://example.com/m/a#", "https://example.com/m/a#"),
    ];

    public static TheoryData<Dialect, string, string> NotNormalizedUrisInEachDialect()
    {
        TheoryData<Dialect, string, string> rows = [];
        foreach (Dialect dialect in AllDialects)
        {
            foreach ((string value, string normalized) in NotNormalizedUris)
            {
                rows.Add(dialect, value, normalized);
            }
        }

        return rows;
    }

    /// <summary>The refusals with every value that leaves the check on. Each names the member, the value and its normalized form.</summary>
    private static void AssertRefusedForItsUri(Func<SchemaRuleBypassOptions, Validator> makeValidator, string value, string normalized, string place, string retrievalUri = Main)
    {
        foreach (SchemaRuleBypassOptions options in new[]
        {
            SchemaRuleBypassOptions.None,
            SchemaRuleBypassOptions.IdentifierWithPointerFragment,
            SchemaRuleBypassOptions.SchemaKeywordInSubschema,
            SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters,
            SchemaRuleBypassOptions.All & ~SchemaRuleBypassOptions.SchemaUriNotNormalized,
        })
        {
            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(makeValidator(options), "{}"));
            Assert.EndsWith(" Correct the schema, or set SchemaRuleBypassOptions.SchemaUriNotNormalized.", exception.Message, StringComparison.Ordinal);
            Assert.Contains($"'{value}'", exception.Message, StringComparison.Ordinal);
            Assert.Contains($"'{normalized}'", exception.Message, StringComparison.Ordinal);
            Assert.Contains(place, exception.Message, StringComparison.Ordinal);
            Assert.Equal(new Uri(retrievalUri), exception.RetrievalUri);
            Assert.Empty(exception.Errors);
        }
    }

    private static Validator WithMetaSchema(SchemaRuleBypassOptions options, string schemaText, string metaSchemaText)
    {
        Validator validator = NewValidator(options, schemaText);
        validator.AddSchema(new Uri(MetaSchemaDocument), metaSchemaText);
        return validator;
    }

    // The value names a custom meta-schema whose identifier is the normalized form.
    [Theory]
    [MemberData(nameof(NotNormalizedUrisInEachDialect))]
    public void A_schema_keyword_that_is_not_normalized_is_refused_where_the_dialect_says_it_must_be(Dialect dialect, string value, string normalized)
    {
        string metaSchemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "{{IdentifierKeyword(dialect)}}": "{{normalized}}" }""";
        string SchemaText(string uri) => $$"""{ "$schema": "{{uri}}", "properties": { "a": { "type": "string" } } }""";
        Validator Make(SchemaRuleBypassOptions options) => WithMetaSchema(options, SchemaText(value), metaSchemaText);

        List<Validator> accepting = [Make(SchemaRuleBypassOptions.SchemaUriNotNormalized), Make(SchemaRuleBypassOptions.All)];
        if (dialect == Dialect.Draft03)
        {
            accepting.Add(Make(SchemaRuleBypassOptions.None));
        }
        else
        {
            AssertRefusedForItsUri(Make, value, normalized, "'/$schema'");
        }

        // The normalized form is accepted with every check on.
        accepting.Add(WithMetaSchema(SchemaRuleBypassOptions.None, SchemaText(normalized), metaSchemaText));
        foreach (Validator validator in accepting)
        {
            AssertValid(validator, """{ "a": "text" }""");
            AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/type");
        }
    }

    // Dot segments written as they are go before percent-encoded ones are decoded. The message must show the URI that the member makes the library read.
    [Fact]
    public void The_normalized_form_in_the_message_names_the_meta_schema_that_the_value_names_with_the_member()
    {
        const string value = "https://example.com/m/%2E%2E/../a";
        Validator Make(SchemaRuleBypassOptions options) => WithMetaSchema(
            options,
            $$"""{ "$schema": "{{value}}", "properties": { "a": { "type": "string" } } }""",
            """{ "$id": "https://example.com/m/a" }""");
        AssertRefusedForItsUri(Make, value, "https://example.com/m/a", "'/$schema'");
        AssertNotValid(Make(SchemaRuleBypassOptions.SchemaUriNotNormalized), """{ "a": 1 }""", "/properties/a/type");
    }

    // The value names the dialect's own meta-schema. The text that counts is the one of the dialect the value names.
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void A_spelling_of_a_built_in_meta_schema_that_is_not_normalized_names_it_only_with_the_member(Dialect dialect)
    {
        string uri = MetaSchemaUris[dialect].TrimEnd('#');
        string[] spellings =
        [
            uri.Replace("http", "HTTP", StringComparison.Ordinal),
            uri.Replace("json-schema.org", "JSON-Schema.org", StringComparison.Ordinal),
            uri.Replace("json-schema.org", uri.StartsWith("https", StringComparison.Ordinal) ? "json-schema.org:443" : "json-schema.org:80", StringComparison.Ordinal),
            uri.Replace("/draft", "/x/../draft", StringComparison.Ordinal),
            uri.Replace("/schema", "/%73chema", StringComparison.Ordinal),
        ];

        // Each dialect reads at least one of these keywords in another way than the other dialects do.
        string SchemaText(string value) => $$"""
            { "$schema": "{{value}}", "properties": { "a": { "type": "string", "divisibleBy": 2, "const": 1, "propertyNames": false, "if": true, "then": false } }, "dependentRequired": { "a": [ "b" ] }, "items": [ false ], "prefixItems": [ false ], "required": [ "c" ] }
            """;
        string SmallSchemaText(string value) => $$"""{ "$schema": "{{value}}", "type": "object", "properties": { "a": { "type": "string" } } }""";
        foreach (string spelling in spellings)
        {
            foreach (string ending in new[] { "", "#" })
            {
                Validator Make(SchemaRuleBypassOptions options) => NewValidator(options, SmallSchemaText(spelling + ending), Dialect.Draft201909);
                foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.SchemaUriNotNormalized, SchemaRuleBypassOptions.All })
                {
                    AssertValid(Make(options), """{ "a": "text" }""");
                    Assert.Equal(
                        Outcome(NewValidator(SchemaRuleBypassOptions.None, SchemaText(uri + ending))),
                        Outcome(NewValidator(options, SchemaText(spelling + ending))));
                }

                if (dialect == Dialect.Draft03)
                {
                    AssertNotValid(Make(SchemaRuleBypassOptions.None), """{ "a": 1 }""", "/properties/a/type");
                }
                else
                {
                    AssertRefusedForItsUri(Make, spelling + ending, uri + ending, "'/$schema'");
                }
            }
        }
    }

    [Fact]
    public void The_URIs_of_the_standard_are_normalized()
    {
        foreach (Dialect dialect in AllDialects)
        {
            foreach (string ending in new[] { "", "#" })
            {
                Validator validator = NewValidator(SchemaRuleBypassOptions.None, $$"""{ "$schema": "{{MetaSchemaUris[dialect].TrimEnd('#') + ending}}", "properties": { "a": { "type": "string" } } }""");
                AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/type");
            }
        }

        foreach ((string version, string[] names) in new[]
        {
            ("2020-12", new[] { "core", "applicator", "unevaluated", "validation", "meta-data", "format-annotation", "format-assertion", "content" }),
            ("2019-09", ["core", "applicator", "validation", "meta-data", "format", "content"]),
        })
        {
            string vocabulary = string.Join(", ", names.Select(name => $"\"https://json-schema.org/draft/{version}/vocab/{name}\": true"));
            string metaSchemaText = $$"""{ "$schema": "https://json-schema.org/draft/{{version}}/schema", "$vocabulary": { {{vocabulary}} } }""";
            Validator validator = WithMetaSchema(SchemaRuleBypassOptions.None, $$"""{ "$schema": "{{MetaSchemaDocument}}", "properties": { "a": { "type": "string" } } }""", metaSchemaText);
            AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/type");
        }
    }

    // What looks unusual and is what normalization gives: another port, a reserved character, a path in upper case, and any fragment.
    [Theory]
    [InlineData("https://example.com:80/m", "https://example.com:80/m")]
    [InlineData("http://example.com:443/m", "http://example.com:443/m")]
    [InlineData("https://example.com/M%2Fa%3A", "https://example.com/M%2Fa%3A")]
    [InlineData("https://example.com//m/", "https://example.com//m/")]
    [InlineData("urn:Example:M", "urn:Example:M")]
    [InlineData("urn:/.//m", "urn:/.//m")]
    [InlineData("https://example.com/m#/%24defs/%6d", "https://example.com/other")]
    public void A_normalized_URI_is_accepted(string value, string identifier)
    {
        // The last row names the meta-schema by a pointer. Normalization leaves a fragment as it is.
        string metaSchemaText = identifier.EndsWith("other", StringComparison.Ordinal)
            ? $$"""{ "$id": "https://example.com/m", "$defs": { "m": { "$id": "{{identifier}}" } } }"""
            : $$"""{ "$id": "{{identifier}}" }""";
        Validator validator = WithMetaSchema(SchemaRuleBypassOptions.None, $$"""{ "$schema": "{{value}}", "properties": { "a": { "type": "string" } } }""", metaSchemaText);
        AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/type");
    }

    // A value that is not a URI with a scheme keeps the refusal it had, with and without the member.
    [Theory]
    [InlineData("\"//EXAMPLE.com/m\"")]
    [InlineData("\"../m\"")]
    [InlineData("\"HTTPS://example.com/a b\"")]
    [InlineData("\"HTTPS://example.com/a%2\"")]
    [InlineData("\"\"")]
    [InlineData("12")]
    public void A_schema_keyword_that_is_not_a_URI_is_refused_for_that(string valueJson)
    {
        foreach (Dialect dialect in AllDialects)
        {
            foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.SchemaUriNotNormalized, SchemaRuleBypassOptions.All })
            {
                AssertRefused(options, $$"""{ "$schema": {{valueJson}} }""", namedMember: null, dialect);
            }
        }
    }

    // A $schema that names nothing leaves the schema in the dialect around it, and the text of that dialect counts.
    [Fact]
    public void A_URI_that_is_not_normalized_and_names_nothing_follows_the_dialect_the_schema_falls_back_to()
    {
        const string schemaText = """{ "$schema": "HTTPS://example.com/not-added" }""";
        foreach (Dialect dialect in DialectsThatRequireANormalizedUri)
        {
            AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaUriNotNormalized, dialect);
            Assert.Throws<UnresolvableReferenceException>(() => Evaluate(NewValidator(SchemaRuleBypassOptions.SchemaUriNotNormalized, schemaText, dialect), "{}"));
        }

        Assert.Throws<UnresolvableReferenceException>(() => Evaluate(NewValidator(SchemaRuleBypassOptions.None, schemaText, Dialect.Draft03), "{}"));

        // In a resource that evaluation does not reach, a $schema that names nothing does not throw. The check of the URI does, because it holds for a whole document.
        const string notReached = """{ "$defs": { "s": { "$id": "s", "$schema": "HTTPS://example.com/not-added" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, notReached, SchemaRuleBypassOptions.SchemaUriNotNormalized);
        AssertValid(NewValidator(SchemaRuleBypassOptions.SchemaUriNotNormalized, notReached), "{}");
    }

    // The $schema of an embedded resource is read too, reached or not, and the dialect it names decides, not the one around it.
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void The_schema_keyword_of_an_embedded_resource_follows_the_same_rule(Dialect dialect)
    {
        string value = MetaSchemaUris[dialect].Replace("http", "HTTP", StringComparison.Ordinal);
        foreach (string reference in new[] { "", "\"properties\": { \"a\": { \"$ref\": \"s\" } }, " })
        {
            string schemaText = $$"""{ {{reference}}"$defs": { "s": { "$id": "s", "$schema": "{{value}}", "type": "string" } } }""";
            Validator Make(SchemaRuleBypassOptions options) => NewValidator(options, schemaText);
            if (dialect == Dialect.Draft03)
            {
                AssertValid(Make(SchemaRuleBypassOptions.None), """{ "a": "text" }""");
            }
            else
            {
                AssertRefusedForItsUri(Make, value, MetaSchemaUris[dialect], "'/$defs/s/$schema'");
            }

            AssertValid(Make(SchemaRuleBypassOptions.SchemaUriNotNormalized), """{ "a": "text" }""");
            Assert.Equal(reference.Length == 0, Evaluate(Make(SchemaRuleBypassOptions.SchemaUriNotNormalized), """{ "a": 1 }""").Valid);
        }

        // In a draft-03 document an embedded resource of a dialect with the rule is refused.
        if (dialect != Dialect.Draft03)
        {
            string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[Dialect.Draft03]}}", "properties": { "a": { "id": "s", "$schema": "{{value}}" } } }""";
            AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaUriNotNormalized);
            AssertValid(NewValidator(SchemaRuleBypassOptions.SchemaUriNotNormalized, schemaText), """{ "a": "text" }""");
        }
    }

    // A $schema that SchemaKeywordInSubschema makes the library ignore is not read, so it is not checked. Without that member it is refused for its place.
    [Fact]
    public void A_schema_keyword_at_a_place_that_does_not_allow_one_is_not_checked()
    {
        foreach (Dialect dialect in AllDialects)
        {
            string schemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$schema": "{{MetaSchemaUris[dialect].Replace("http", "HTTP", StringComparison.Ordinal)}}", "type": "string" } } }""";
            AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
            AssertRefused(SchemaRuleBypassOptions.SchemaUriNotNormalized, schemaText, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
            AssertNotValid(NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, schemaText), """{ "a": 1 }""", "/properties/a/type");
        }
    }

    public static TheoryData<string, string, string> NotNormalizedVocabularyNames()
    {
        TheoryData<string, string, string> rows = [];
        foreach (string version in new[] { "2020-12", "2019-09" })
        {
            foreach ((string value, string normalized) in NotNormalizedUris)
            {
                rows.Add(version, value, normalized);
            }
        }

        return rows;
    }

    // The vocabulary is one the library does not have, listed with false, so with the member it changes nothing.
    [Theory]
    [MemberData(nameof(NotNormalizedVocabularyNames))]
    public void A_vocabulary_URI_that_is_not_normalized_is_refused(string version, string value, string normalized)
    {
        string metaSchemaText = $$"""
            {
              "$schema": "https://json-schema.org/draft/{{version}}/schema",
              "$vocabulary": {
                "https://json-schema.org/draft/{{version}}/vocab/core": true,
                "{{value}}": false,
                "https://json-schema.org/draft/{{version}}/vocab/applicator": true,
                "https://json-schema.org/draft/{{version}}/vocab/validation": true
              }
            }
            """;
        const string schemaText = $$"""{ "$schema": "{{MetaSchemaDocument}}", "properties": { "a": { "type": "string" } } }""";

        // As for every refusal of a $vocabulary, the exception is for the document that uses the meta-schema, and names the meta-schema.
        AssertRefusedForItsUri(options => WithMetaSchema(options, schemaText, metaSchemaText), value, normalized, $"'{MetaSchemaDocument}'");
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.SchemaUriNotNormalized, SchemaRuleBypassOptions.All })
        {
            AssertValid(WithMetaSchema(options, schemaText, metaSchemaText), """{ "a": "text" }""");
            AssertNotValid(WithMetaSchema(options, schemaText, metaSchemaText), """{ "a": 1 }""", "/properties/a/type");
        }

        // Section 8.1.2: $vocabulary is ignored in a document that is not processed as a meta-schema.
        Assert.True(Evaluate(WithMetaSchema(SchemaRuleBypassOptions.None, "true", metaSchemaText), "1", MetaSchemaDocument).Valid);
    }

    [Theory]
    [InlineData("2020-12")]
    [InlineData("2019-09")]
    public void A_spelling_of_a_vocabulary_the_library_has_that_is_not_normalized_names_it_only_with_the_member(string version)
    {
        string MetaSchemaText(string core, string validation) => $$"""
            { "$schema": "https://json-schema.org/draft/{{version}}/schema", "$vocabulary": { "{{core}}": true, "https://json-schema.org/draft/{{version}}/vocab/applicator": true, "{{validation}}": true } }
            """;
        const string schemaText = $$"""{ "$schema": "{{MetaSchemaDocument}}", "properties": { "a": { "type": "string" } } }""";
        string core = $"https://json-schema.org/draft/{version}/vocab/core";
        string validation = $"https://json-schema.org/draft/{version}/vocab/validation";
        foreach ((string value, string normalized, string metaSchemaText) in new[]
        {
            ($"https://json-schema.org:443/draft/{version}/vocab/core", core, MetaSchemaText($"https://json-schema.org:443/draft/{version}/vocab/core", validation)),
            ($"https://json-schema.org/draft/{version}/vocab/%76alidation", validation, MetaSchemaText(core, $"https://json-schema.org/draft/{version}/vocab/%76alidation")),
        })
        {
            AssertRefusedForItsUri(options => WithMetaSchema(options, schemaText, metaSchemaText), value, normalized, $"'{MetaSchemaDocument}'");
            AssertNotValid(WithMetaSchema(SchemaRuleBypassOptions.SchemaUriNotNormalized, schemaText, metaSchemaText), """{ "a": 1 }""", "/properties/a/type");
        }

        // A $vocabulary with another problem, which the member does not cover, is refused for that one.
        foreach (string broken in new[]
        {
            MetaSchemaText(core, "HTTPS://example.com/not-known"),
            MetaSchemaText(core, "vocab"),
            MetaSchemaText(validation, "HTTPS://example.com/%61").Replace("%61\": true", "%61\": false", StringComparison.Ordinal),
        })
        {
            foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.All })
            {
                InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(WithMetaSchema(options, schemaText, broken), "{}"));
                Assert.DoesNotContain(MemberPrefix, exception.Message, StringComparison.Ordinal);
            }
        }
    }

    // $vocabulary is a keyword of 2020-12 and 2019-09 only.
    [Theory]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void In_the_other_dialects_a_vocabulary_URI_is_not_read(Dialect dialect)
    {
        string metaSchemaText = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "$vocabulary": { "HTTPS://example.com/v": true } }""";
        Validator validator = WithMetaSchema(SchemaRuleBypassOptions.None, $$"""{ "$schema": "{{MetaSchemaDocument}}", "properties": { "a": { "type": "string" } } }""", metaSchemaText);
        AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/type");
    }

    // No order of the calls to AddSchema or of the members of an object changes the result. The instance is {}.

    private const string ValidOutcome = "valid";

    private const string NotValidOutcome = "not valid";

    /// <summary>
    /// The result with None, the result with the member, and the documents as name, text, name, text. The retrieval URIs are
    /// https://example.com/ and the name, and "d" is evaluated. For an InvalidSchemaException, the document its RetrievalUri names follows.
    /// </summary>
    public static TheoryData<string, string, string[]> SetsWithAUriThatIsNotNormalized()
    {
        const string notNormalized = """{ "$schema": "HTTPS://json-schema.org/draft/2020-12/schema", "$ref": "missing" }""";

        // Refused, because its $schema names a resource that is found only inside itself.
        const string refusedByTheRule = """{ "$schema": "https://example.com/q", "$defs": { "x": { "$id": "q" } } }""";
        const string invalid = nameof(InvalidSchemaException);
        const string unresolvable = nameof(UnresolvableReferenceException);
        return new()
        {
            // The document is refused when the walk first comes to it, before any reference in it is followed.
            { $"{invalid} z", unresolvable, ["d", """{ "$ref": "z" }""", "z", notNormalized] },
            { $"{invalid} z", unresolvable, ["d", """{ "allOf": [ { "$ref": "z" }, { "$ref": "a" } ] }""", "a", """{ "$ref": "missing" }""", "z", notNormalized] },
            { unresolvable, unresolvable, ["d", """{ "allOf": [ { "$ref": "a" }, { "$ref": "z" } ] }""", "a", """{ "$ref": "missing" }""", "z", notNormalized] },

            // Two refused documents: the one the walk comes to first, which the ordinal order of the names "p" and "r" decides.
            { $"{invalid} a", $"{invalid} a", ["d", """{ "properties": { "p": { "$ref": "a" }, "r": { "$ref": "z" } } }""", "a", refusedByTheRule, "z", notNormalized] },
            { $"{invalid} z", unresolvable, ["d", """{ "properties": { "p": { "$ref": "z" }, "r": { "$ref": "a" } } }""", "a", refusedByTheRule, "z", notNormalized] },

            // A schema that its meta-schema refuses is found only after the whole walk.
            { $"{invalid} z", $"{invalid} a", ["d", """{ "properties": { "p": { "$ref": "a" }, "r": { "$ref": "z" } } }""", "a", """{ "type": 42 }""", "z", """{ "$schema": "HTTPS://json-schema.org/draft/2020-12/schema" }"""] },

            // Two schemas that claim one URI come before everything.
            { $"{invalid} a", $"{invalid} a", ["d", """{ "$ref": "z" }""", "a", """{ "$defs": { "p": { "$id": "w" }, "r": { "$id": "w" } } }""", "z", notNormalized] },

            // A meta-schema whose own $schema is not normalized is refused before it is loaded.
            { $"{invalid} m", unresolvable, ["d", """{ "$schema": "https://example.com/m" }""", "m", notNormalized] },

            // The dialect the value names decides, and another document gives it.
            { $"{invalid} d", ValidOutcome, ["d", """{ "$schema": "HTTPS://example.com/m", "title": "t" }""", "m", """{ "$schema": "http://json-schema.org/draft-07/schema#", "title": "t" }"""] },
            { ValidOutcome, ValidOutcome, ["d", """{ "$schema": "HTTPS://example.com/m", "title": "t" }""", "m", """{ "$schema": "http://json-schema.org/draft-03/schema#", "title": "t" }"""] },

            // The normalized spelling is the $id of another document. With the member, "required" is read as 2020-12 reads it.
            { $"{invalid} d", NotValidOutcome, ["d", """{ "$schema": "https://EXAMPLE.com/named", "required": [ "a" ] }""", "m", """{ "$id": "https://example.com/named", "$anchor": "n" }""", "z", "{}"] },

            // A member name of $vocabulary: thrown when "d" is checked against "m", after the walk and before "a" is checked.
            {
                $"{invalid} d",
                $"{invalid} a",
                ["d", """{ "$schema": "https://example.com/m", "properties": { "p": { "$ref": "a" } } }""",
                 "a", """{ "type": 42 }""",
                 "m", """{ "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true, "https://json-schema.org/draft/2020-12/vocab/applicator": true, "HTTPS://example.com/v": false } }"""]
            },
            {
                $"{invalid} z",
                unresolvable,
                ["d", """{ "$schema": "https://example.com/m", "$ref": "z" }""",
                 "m", """{ "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true, "HTTPS://example.com/v": false } }""",
                 "z", notNormalized]
            },
        };
    }

    [Theory]
    [MemberData(nameof(SetsWithAUriThatIsNotNormalized))]
    public void Every_order_of_the_documents_and_of_the_members_gives_the_same_result(string withNone, string withMember, string[] documents)
    {
        (string Name, IReadOnlyList<string> Texts)[] sets = [.. documents.Chunk(2).Select(pair => (pair[0], EveryMemberOrder(Parse(pair[1]))))];
        int orders = 0;
        foreach (IReadOnlyList<(string Name, IReadOnlyList<string> Texts)> added in Permutations(sets))
        {
            foreach (IReadOnlyList<string> texts in Combinations([.. added.Select(document => document.Texts)]))
            {
                foreach ((SchemaRuleBypassOptions options, string expected) in new[] { (SchemaRuleBypassOptions.None, withNone), (SchemaRuleBypassOptions.SchemaUriNotNormalized, withMember) })
                {
                    Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = options });
                    for (int index = 0; index < added.Count; index++)
                    {
                        validator.AddSchema(new Uri("https://example.com/" + added[index].Name), texts[index]);
                    }

                    // The second call must give what the first gave.
                    Assert.Equal(expected, OrderOutcome(validator));
                    Assert.Equal(expected, OrderOutcome(validator));
                }

                orders++;
            }
        }

        output.WriteLine($"{orders} orders.");
    }

    private static string OrderOutcome(Validator validator)
    {
        try
        {
            return Evaluate(validator, "{}", "https://example.com/d").Valid ? ValidOutcome : NotValidOutcome;
        }
        catch (InvalidSchemaException exception)
        {
            return $"{nameof(InvalidSchemaException)} {exception.RetrievalUri.AbsolutePath.TrimStart('/')}";
        }
        catch (UnresolvableReferenceException)
        {
            return nameof(UnresolvableReferenceException);
        }
    }

    /// <summary>The JSON text of a value in every order of the members of every object in it.</summary>
    private static IReadOnlyList<string> EveryMemberOrder(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                IReadOnlyList<string>[] members = [.. value.EnumerateObject().Select(member => (IReadOnlyList<string>)[.. EveryMemberOrder(member.Value).Select(text => $"{Json(member.Name)}:{text}")])];
                return [.. Permutations(members).SelectMany(Combinations).Select(texts => "{" + string.Join(",", texts) + "}")];

            case JsonValueKind.Array:
                return [.. Combinations([.. value.EnumerateArray().Select(EveryMemberOrder)]).Select(texts => "[" + string.Join(",", texts) + "]")];

            default:
                return [value.GetRawText()];
        }
    }

    private static IEnumerable<IReadOnlyList<T>> Permutations<T>(IReadOnlyList<T> items)
    {
        if (items.Count == 0)
        {
            return [[]];
        }

        return items.SelectMany((item, index) => Permutations<T>([.. items.Take(index), .. items.Skip(index + 1)]).Select(rest => (IReadOnlyList<T>)[item, .. rest]));
    }

    /// <summary>Every way to take one text from each list.</summary>
    private static IEnumerable<IReadOnlyList<string>> Combinations(IReadOnlyList<IReadOnlyList<string>> lists)
    {
        IEnumerable<IReadOnlyList<string>> result = [[]];
        foreach (IReadOnlyList<string> list in lists)
        {
            result = result.SelectMany(start => list.Select(text => (IReadOnlyList<string>)[.. start, text]));
        }

        return result;
    }

    // A resource whose $schema names something found only inside it is refused for that also when its $schema is not normalized, because the member would not let it through.
    [Fact]
    public void A_refusal_that_no_member_covers_is_reported_before_the_one_for_the_URI()
    {
        const string schemaText = """{ "$schema": "HTTPS://example.com/q", "$defs": { "x": { "$id": "q" } } }""";
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, namedMember: null);
        AssertRefused(SchemaRuleBypassOptions.All, schemaText, namedMember: null);
    }

    // The loader keeps what it finds about a meta-schema, so the check of $vocabulary is run in both orders too. The one for $schema is in SmallestSchemas.
    [Fact]
    public void Validators_with_and_without_the_member_do_not_affect_each_other_through_a_vocabulary()
    {
        const string schemaText = $$"""{ "$schema": "{{MetaSchemaDocument}}", "properties": { "a": { "type": "string" } } }""";
        const string metaSchemaText = """{ "$vocabulary": { "HTTPS://json-schema.org/draft/2020-12/vocab/core": true, "https://json-schema.org/draft/2020-12/vocab/applicator": true, "https://json-schema.org/draft/2020-12/vocab/validation": true } }""";
        SchemaRuleBypassOptions[] both = [SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.SchemaUriNotNormalized];
        foreach (SchemaRuleBypassOptions[] order in new[] { both, [both[1], both[0]] })
        {
            Validator[] validators = [.. order.Select(options => WithMetaSchema(options, schemaText, metaSchemaText))];
            for (int call = 0; call < 4; call++)
            {
                string expected = order[call % 2] == SchemaRuleBypassOptions.None ? nameof(InvalidSchemaException) : "False";
                Assert.StartsWith(expected, Outcome(validators[call % 2]), StringComparison.Ordinal);
            }
        }
    }

    // A reference into a built-in meta-schema that is not at a schema location gives the validator an index of its own, which it builds with its own options.
    [Fact]
    public void The_check_of_the_URI_holds_for_a_validator_with_an_index_of_the_meta_schemas_of_its_own()
    {
        string SchemaText(string value) => $$"""{ "$schema": "{{value}}", "properties": { "a": { "type": "string" }, "b": { "$ref": "https://json-schema.org/draft/2020-12/schema#/$vocabulary" } } }""";
        const string value = "HTTPS://json-schema.org/draft/2020-12/schema";
        AssertNotValid(NewValidator(SchemaRuleBypassOptions.None, SchemaText(MetaSchemaUris[Dialect.Draft202012])), """{ "a": 1 }""", "/properties/a/type");
        AssertNotValid(NewValidator(SchemaRuleBypassOptions.SchemaUriNotNormalized, SchemaText(value)), """{ "a": 1 }""", "/properties/a/type");
        AssertRefused(SchemaRuleBypassOptions.None, SchemaText(value), SchemaRuleBypassOptions.SchemaUriNotNormalized);
    }

    // Reduced copies of the three shapes found in public schemas, in the files' own dialects.

    [Fact]
    public void A_draft_07_schema_whose_properties_have_their_own_pointers_as_identifiers_loads()
    {
        const string schemaText = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "type": "object",
              "required": [ "blobs" ],
              "properties": {
                "blobs": {
                  "$id": "#/properties/blobs",
                  "type": "array",
                  "items": { "$id": "#/properties/blobs/items", "type": "string", "pattern": "^[a-z]+$" }
                },
                "size": { "$id": "#/properties/size", "type": "integer" },

                "copied": { "$id": "#/properties/size", "type": "boolean" }
              }
            }
            """;
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.IdentifierWithPointerFragment);
        Validator validator = NewValidator(SchemaRuleBypassOptions.IdentifierWithPointerFragment, schemaText);
        AssertValid(validator, """{ "blobs": [ "a", "b" ], "size": 1, "copied": true }""");
        AssertNotValid(validator, """{ "blobs": [ "a", "B" ] }""", "/properties/blobs/items/pattern");
        AssertNotValid(validator, """{ "blobs": [], "copied": 1 }""", "/properties/copied/type");
    }

    [Fact]
    public void A_draft_07_schema_with_the_schema_keyword_inside_allOf_loads()
    {
        const string schemaText = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "allOf": [
                { "$schema": "http://json-schema.org/draft-07/schema#", "type": "object", "properties": { "name": { "type": "string" } } },
                { "$schema": "http://json-schema.org/draft-07/schema#", "required": [ "name" ] }
              ]
            }
            """;
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.SchemaKeywordInSubschema);
        Validator validator = NewValidator(SchemaRuleBypassOptions.SchemaKeywordInSubschema, schemaText);
        AssertValid(validator, """{ "name": "text" }""");
        AssertNotValid(validator, """{ "name": 1 }""", "/allOf/0/properties/name/type");
        AssertNotValid(validator, "{}", "/allOf/1/required");
    }

    [Fact]
    public void A_2019_09_schema_with_the_names_of_generic_types_in_its_references_loads()
    {
        const string schemaText = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "type": "object",
              "properties": {
                "path": { "$ref": "#/definitions/core::option::Option<std::path::PathBuf>" },
                "names": { "$ref": "#/definitions/alloc::vec::Vec<alloc::string::String>" }
              },
              "definitions": {
                "core::option::Option<std::path::PathBuf>": { "type": [ "string", "null" ] },
                "alloc::vec::Vec<alloc::string::String>": { "type": "array", "items": { "type": "string" } }
              }
            }
            """;
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters);
        Validator validator = NewValidator(SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters, schemaText);
        AssertValid(validator, """{ "path": null, "names": [ "a" ] }""");
        AssertNotValid(validator, """{ "path": 1 }""", "/properties/path/$ref/type");
        AssertNotValid(validator, """{ "names": [ 1 ] }""", "/properties/names/$ref/items/type");
    }

    // No value changes a result for a schema that loads with None.

    /// <summary>Each dialect with the number of official validation tests, required and optional, as <see cref="OutputFormatCrossCheckTests.Dialects"/> has them.</summary>
    [Theory]
    [MemberData(nameof(OutputFormatCrossCheckTests.Dialects), MemberType = typeof(OutputFormatCrossCheckTests))]
    public void Every_official_test_gives_the_same_result_with_every_bypass(Dialect dialect, int expectedTests)
    {
        int compared = 0;
        List<string> failures = [];
        foreach (string folder in new[] { OfficialTestSuite.RequiredFolder, OfficialTestSuite.OptionalFolder })
        {
            foreach (OfficialTest officialTest in OfficialTestSuite.GetTests(folder, OfficialTestSuite.VersionOf(dialect)))
            {
                JsonElement testCase = OfficialTestSuite.GetTestCases(officialTest.Folder, officialTest.File)[officialTest.TestCaseIndex];
                JsonElement instance = testCase.GetProperty("tests")[officialTest.TestIndex].GetProperty("data");
                string strict = OfficialOutcome(testCase, instance, dialect, SchemaRuleBypassOptions.None);
                string bypassed = OfficialOutcome(testCase, instance, dialect, SchemaRuleBypassOptions.All);
                if (strict != bypassed)
                {
                    failures.Add($"{officialTest}:\n{strict}\n{bypassed}");
                }

                compared++;
            }
        }

        output.WriteLine($"{dialect}: {compared} official tests compared.");
        Assert.Equal(expectedTests, compared);
        Assert.True(failures.Count == 0, $"{failures.Count} differences in {dialect}. The first:\n{string.Join("\n", failures.Take(MostFailuresShown))}");
    }

    /// <summary>Everything the two-argument call and the call with Basic give, as text. An exception from either fails the test.</summary>
    private static string OfficialOutcome(JsonElement testCase, JsonElement instance, Dialect dialect, SchemaRuleBypassOptions options)
    {
        Validator validator = new(new ValidatorOptions
        {
            DefaultDialect = dialect,
            AssertFormat = OfficialTestRunner.GetAssertFormat(testCase),
            SchemaRuleBypassOptions = options,
        });
        if (testCase.TryGetProperty("externalSchemas", out JsonElement externalSchemas))
        {
            foreach (JsonProperty externalSchema in externalSchemas.EnumerateObject())
            {
                validator.AddSchema(new Uri(externalSchema.Name, UriKind.Absolute), externalSchema.Value);
            }
        }

        Uri schemaUri = OfficialTestRunner.TestCaseSchemaRetrievalUri;
        validator.AddSchema(schemaUri, testCase.GetProperty("schema"));
        return Describe(validator.Evaluate(schemaUri, instance)) + "\n" + Describe(validator.Evaluate(schemaUri, instance, OutputFormat.Basic));
    }

    private static string Describe(EvaluationResult result)
    {
        return result.Valid + string.Concat(result.Errors.Concat(result.Annotations).Select(unit =>
            $"\n{unit.Valid} | {unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error} | {unit.Annotation?.GetRawText()}"));
    }

    // Two validators with different values do not affect each other, though they share the built-in meta-schemas.

    [Fact]
    public void Validators_with_different_values_give_the_results_they_give_alone_in_either_order()
    {
        string[] schemas = [.. SmallestSchemas().Select(row => (string)row[1])];
        string[] Outcomes(SchemaRuleBypassOptions options) => [.. schemas.Select(schemaText => Outcome(NewValidator(options, schemaText)))];

        string[] strict = Outcomes(SchemaRuleBypassOptions.None);
        string[] bypassed = Outcomes(SchemaRuleBypassOptions.All);
        Assert.All(strict, outcome => Assert.StartsWith(nameof(InvalidSchemaException), outcome, StringComparison.Ordinal));
        Assert.All(bypassed, outcome => Assert.StartsWith("False", outcome, StringComparison.Ordinal));
        Assert.Equal(strict, Outcomes(SchemaRuleBypassOptions.None));
        Assert.Equal(bypassed, Outcomes(SchemaRuleBypassOptions.All));

        foreach (string schemaText in schemas)
        {
            // Both are made before either is used, in both orders of making and of the first call.
            int index = Array.IndexOf(schemas, schemaText);
            Validator strictFirst = NewValidator(SchemaRuleBypassOptions.None, schemaText);
            Validator bypassedSecond = NewValidator(SchemaRuleBypassOptions.All, schemaText);
            Assert.Equal(strict[index], Outcome(strictFirst));
            Assert.Equal(bypassed[index], Outcome(bypassedSecond));
            Assert.Equal(strict[index], Outcome(strictFirst));

            Validator bypassedFirst = NewValidator(SchemaRuleBypassOptions.All, schemaText);
            Validator strictSecond = NewValidator(SchemaRuleBypassOptions.None, schemaText);
            Assert.Equal(bypassed[index], Outcome(bypassedFirst));
            Assert.Equal(strict[index], Outcome(strictSecond));
            Assert.Equal(bypassed[index], Outcome(bypassedFirst));
        }
    }

    private static string Outcome(Validator validator)
    {
        try
        {
            return Describe(Evaluate(validator, """{ "a": 1 }"""));
        }
        catch (InvalidSchemaException exception)
        {
            return nameof(InvalidSchemaException) + "\n" + exception.Message;
        }
    }

    // A reference into a built-in meta-schema that is not at a schema location gives the validator an index of its own.
    [Fact]
    public void The_option_holds_for_a_validator_with_an_index_of_the_meta_schemas_of_its_own()
    {
        const string schemaText = """
            {
              "properties": {
                "a": { "$ref": "#/$defs/s<t>" },
                "b": { "$ref": "https://json-schema.org/draft/2020-12/schema#/$vocabulary" }
              },
              "$defs": { "s<t>": { "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "string" } }
            }
            """;
        Validator validator = NewValidator(SchemaRuleBypassOptions.All, schemaText);
        AssertValid(validator, """{ "a": "text", "b": 1 }""");
        AssertNotValid(validator, """{ "a": 1 }""", "/properties/a/$ref/type");
        AssertRefused(SchemaRuleBypassOptions.None, schemaText, SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters);
    }

    // A custom meta-schema is a document of the program too, whatever AssertFormat says about how schemas are compiled.
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void The_option_holds_for_a_custom_meta_schema(bool? assertFormat)
    {
        const string metaSchemaText = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "$id": "https://example.com/meta/custom",
              "properties": {
                "title": { "$id": "#/properties/title", "$schema": "http://json-schema.org/draft-07/schema#", "type": "string" },
                "maximum": { "$ref": "#/definitions/n<1>" }
              },
              "definitions": { "n<1>": { "type": "number" } }
            }
            """;

        Validator WithMetaSchema(SchemaRuleBypassOptions options, string schemaText)
        {
            Validator validator = NewValidator(options, schemaText, assertFormat: assertFormat);
            validator.AddSchema(new Uri("https://example.com/meta/custom"), metaSchemaText);
            return validator;
        }

        const string good = """{ "$schema": "https://example.com/meta/custom", "title": "text", "maximum": 1 }""";
        const string bad = """{ "$schema": "https://example.com/meta/custom", "title": 1 }""";
        Assert.Throws<InvalidSchemaException>(() => Evaluate(WithMetaSchema(SchemaRuleBypassOptions.None, good), "1"));
        Validator validator = WithMetaSchema(SchemaRuleBypassOptions.All, good);
        AssertValid(validator, "1");
        AssertNotValid(validator, "2", "/maximum");

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(WithMetaSchema(SchemaRuleBypassOptions.All, bad), "1"));
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/title");
    }

    // The option itself.

    [Fact]
    public void The_members_are_one_bit_each_and_All_is_the_four_together()
    {
        Assert.Equal(SchemaRuleBypassOptions.None, new ValidatorOptions().SchemaRuleBypassOptions);
        Assert.Equal(0, (int)SchemaRuleBypassOptions.None);
        Assert.Equal(
            ["None", "IdentifierWithPointerFragment", "SchemaKeywordInSubschema", "ReferenceWithUnencodedCharacters", "SchemaUriNotNormalized", "All"],
            Enum.GetNames<SchemaRuleBypassOptions>());

        SchemaRuleBypassOptions[] members = [.. BuiltMembers, SchemaRuleBypassOptions.SchemaUriNotNormalized];
        Assert.All(members, member => Assert.True(int.IsPow2((int)member)));
        Assert.Equal(4, members.Distinct().Count());
        Assert.Equal(SchemaRuleBypassOptions.All, members.Aggregate((left, right) => left | right));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void A_value_with_an_unknown_bit_is_refused_when_and_how_an_unknown_dialect_is(int value)
    {
        foreach (ValidatorOptions options in new[]
        {
            new ValidatorOptions { SchemaRuleBypassOptions = (SchemaRuleBypassOptions)value },
            new ValidatorOptions { DefaultDialect = (Dialect)99 },
        })
        {
            Validator validator = new(options);
            validator.AddSchema(new Uri(Main), "true");

            // The checks of the arguments come first, and such a call does not count.
            Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1")));
            validator.AddSchema(new Uri("https://example.com/second.json"), "true");

            Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(validator, "1"));
            Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(validator, "1"));
            Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(new Uri(Main), Parse("1"), OutputFormat.Basic));
            Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/third.json"), "true"));
        }
    }

    /// <summary>A complete example: a schema that breaks two of the rules is refused, and loads when the two members are set.</summary>
    [Fact]
    public void A_schema_that_breaks_two_rules_is_refused_and_loads_with_their_two_members()
    {
        const string schemaText = """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "type": "object",
              "properties": {
                "name": { "$id": "#/properties/name", "type": "string" },
                "path": { "$ref": "#/definitions/Option<Path>" }
              },
              "definitions": {
                "Option<Path>": { "type": [ "string", "null" ] }
              }
            }
            """;

        Uri schemaUri = new("https://example.com/tool.json");
        using JsonDocument instance = JsonDocument.Parse("""{ "name": "a", "path": 1 }""");

        Validator strict = new();
        strict.AddSchema(schemaUri, schemaText);
        string message = "";
        try
        {
            strict.Evaluate(schemaUri, instance.RootElement);
        }
        catch (InvalidSchemaException exception)
        {
            message = exception.Message;
        }

        Validator validator = new(new ValidatorOptions
        {
            SchemaRuleBypassOptions = SchemaRuleBypassOptions.IdentifierWithPointerFragment
                | SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters,
        });
        validator.AddSchema(schemaUri, schemaText);
        EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement);

        Assert.EndsWith("Correct the schema, or set SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters.", message, StringComparison.Ordinal);
        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/properties/path/$ref/type"
            && unit.AbsoluteKeywordLocation == "https://example.com/tool.json#/definitions/Option%3CPath%3E/type"
            && unit.InstanceLocation == "/path");
    }

    // The order of the reasons. These are reported before a $schema URI that is not normalized: two schemas claim one URI or one plain
    // name, or the vocabularies of the resource cannot be known. Every other reason comes after it. Each set is documents under
    // https://example.org/, as name and text, the one to evaluate first.
    private static InvalidSchemaException RefusedSet(SchemaRuleBypassOptions options, string[] documents)
    {
        return Assert.IsType<InvalidSchemaException>(ExceptionOfSet(options, documents));
    }

    private static Exception ExceptionOfSet(SchemaRuleBypassOptions options, string[] documents)
    {
        Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = options });
        for (int index = 0; index < documents.Length; index += 2)
        {
            validator.AddSchema(new Uri("https://example.org/" + documents[index]), documents[index + 1]);
        }

        return Record.Exception(() => validator.Evaluate(new Uri("https://example.org/" + documents[0]), Parse("1")));
    }

    private const string LoopInDraft03 = """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"https://example.org/p","$schema":"https://example.org/zz"}}}""";

    [Theory]
    [InlineData("z", """{"$schema":"HTTPS://example.org/p","$id":"https://example.org/zz"}""", "e", LoopInDraft03)]
    [InlineData("b", """{"$schema":"HTTPS://example.org/u","id":"https://example.org/u","$defs":{"m":{"$schema":"https://json-schema.org/draft/2020-12/schema","$id":"https://example.org/u"}}}""")]
    [InlineData("d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","$defs":{"a":{"$id":"x"},"b":{"$id":"x"}}}""")]
    [InlineData("d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","$defs":{"a":{"$anchor":"x"},"b":{"$anchor":"x"}}}""")]
    public void A_reason_found_before_the_schema_uri_check_is_reported_with_and_without_the_member(params string[] documents)
    {
        string message = RefusedSet(SchemaRuleBypassOptions.None, documents).Message;

        Assert.DoesNotContain(MemberPrefix, message, StringComparison.Ordinal);
        Assert.Equal(message, RefusedSet(SchemaRuleBypassOptions.SchemaUriNotNormalized, documents).Message);
    }

    [Theory]
    [InlineData(typeof(UnresolvableReferenceException), "d", """{"$schema":"HTTPS://example.org/none"}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://example.org/m#/$defs/a"}""", "m", """{"$defs":{"a":{}}}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://example.org/zz"}""", "e", LoopInDraft03, "z", """{"$schema":"https://example.org/p","$id":"https://example.org/zz"}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://example.org/m"}""", "m", """{"$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/applicator":true}}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://example.org/m"}""", "m", """{"$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true,"https://example.org/v":true}}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","type":7}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","pattern":"("}""")]
    [InlineData(typeof(UnresolvableReferenceException), "d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","$ref":"none"}""")]
    [InlineData(typeof(InvalidSchemaException), "d", """{"$schema":"HTTPS://json-schema.org/draft/2020-12/schema","$defs":{"q":{"$id":"https://example.org/zz","$schema":"https://example.org/p"}}}""", "e", LoopInDraft03)]
    public void A_reason_found_after_the_schema_uri_check_is_reported_only_once_the_member_is_set(Type next, params string[] documents)
    {
        Assert.EndsWith("set SchemaRuleBypassOptions.SchemaUriNotNormalized.", RefusedSet(SchemaRuleBypassOptions.None, documents).Message, StringComparison.Ordinal);

        Exception exception = ExceptionOfSet(SchemaRuleBypassOptions.SchemaUriNotNormalized, documents);
        Assert.IsType(next, exception);
        Assert.DoesNotContain(MemberPrefix, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"HTTPS://json-schema.org/draft/2020-12/vocab/applicator":true}""")]
    [InlineData("""{"HTTPS://json-schema.org/draft/2020-12/vocab/applicator":true,"https://json-schema.org/draft/2020-12/vocab/core":false}""")]
    [InlineData("""{"HTTPS://json-schema.org/draft/2020-12/vocab/applicator":true,"https://json-schema.org/draft/2020-12/vocab/core":true,"https://example.org/v":true}""")]
    [InlineData("""{"HTTPS://example.org/v":true,"https://json-schema.org/draft/2020-12/vocab/core":true}""")]
    [InlineData("""{"HTTPS://json-schema.org/draft/2020-12/vocab/applicator":true,"https://json-schema.org/draft/2020-12/vocab/core":1}""")]
    [InlineData("""{"HTTPS://json-schema.org/draft/2020-12/vocab/applicator":true,"https://json-schema.org/draft/2020-12/vocab/core":true,"v":true}""")]
    public void Another_problem_of_a_vocabulary_is_reported_before_a_member_name_that_is_not_normalized(string vocabulary)
    {
        string[] documents = ["d", """{"$schema":"https://example.org/m"}""", "m", $$"""{"$vocabulary":{{vocabulary}}}"""];

        Assert.DoesNotContain(MemberPrefix, RefusedSet(SchemaRuleBypassOptions.None, documents).Message, StringComparison.Ordinal);
        Assert.DoesNotContain(MemberPrefix, RefusedSet(SchemaRuleBypassOptions.SchemaUriNotNormalized, documents).Message, StringComparison.Ordinal);
    }

    // The check against the standard meta-schema does not look inside
    // an unknown keyword, so there the library's own check is the only one.
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    public void Under_the_standard_meta_schema_the_pointer_fragment_member_works_for_a_schema_reached_only_by_a_pointer(Dialect dialect)
    {
        string SchemaText(string identifier) => $$"""
            { "$schema": "{{MetaSchemaUris[dialect]}}", "$ref": "#/extra", "extra": { "$id": "{{identifier}}", "type": "integer" } }
            """;

        InvalidSchemaException refused = Assert.Throws<InvalidSchemaException>(() => Evaluate(NewValidator(SchemaRuleBypassOptions.None, SchemaText("#/bad")), "1"));
        Assert.EndsWith("set SchemaRuleBypassOptions.IdentifierWithPointerFragment.", refused.Message, StringComparison.Ordinal);
        Validator validator = NewValidator(SchemaRuleBypassOptions.IdentifierWithPointerFragment, SchemaText("#/bad"));
        AssertValid(validator, "1");
        AssertNotValid(validator, "\"x\"", "/$ref/type");

        // The "/" must be written as itself.
        foreach (SchemaRuleBypassOptions options in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.IdentifierWithPointerFragment })
        {
            InvalidSchemaException encoded = Assert.Throws<InvalidSchemaException>(() => Evaluate(NewValidator(options, SchemaText("#%2Fa")), "1"));
            Assert.DoesNotContain(MemberPrefix, encoded.Message, StringComparison.Ordinal);
        }
    }
}
