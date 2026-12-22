using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The compiler reads the members of <c>patternProperties</c>, <c>dependentSchemas</c>,
/// <c>dependencies</c> and <c>dependentRequired</c> in the ordinal order of their names, so the order in which their schemas are
/// applied does not depend on the order of the members of the document. Each test gives one schema with its members in two orders.
/// </summary>
public class AppliedSchemaMemberOrderTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    /// <summary>The Basic units in their order, or the type and the message of the exception.</summary>
    private static string Run(string schemaText, string instanceJson, OutputFormat outputFormat)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        try
        {
            EvaluationResult result = validator.Evaluate(SchemaUri, instance.RootElement, outputFormat);
            return result.Valid + " " + string.Join(" ; ", result.Errors.Select(unit => $"{unit.KeywordLocation} @ {unit.InstanceLocation} : {unit.Error}"));
        }
        catch (InvalidSchemaException exception)
        {
            return exception.GetType().Name + " " + exception.Message;
        }
    }

    // Two patterns match the name x, and each leads to its own loop of references found during evaluation. The message names the
    // reference that came back, so it shows which pattern was applied first.
    private const string TwoLoopsFirstOrder = """{ "patternProperties": { "^x": { "if": true, "then": { "$ref": "#/$defs/a" } }, "x$": { "if": true, "then": { "$ref": "#/$defs/b" } } }, "$defs": { "a": { "if": true, "then": { "$ref": "#/$defs/a" } }, "b": { "if": true, "then": { "$ref": "#/$defs/b" } } } }""";
    private const string TwoLoopsSecondOrder = """{ "$defs": { "b": { "if": true, "then": { "$ref": "#/$defs/b" } }, "a": { "if": true, "then": { "$ref": "#/$defs/a" } } }, "patternProperties": { "x$": { "if": true, "then": { "$ref": "#/$defs/b" } }, "^x": { "if": true, "then": { "$ref": "#/$defs/a" } } } }""";

    [Theory]
    [InlineData(OutputFormat.Flag)]
    [InlineData(OutputFormat.Basic)]
    [InlineData(OutputFormat.Detailed)]
    [InlineData(OutputFormat.Verbose)]
    public void Two_patterns_that_each_lead_to_a_loop_throw_for_the_same_one_in_both_orders(OutputFormat outputFormat)
    {
        string first = Run(TwoLoopsFirstOrder, """{ "x": 1 }""", outputFormat);
        string second = Run(TwoLoopsSecondOrder, """{ "x": 1 }""", outputFormat);

        Assert.StartsWith(nameof(InvalidSchemaException), first, StringComparison.Ordinal);
        Assert.Equal(first, second);
    }

    [Theory]
    // patternProperties: two patterns match one name and both fail.
    [InlineData(
        """{ "patternProperties": { "^x": { "type": "string" }, "x$": { "minimum": 5 } } }""",
        """{ "patternProperties": { "x$": { "minimum": 5 }, "^x": { "type": "string" } } }""",
        """{ "x": 1 }""")]
    // dependentSchemas: two members apply and both fail.
    [InlineData(
        """{ "dependentSchemas": { "a": { "required": ["p"] }, "b": { "required": ["q"] } } }""",
        """{ "dependentSchemas": { "b": { "required": ["q"] }, "a": { "required": ["p"] } } }""",
        """{ "a": 1, "b": 1 }""")]
    // dependentRequired: one unit, whose text lists what is missing.
    [InlineData(
        """{ "dependentRequired": { "a": ["x"], "b": ["y"] } }""",
        """{ "dependentRequired": { "b": ["y"], "a": ["x"] } }""",
        """{ "a": 1, "b": 1 }""")]
    // dependencies in draft-07, with a schema and a list of names.
    [InlineData(
        """{ "$schema": "http://json-schema.org/draft-07/schema#", "dependencies": { "a": { "required": ["p"] }, "b": ["y"], "c": ["z"] } }""",
        """{ "$schema": "http://json-schema.org/draft-07/schema#", "dependencies": { "c": ["z"], "b": ["y"], "a": { "required": ["p"] } } }""",
        """{ "a": 1, "b": 1, "c": 1 }""")]
    public void The_units_and_their_texts_are_the_same_in_both_orders_of_the_members(string firstOrder, string secondOrder, string instanceJson)
    {
        string first = Run(firstOrder, instanceJson, OutputFormat.Basic);
        string second = Run(secondOrder, instanceJson, OutputFormat.Basic);

        Assert.StartsWith("False ", first, StringComparison.Ordinal);
        Assert.Equal(first, second);
    }

    // A schema whose own dependentRequired it breaks: the message for the meta-schema failure holds the text of a unit, which lists
    // the missing names. It is the same in both orders.
    [Fact]
    public void The_message_of_a_schema_that_fails_its_own_meta_schema_is_the_same_in_both_orders()
    {
        const string first = """{ "$schema": "https://example.com/schema.json", "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true, "https://json-schema.org/draft/2020-12/vocab/validation": true }, "dependentRequired": { "a": ["x"], "b": ["y"] }, "a": 1, "b": 1 }""";
        const string second = """{ "$schema": "https://example.com/schema.json", "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true, "https://json-schema.org/draft/2020-12/vocab/validation": true }, "b": 1, "a": 1, "dependentRequired": { "b": ["y"], "a": ["x"] } }""";

        string firstResult = Run(first, "null", OutputFormat.Basic);
        string secondResult = Run(second, "null", OutputFormat.Basic);

        Assert.StartsWith(nameof(InvalidSchemaException), firstResult, StringComparison.Ordinal);
        Assert.Equal(firstResult, secondResult);
    }
}
