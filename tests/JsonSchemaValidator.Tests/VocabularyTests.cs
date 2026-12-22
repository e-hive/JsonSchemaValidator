using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Which vocabularies apply to a schema, by the "$vocabulary" of its meta-schema. The rules come from section 8.1.2
/// of the JSON Schema Core standard for 2020-12.
/// </summary>
public class VocabularyTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    // The same meta-schema as metaschema-no-validation.json in the official test suite: core and applicator only.
    private const string NoValidationMetaSchemaUri = "https://example.com/meta/no-validation";

    private const string NoValidationMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/meta/no-validation",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/applicator": true,
            "https://json-schema.org/draft/2020-12/vocab/core": true
          },
          "$dynamicAnchor": "meta",
          "allOf": [
            { "$ref": "https://json-schema.org/draft/2020-12/meta/applicator" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/core" }
          ]
        }
        """;

    private const string SchemaWithoutValidation = """
        {
          "$schema": "https://example.com/meta/no-validation",
          "type": "object",
          "properties": {
            "badProperty": false,
            "numberProperty": { "minimum": 10 }
          }
        }
        """;

    private static Validator NoValidationValidator()
    {
        Validator validator = new();
        validator.AddSchema(new Uri(NoValidationMetaSchemaUri), NoValidationMetaSchema);
        validator.AddSchema(SchemaUri, SchemaWithoutValidation);
        return validator;
    }

    [Theory]
    [InlineData("""{ "numberProperty": 20 }""")]
    [InlineData("""{ "numberProperty": 1 }""")]
    [InlineData("\"not an object\"")]
    [InlineData("5")]
    public void Keywords_of_a_vocabulary_the_meta_schema_does_not_list_are_not_applied(string instanceJson)
    {
        // "minimum" and "type" are in the validation vocabulary, which the meta-schema does not list.
        EvaluationResult result = NoValidationValidator().Evaluate(SchemaUri, Parse(instanceJson));

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Keywords_of_a_vocabulary_the_meta_schema_lists_are_applied()
    {
        // "properties" is in the applicator vocabulary, which the meta-schema lists.
        EvaluationResult result = NoValidationValidator().Evaluate(SchemaUri, Parse("""{ "badProperty": "text" }"""));

        Assert.False(result.Valid);
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/properties/badProperty"
            && unit.InstanceLocation == "/badProperty"
            && unit.AbsoluteKeywordLocation == Base + "#/properties/badProperty");
    }

    [Theory]
    [InlineData("12", true)]
    [InlineData("5", false)]
    [InlineData("\"text\"", false)]
    public void A_meta_schema_with_no_vocabulary_keyword_uses_every_vocabulary(string instanceJson, bool expectedValid)
    {
        // A meta-schema with no "$vocabulary" uses every vocabulary of its
        // dialect, as section 8.1.2.1 of the Core standard says a validator should.
        Validator validator = new();
        validator.AddSchema(new Uri("https://example.com/meta/no-vocabulary-keyword"), """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/meta/no-vocabulary-keyword",
              "$dynamicAnchor": "meta",
              "$ref": "https://json-schema.org/draft/2020-12/schema"
            }
            """);
        validator.AddSchema(SchemaUri, """{ "$schema": "https://example.com/meta/no-vocabulary-keyword", "type": "integer", "minimum": 10 }""");

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(expectedValid, result.Valid);
    }

    [Theory]
    [InlineData("\"text\"", true)]
    [InlineData("1", false)]
    public void Vocabulary_keyword_in_a_schema_that_is_not_used_as_a_meta_schema_is_ignored(string instanceJson, bool expectedValid)
    {
        // Section 8.1.2 of the Core standard: "$vocabulary" MUST be ignored in schema documents that are not being
        // processed as a meta-schema. So an unknown vocabulary listed as required here does not refuse the schema.
        Validator validator = new();
        validator.AddSchema(SchemaUri, """{ "$vocabulary": { "https://example.com/vocab/unknown": true }, "type": "string" }""");

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(expectedValid, result.Valid);
    }
}
