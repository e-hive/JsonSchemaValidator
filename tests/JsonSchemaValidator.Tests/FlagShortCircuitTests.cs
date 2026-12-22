using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// With <see cref="OutputFormat.Flag"/> evaluation may stop as soon as the result is known. The result is the one
/// <see cref="OutputFormat.Basic"/> gives, wherever the failure is. Where Flag stops is not specified, so no test depends on it.
/// </summary>
public class FlagShortCircuitTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private static void Check(string schemaText, string instanceJson, bool expected, Dialect dialect = Dialect.Draft202012)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new(new ValidatorOptions { DefaultDialect = dialect });
        validator.AddSchema(SchemaUri, schemaText);

        Assert.Equal(expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Basic).Valid);
        Assert.Equal(expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Flag).Valid);

        // The same under not, where the schema that stopped early must count as failed, and beside a keyword that comes after it.
        validator = new Validator(new ValidatorOptions { DefaultDialect = dialect });
        validator.AddSchema(SchemaUri, $$"""{ "allOf": [ { "not": {{schemaText}} }, {} ] }""");
        Assert.Equal(!expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Basic).Valid);
        Assert.Equal(!expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Flag).Valid);
    }

    [Theory]

    // Fails at the first member, at the last member, and not at all.
    [InlineData("""{ "properties": { "a": { "type": "integer" }, "b": { "type": "integer" }, "c": { "type": "integer" } } }""", """{ "a": "x", "b": 1, "c": 1 }""", """{ "a": 1, "b": 1, "c": "x" }""", """{ "a": 1, "b": 1, "c": 1 }""")]
    [InlineData("""{ "patternProperties": { "^a": { "type": "integer" }, "z$": { "minimum": 5 } } }""", """{ "a": "x", "az": 6, "z": 7 }""", """{ "a": 1, "az": 6, "z": 4 }""", """{ "a": 1, "az": 6, "z": 7 }""")]
    [InlineData("""{ "patternProperties": { "^a": { "type": "integer" }, "z$": { "minimum": 5 } } }""", """{ "az": "x", "a": 1 }""", """{ "a": 1, "az": 4 }""", """{ "a": 1, "az": 5 }""")]
    [InlineData("""{ "properties": { "known": true }, "additionalProperties": { "type": "integer" } }""", """{ "a": "x", "known": "x", "b": 1 }""", """{ "a": 1, "known": "x", "b": "x" }""", """{ "a": 1, "known": "x", "b": 1 }""")]
    [InlineData("""{ "properties": { "known": true }, "additionalProperties": false }""", """{ "a": 1, "known": 1 }""", """{ "known": 1, "a": 1 }""", """{ "known": 1 }""")]
    [InlineData("""{ "items": { "type": "integer" } }""", """[ "x", 1, 1 ]""", """[ 1, 1, "x" ]""", "[ 1, 1, 1 ]")]
    [InlineData("""{ "prefixItems": [ { "type": "integer" }, { "type": "string" }, { "type": "null" } ] }""", """[ "x", "x", null ]""", """[ 1, "x", 1 ]""", """[ 1, "x", null, 5 ]""")]
    [InlineData("""{ "allOf": [ { "minimum": 1 }, { "maximum": 9 }, { "multipleOf": 2 } ] }""", "0", "3", "4")]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": "x", "b": 1 }""", """{ "a": 1, "b": "x" }""", """{ "a": 1, "b": 1 }""")]
    [InlineData("""{ "properties": { "known": true }, "unevaluatedProperties": false }""", """{ "a": 1, "known": 1 }""", """{ "known": 1, "a": 1 }""", """{ "known": 1 }""")]
    [InlineData("""{ "prefixItems": [ true ], "unevaluatedItems": { "type": "integer" } }""", """[ "x", "x", 1 ]""", """[ "x", 1, "x" ]""", """[ "x", 1, 1 ]""")]

    // The failure is two levels down, in the first and in the last of the outer array.
    [InlineData("""{ "items": { "properties": { "a": { "items": { "type": "integer" } } } } }""", """[ { "a": [ "x", 1 ] }, { "a": [ 1 ] } ]""", """[ { "a": [ 1 ] }, { "a": [ 1, "x" ] } ]""", """[ { "a": [ 1 ] }, { "a": [ 1, 1 ] } ]""")]
    public void One_failure_decides_wherever_it_is(string schemaText, string failsFirst, string failsLast, string passes)
    {
        Check(schemaText, failsFirst, expected: false);
        Check(schemaText, failsLast, expected: false);
        Check(schemaText, passes, expected: true);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("10", true)]
    [InlineData("20", true)]
    [InlineData("5", false)]
    public void One_branch_of_any_of_that_passes_decides_wherever_it_is(string instanceJson, bool expected)
    {
        Check("""{ "anyOf": [ { "const": 0 }, { "const": 10 }, { "const": 20 } ] }""", instanceJson, expected);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("10", true)]
    [InlineData("20", true)]
    [InlineData("5", false)]
    [InlineData("100", false)]
    [InlineData("200", false)]
    [InlineData("300", false)]
    [InlineData("400", false)]
    public void Exactly_one_branch_of_one_of_must_pass_wherever_it_is(string instanceJson, bool expected)
    {
        // 100 passes the first two branches, 200 the last two, 300 the first and the last, and 400 all three.
        Check("""{ "oneOf": [ { "enum": [ 0, 100, 300, 400 ] }, { "enum": [ 10, 100, 200, 400 ] }, { "enum": [ 20, 200, 300, 400 ] } ] }""", instanceJson, expected);
    }

    [Theory]
    [InlineData("""{ "contains": { "type": "string" } }""", """[ "x", 1, 1 ]""", true)]
    [InlineData("""{ "contains": { "type": "string" } }""", """[ 1, 1, "x" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" } }""", "[ 1, 1, 1 ]", false)]
    [InlineData("""{ "contains": { "type": "string" } }""", "[]", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0 }""", "[ 1, 1 ]", true)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0 }""", "[]", true)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 2 }""", """[ "x", 1, 1 ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 2 }""", """[ "x", 1, "x" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 2 }""", """[ "x", "x", "x" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 1 }""", """[ "x", 1, 1 ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 1 }""", """[ "x", 1, "x" ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 1 }""", "[ 1, 1 ]", false)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 0 }""", "[ 1, 1 ]", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0, "maxContains": 1 }""", """[ 1, "x", "x" ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0, "maxContains": 1 }""", "[ 1, 1 ]", true)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0, "maxContains": 0 }""", """[ 1, "x" ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 2, "maxContains": 2 }""", """[ "x", "x", 1, "x" ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 2, "maxContains": 2 }""", """[ "x", 1, "x" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 3, "maxContains": 1 }""", """[ "x", "x", "x" ]""", false)]
    public void Contains_with_its_limits_gives_the_same_wherever_the_matches_are(string schemaText, string instanceJson, bool expected)
    {
        Check(schemaText, instanceJson, expected);
    }

    [Theory]
    [InlineData("""{ "anyOf": [ { "properties": { "a": true } }, { "properties": { "b": true } } ], "unevaluatedProperties": false }""", """{ "a": 1, "b": 1 }""", true)]
    [InlineData("""{ "anyOf": [ { "properties": { "a": true } }, { "properties": { "b": true } } ], "unevaluatedProperties": false }""", """{ "a": 1, "b": 1, "c": 1 }""", false)]
    [InlineData("""{ "anyOf": [ { "properties": { "a": true } }, { "properties": { "b": { "type": "string" } } } ], "unevaluatedProperties": false }""", """{ "a": 1, "b": 1 }""", false)]
    [InlineData("""{ "anyOf": [ { "prefixItems": [ true ] }, { "prefixItems": [ true, true ] } ], "unevaluatedItems": false }""", "[ 1, 2 ]", true)]
    [InlineData("""{ "anyOf": [ { "prefixItems": [ true ] }, { "prefixItems": [ true, true ] } ], "unevaluatedItems": false }""", "[ 1, 2, 3 ]", false)]

    // The unevaluated keyword is further out than anyOf, through allOf and through a reference.
    [InlineData("""{ "allOf": [ { "anyOf": [ { "properties": { "a": true } }, { "properties": { "b": true } } ] } ], "unevaluatedProperties": false }""", """{ "a": 1, "b": 1 }""", true)]
    [InlineData("""{ "$id": "https://example.com/own.json", "$ref": "#/$defs/d", "$defs": { "d": { "anyOf": [ { "prefixItems": [ true ] }, { "items": true } ] } }, "unevaluatedItems": false }""", "[ 1, 2, 3 ]", true)]

    // The unevaluated keyword is inside a later branch, so the branch before it keeps no record for it.
    [InlineData("""{ "anyOf": [ { "type": "string" }, { "properties": { "a": true }, "unevaluatedProperties": false } ] }""", """{ "a": 1 }""", true)]
    [InlineData("""{ "anyOf": [ { "type": "string" }, { "properties": { "a": true }, "unevaluatedProperties": false } ] }""", """{ "a": 1, "b": 1 }""", false)]

    [InlineData("""{ "contains": { "type": "string" }, "unevaluatedItems": false }""", """[ "x", "y", "z" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "unevaluatedItems": false }""", """[ "x", 1, "z" ]""", false)]
    [InlineData("""{ "contains": { "type": "string" }, "minContains": 0, "unevaluatedItems": false }""", """[ "x", "y" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 3, "unevaluatedItems": false }""", """[ "x", "y", "z" ]""", true)]
    [InlineData("""{ "contains": { "type": "string" }, "maxContains": 2, "unevaluatedItems": false }""", """[ "x", "y", "z" ]""", false)]
    [InlineData("""{ "allOf": [ { "contains": { "type": "string" } } ], "unevaluatedItems": { "type": "integer" } }""", """[ "x", 1, "z" ]""", true)]
    [InlineData("""{ "anyOf": [ { "contains": { "type": "string" } }, { "contains": { "type": "integer" } } ], "unevaluatedItems": false }""", """[ "x", 1, "z", 2 ]""", true)]
    [InlineData("""{ "anyOf": [ { "contains": { "type": "string" } }, { "contains": { "type": "integer" } } ], "unevaluatedItems": false }""", """[ "x", 1, null, 2 ]""", false)]
    public void A_later_branch_or_item_still_counts_as_evaluated_for_an_unevaluated_keyword(string schemaText, string instanceJson, bool expected)
    {
        Check(schemaText, instanceJson, expected);
    }

    [Theory]
    [InlineData(Dialect.Draft201909, """{ "items": [ { "type": "integer" }, true ], "additionalItems": { "type": "integer" } }""", """[ "x", 1, 1 ]""", false)]
    [InlineData(Dialect.Draft201909, """{ "items": [ { "type": "integer" }, true ], "additionalItems": { "type": "integer" } }""", """[ 1, 1, 1, "x" ]""", false)]
    [InlineData(Dialect.Draft201909, """{ "items": [ { "type": "integer" }, true ], "additionalItems": { "type": "integer" } }""", """[ 1, "x", 1, 1 ]""", true)]

    // Section 9.3.1.4 of the 2019-09 Core standard gives contains no annotation, so unevaluatedItems still applies to every item.
    [InlineData(Dialect.Draft201909, """{ "contains": { "type": "string" }, "unevaluatedItems": false }""", """[ "x", "y" ]""", false)]
    [InlineData(Dialect.Draft201909, """{ "anyOf": [ { "items": [ true ] }, { "items": [ true, true ] } ], "unevaluatedItems": false }""", """[ 1, 2 ]""", true)]
    [InlineData(Dialect.Draft07, """{ "contains": { "type": "string" } }""", """[ 1, "x", "y" ]""", true)]
    [InlineData(Dialect.Draft07, """{ "contains": { "type": "string" } }""", """[ 1, 2, 3 ]""", false)]
    [InlineData(Dialect.Draft04, """{ "anyOf": [ { "minimum": 9 }, { "maximum": 1 } ] }""", """0""", true)]
    [InlineData(Dialect.Draft04, """{ "anyOf": [ { "minimum": 9 }, { "maximum": 1 } ] }""", """5""", false)]
    public void The_older_dialects_give_the_same(Dialect dialect, string schemaText, string instanceJson, bool expected)
    {
        Check(schemaText, instanceJson, expected, dialect);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("10", false)]
    [InlineData("5", true)]
    public void Extends_of_draft_03_gives_the_same(string instanceJson, bool expected)
    {
        // Draft-03 has neither allOf nor not, so this does not go through Check.
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft03 });
        validator.AddSchema(SchemaUri, """{ "extends": [ { "minimum": 1 }, { "maximum": 9 } ] }""");

        Assert.Equal(expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Basic).Valid);
        Assert.Equal(expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Flag).Valid);
    }
}
