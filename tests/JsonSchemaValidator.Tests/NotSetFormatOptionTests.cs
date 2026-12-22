using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The three values of <see cref="ValidatorOptions.AssertFormat"/>, by section 7.2 of the JSON Schema Validation standard for
/// 2019-09. Where <c>format</c> is a keyword, true checks it and false does not. When the option is not set, section 7.2.2
/// decides: "The assertion evaluation behavior when the option is not explicitly specified depends on the vocabulary
/// declaration's boolean value."
/// </summary>
public class NotSetFormatOptionTests
{
    private const string Matches = "matches";

    private const string DoesNotMatch = "does not match";

    private const string UnknownName = "unknown name";

    private const string StandardMetaSchema = "https://json-schema.org/draft/2019-09/schema";

    private const string FormatTrue = "https://example.com/meta/format-true";

    private const string FormatFalse = "https://example.com/meta/format-false";

    private const string FormatNotListed = "https://example.com/meta/format-not-listed";

    private const string NoVocabularyKeyword = "https://example.com/meta/no-vocabulary-keyword";

    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(bool? assertFormat, Dialect defaultDialect = Dialect.Draft202012)
    {
        return new Validator(new ValidatorOptions { AssertFormat = assertFormat, DefaultDialect = defaultDialect });
    }

    /// <summary>A 2019-09 meta-schema. The members are written after its <c>$id</c>.</summary>
    private static string MetaSchema201909(string uri, string members)
    {
        return $$"""
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "$id": "{{uri}}",
              {{members}}
              "$recursiveAnchor": true,
              "$ref": "https://json-schema.org/draft/2019-09/schema"
            }
            """;
    }

    private static string VocabularyMember(string formatMember)
    {
        return $$"""
            "$vocabulary": {
              "https://json-schema.org/draft/2019-09/vocab/core": true,
              "https://json-schema.org/draft/2019-09/vocab/applicator": true,
              "https://json-schema.org/draft/2019-09/vocab/validation": true{{formatMember}}
            },
            """;
    }

    private static void AddMetaSchemas201909(Validator validator)
    {
        validator.AddSchema(new Uri(FormatTrue), MetaSchema201909(FormatTrue, VocabularyMember(""", "https://json-schema.org/draft/2019-09/vocab/format": true""")));
        validator.AddSchema(new Uri(FormatFalse), MetaSchema201909(FormatFalse, VocabularyMember(""", "https://json-schema.org/draft/2019-09/vocab/format": false""")));
        validator.AddSchema(new Uri(FormatNotListed), MetaSchema201909(FormatNotListed, VocabularyMember("")));
        validator.AddSchema(new Uri(NoVocabularyKeyword), MetaSchema201909(NoVocabularyKeyword, ""));
    }

    private static void AssertFormatFails(EvaluationResult result, string keywordLocation = "/format")
    {
        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == keywordLocation);
    }

    // The full table for 2019-09. Only a value that does not match can fail, and an unknown name never does: section 7.2.3,
    // "An implementation MUST NOT fail validation or cease processing due to an unknown format attribute."

    [Theory]
    // The standard meta-schema lists the Format vocabulary with false.
    [InlineData(StandardMetaSchema, null, Matches, true)]
    [InlineData(StandardMetaSchema, null, DoesNotMatch, true)]
    [InlineData(StandardMetaSchema, null, UnknownName, true)]
    [InlineData(StandardMetaSchema, false, Matches, true)]
    [InlineData(StandardMetaSchema, false, DoesNotMatch, true)]
    [InlineData(StandardMetaSchema, false, UnknownName, true)]
    [InlineData(StandardMetaSchema, true, Matches, true)]
    [InlineData(StandardMetaSchema, true, DoesNotMatch, false)]
    [InlineData(StandardMetaSchema, true, UnknownName, true)]
    // Listed with true: asserted "unless it is explicitly configured not to do so".
    [InlineData(FormatTrue, null, Matches, true)]
    [InlineData(FormatTrue, null, DoesNotMatch, false)]
    [InlineData(FormatTrue, null, UnknownName, true)]
    [InlineData(FormatTrue, false, Matches, true)]
    [InlineData(FormatTrue, false, DoesNotMatch, true)]
    [InlineData(FormatTrue, false, UnknownName, true)]
    [InlineData(FormatTrue, true, Matches, true)]
    [InlineData(FormatTrue, true, DoesNotMatch, false)]
    [InlineData(FormatTrue, true, UnknownName, true)]
    // Listed with false: "MUST NOT evaluate "format" as an assertion unless it is explicitly configured to do so".
    [InlineData(FormatFalse, null, Matches, true)]
    [InlineData(FormatFalse, null, DoesNotMatch, true)]
    [InlineData(FormatFalse, null, UnknownName, true)]
    [InlineData(FormatFalse, false, Matches, true)]
    [InlineData(FormatFalse, false, DoesNotMatch, true)]
    [InlineData(FormatFalse, false, UnknownName, true)]
    [InlineData(FormatFalse, true, Matches, true)]
    [InlineData(FormatFalse, true, DoesNotMatch, false)]
    [InlineData(FormatFalse, true, UnknownName, true)]
    // Not listed: "format" is not a keyword of the dialect, so no value of the option checks it.
    [InlineData(FormatNotListed, null, Matches, true)]
    [InlineData(FormatNotListed, null, DoesNotMatch, true)]
    [InlineData(FormatNotListed, null, UnknownName, true)]
    [InlineData(FormatNotListed, false, Matches, true)]
    [InlineData(FormatNotListed, false, DoesNotMatch, true)]
    [InlineData(FormatNotListed, false, UnknownName, true)]
    [InlineData(FormatNotListed, true, Matches, true)]
    [InlineData(FormatNotListed, true, DoesNotMatch, true)]
    [InlineData(FormatNotListed, true, UnknownName, true)]
    // No "$vocabulary": section 7.1 takes the vocabulary "as if its URI were present with a value of false".
    [InlineData(NoVocabularyKeyword, null, Matches, true)]
    [InlineData(NoVocabularyKeyword, null, DoesNotMatch, true)]
    [InlineData(NoVocabularyKeyword, null, UnknownName, true)]
    [InlineData(NoVocabularyKeyword, false, Matches, true)]
    [InlineData(NoVocabularyKeyword, false, DoesNotMatch, true)]
    [InlineData(NoVocabularyKeyword, false, UnknownName, true)]
    [InlineData(NoVocabularyKeyword, true, Matches, true)]
    [InlineData(NoVocabularyKeyword, true, DoesNotMatch, false)]
    [InlineData(NoVocabularyKeyword, true, UnknownName, true)]
    public void Format_in_2019_09_follows_the_option_and_then_the_vocabulary_declaration(string metaSchemaUri, bool? assertFormat, string formatCase, bool expectedValid)
    {
        string formatName = formatCase == UnknownName ? "no-such-format" : "ipv4";
        string instanceJson = formatCase == Matches ? "\"192.168.0.1\"" : "\"not an address\"";
        Validator validator = NewValidator(assertFormat);
        AddMetaSchemas201909(validator);
        validator.AddSchema(SchemaUri, $$"""{ "$schema": "{{metaSchemaUri}}", "format": "{{formatName}}", "type": "string" }""");

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        if (expectedValid)
        {
            Assert.True(result.Valid);
            Assert.Empty(result.Errors);
        }
        else
        {
            AssertFormatFails(result);
        }

        // "type" applies under every one of these meta-schemas, so the schema was evaluated.
        Assert.False(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    // A document root with no "$schema" has the meta-schema of DefaultDialect, which lists the vocabulary with false.

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_2019_09_schema_with_no_schema_keyword_follows_the_standard_meta_schema(bool? assertFormat, bool expectedValid)
    {
        Validator validator = NewValidator(assertFormat, Dialect.Draft201909);
        validator.AddSchema(SchemaUri, """{ "format": "ipv4" }""");

        Assert.Equal(expectedValid, validator.Evaluate(SchemaUri, Parse("\"not an address\"")).Valid);
    }

    // The declaration counts for each schema resource. A resource with no "$schema" has the one of the resource around it.

    [Fact]
    public void When_not_set_each_embedded_resource_follows_its_own_meta_schema()
    {
        Validator validator = NewValidator(null);
        AddMetaSchemas201909(validator);
        validator.AddSchema(SchemaUri, $$"""
            {
              "$schema": "{{FormatTrue}}",
              "properties": {
                "inherits": { "$id": "https://example.com/inherits", "format": "ipv4" },
                "own": { "$id": "https://example.com/own", "$schema": "{{StandardMetaSchema}}", "format": "ipv4" }
              }
            }
            """);

        AssertFormatFails(validator.Evaluate(SchemaUri, Parse("""{ "inherits": "not an address" }""")), "/properties/inherits/format");
        Assert.True(validator.Evaluate(SchemaUri, Parse("""{ "own": "not an address" }""")).Valid);
    }

    // "%66" is "f", so both names are the URI of the Format vocabulary after normalisation. The standard does not say which value
    // counts. In the library one with true is enough, in any order. A vocabulary URI that is not normalized is refused unless
    // SchemaRuleBypassOptions.SchemaUriNotNormalized is set, so the validator sets it.

    [Theory]
    [InlineData("vocab/format", "true", "vocab/%66ormat", "false")]
    [InlineData("vocab/format", "false", "vocab/%66ormat", "true")]
    public void The_format_vocabulary_listed_under_two_spellings_is_declared_true_when_one_is_true(string first, string firstValue, string second, string secondValue)
    {
        const string metaSchemaUri = "https://example.com/meta/two-spellings";
        Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = SchemaRuleBypassOptions.SchemaUriNotNormalized });
        validator.AddSchema(new Uri(metaSchemaUri), MetaSchema201909(metaSchemaUri, VocabularyMember(
            $", \"https://json-schema.org/draft/2019-09/{first}\": {firstValue}, \"https://json-schema.org/draft/2019-09/{second}\": {secondValue}")));
        validator.AddSchema(SchemaUri, $$"""{ "$schema": "{{metaSchemaUri}}", "format": "ipv4" }""");

        AssertFormatFails(validator.Evaluate(SchemaUri, Parse("\"not an address\"")));
    }

    // The other dialects: not set is the same as false.

    [Theory]
    [InlineData(Dialect.Draft202012, "ipv4", null)]
    [InlineData(Dialect.Draft202012, "ipv4", false)]
    [InlineData(Dialect.Draft07, "ipv4", null)]
    [InlineData(Dialect.Draft07, "ipv4", false)]
    [InlineData(Dialect.Draft06, "ipv4", null)]
    [InlineData(Dialect.Draft06, "ipv4", false)]
    [InlineData(Dialect.Draft04, "ipv4", null)]
    [InlineData(Dialect.Draft04, "ipv4", false)]
    [InlineData(Dialect.Draft03, "ip-address", null)]
    [InlineData(Dialect.Draft03, "ip-address", false)]
    public void In_the_other_dialects_not_set_and_false_do_not_check_format(Dialect dialect, string formatName, bool? assertFormat)
    {
        string schemaText = $$"""{ "format": "{{formatName}}" }""";
        Validator validator = NewValidator(assertFormat, dialect);
        validator.AddSchema(SchemaUri, schemaText);
        Assert.True(validator.Evaluate(SchemaUri, Parse("\"not an address\"")).Valid);

        // The dialect knows the format name, so the option does decide.
        Validator asserting = NewValidator(true, dialect);
        asserting.AddSchema(SchemaUri, schemaText);
        AssertFormatFails(asserting.Evaluate(SchemaUri, Parse("\"not an address\"")));
    }

    // In 2020-12 only the Format-Assertion vocabulary makes format assert when the option is not true, whatever its boolean value.

    [Theory]
    [InlineData("format-annotation", "true", "ipv4", null, true)]
    [InlineData("format-annotation", "true", "ipv4", false, true)]
    [InlineData("format-annotation", "true", "no-such-format", null, true)]
    [InlineData("format-assertion", "true", "ipv4", null, false)]
    [InlineData("format-assertion", "true", "ipv4", false, false)]
    [InlineData("format-assertion", "false", "ipv4", null, false)]
    [InlineData("format-assertion", "false", "ipv4", false, false)]
    [InlineData("format-assertion", "true", "no-such-format", null, false)]
    [InlineData("format-assertion", "true", "no-such-format", false, false)]
    public void In_2020_12_not_set_is_the_same_as_false_under_both_format_vocabularies(string vocabulary, string declared, string formatName, bool? assertFormat, bool expectedValid)
    {
        const string metaSchemaUri = "https://example.com/meta/2020-12";
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(new Uri(metaSchemaUri), $$"""
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "{{metaSchemaUri}}",
              "$vocabulary": {
                "https://json-schema.org/draft/2020-12/vocab/core": true,
                "https://json-schema.org/draft/2020-12/vocab/{{vocabulary}}": {{declared}}
              },
              "$dynamicAnchor": "meta",
              "$ref": "https://json-schema.org/draft/2020-12/schema"
            }
            """);
        validator.AddSchema(SchemaUri, $$"""{ "$schema": "{{metaSchemaUri}}", "format": "{{formatName}}" }""");

        Assert.Equal(expectedValid, validator.Evaluate(SchemaUri, Parse("\"not an address\"")).Valid);
    }

    // The check of a schema against its meta-schema. The option counts as not set there, so the meta-schema of the meta-schema
    // decides alone. The meta-schema below puts a format on the member "address" of the schemas that use it.

    private static Validator NewValidatorWithAddressMetaSchema(bool? assertFormat, string metaSchemaOfMetaSchema, string formatName)
    {
        Validator validator = NewValidator(assertFormat);
        AddMetaSchemas201909(validator);
        validator.AddSchema(new Uri("https://example.com/meta/address"), $$"""
            {
              "$schema": "{{metaSchemaOfMetaSchema}}",
              "$id": "https://example.com/meta/address",
              "$vocabulary": { "https://json-schema.org/draft/2019-09/vocab/core": true },
              "$recursiveAnchor": true,
              "properties": { "address": { "format": "{{formatName}}" } }
            }
            """);
        validator.AddSchema(SchemaUri, """{ "$schema": "https://example.com/meta/address", "address": "not an address" }""");
        return validator;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void A_schema_is_refused_when_it_breaks_a_format_of_a_meta_schema_whose_own_meta_schema_declares_format_true(bool? assertFormat)
    {
        Validator validator = NewValidatorWithAddressMetaSchema(assertFormat, FormatTrue, "ipv4");

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.KeywordLocation == "/properties/address/format" && unit.InstanceLocation == "/address");
    }

    [Theory]
    [InlineData(StandardMetaSchema, "ipv4", null)]
    [InlineData(StandardMetaSchema, "ipv4", false)]
    [InlineData(StandardMetaSchema, "ipv4", true)]
    [InlineData(FormatFalse, "ipv4", null)]
    [InlineData(FormatFalse, "ipv4", false)]
    [InlineData(FormatFalse, "ipv4", true)]
    [InlineData(FormatTrue, "no-such-format", null)]
    [InlineData(FormatTrue, "no-such-format", false)]
    [InlineData(FormatTrue, "no-such-format", true)]
    public void A_schema_is_not_refused_when_format_is_declared_false_or_the_format_is_unknown(string metaSchemaOfMetaSchema, string formatName, bool? assertFormat)
    {
        Validator validator = NewValidatorWithAddressMetaSchema(assertFormat, metaSchemaOfMetaSchema, formatName);

        Assert.True(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_option_still_decides_when_the_same_meta_schema_is_evaluated_as_a_schema(bool? assertFormat, bool expectedValid)
    {
        // The same validator uses the document both ways, so the two uses must not share an answer.
        Validator validator = NewValidatorWithAddressMetaSchema(assertFormat, FormatTrue, "ipv4");
        Uri metaSchemaUri = new("https://example.com/meta/address");
        JsonElement instance = Parse("""{ "address": "not an address" }""");

        Assert.Equal(expectedValid, validator.Evaluate(metaSchemaUri, instance).Valid);
        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, instance));
        Assert.Equal(expectedValid, validator.Evaluate(metaSchemaUri, instance).Valid);
    }
}
