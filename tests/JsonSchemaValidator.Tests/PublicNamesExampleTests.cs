using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// A complete use of the library: add a schema, evaluate an instance and read the failures.
/// The schema, the instance and the three failures are the standard's own, from section 12.4 of the
/// JSON Schema Core standard for 2020-12.
/// </summary>
public class PublicNamesExampleTests
{
    private const string SchemaText = """
        {
          "$id": "https://example.com/polygon",
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$defs": {
            "point": {
              "type": "object",
              "properties": {
                "x": { "type": "number" },
                "y": { "type": "number" }
              },
              "additionalProperties": false,
              "required": [ "x", "y" ]
            }
          },
          "type": "array",
          "items": { "$ref": "#/$defs/point" },
          "minItems": 3
        }
        """;

    [Fact]
    public void The_polygon_example_of_the_standard_gives_the_three_failures_the_standard_lists()
    {
        Uri schemaUri = new("https://example.com/polygon");
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        validator.AddSchema(schemaUri, SchemaText);

        using JsonDocument instance = JsonDocument.Parse("""[ { "x": 2.5, "y": 1.3 }, { "x": 1, "z": 6.7 } ]""");
        EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement);

        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/items/$ref/required"
            && unit.AbsoluteKeywordLocation == "https://example.com/polygon#/$defs/point/required"
            && unit.InstanceLocation == "/1");
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/items/$ref/additionalProperties"
            && unit.AbsoluteKeywordLocation == "https://example.com/polygon#/$defs/point/additionalProperties"
            && unit.InstanceLocation == "/1/z");
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/minItems"
            && unit.AbsoluteKeywordLocation == "https://example.com/polygon#/minItems"
            && unit.InstanceLocation == "");
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));
    }

    [Fact]
    public void An_instance_that_is_valid_gives_no_errors()
    {
        Uri schemaUri = new("https://example.com/polygon");
        Validator validator = new();
        validator.AddSchema(schemaUri, SchemaText);

        using JsonDocument instance = JsonDocument.Parse("""[ { "x": 1, "y": 1 }, { "x": 2, "y": 2 }, { "x": 3, "y": 3 } ]""");
        EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement);

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }
}
