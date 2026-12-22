using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <c>unevaluatedProperties</c> on an instance object that has one member name twice. The keyword applies to each property that
/// no other keyword has successfully evaluated when it runs. So it checks each member of that name, and what it evaluates itself
/// never makes it skip a member. Its annotation names the property once for each member. Section 4.2.1 of the JSON Schema Core
/// standard leaves names that appear twice undefined, so this is the library's choice.
/// </summary>
public class RepeatedPropertyNameTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    // The two-argument call is null.
    private static readonly OutputFormat?[] Calls = [null, OutputFormat.Flag, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    private static EvaluationResult Evaluate(Dialect dialect, string schemaText, string instanceJson, OutputFormat? call)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new(new ValidatorOptions { DefaultDialect = dialect });
        validator.AddSchema(SchemaUri, schemaText);
        return call is null ? validator.Evaluate(SchemaUri, instance.RootElement) : validator.Evaluate(SchemaUri, instance.RootElement, call.Value);
    }

    /// <summary>The one unit of <c>unevaluatedProperties</c> at the root of the schema, in Verbose output.</summary>
    private static OutputUnit GetVerboseUnit(Dialect dialect, string schemaText, string instanceJson)
    {
        EvaluationResult result = Evaluate(dialect, schemaText, instanceJson, OutputFormat.Verbose);
        return Assert.Single(result.Errors.Concat(result.Annotations), unit => unit.KeywordLocation == "/unevaluatedProperties");
    }

    [Theory]

    // Every combination of a member that passes and one that does not.
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "a": "wrong" }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": "wrong", "a": 1 }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": "wrong", "a": "wrong" }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "a": 2 }""", true)]

    // Another member stands between the two, and a third member of the same name.
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "b": 1, "a": "wrong" }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "a": 2, "a": "wrong" }""", false)]

    // One of the two names is written with an escape. It is the same name.
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "\u0061": "wrong" }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "\u0061": 1, "a": "wrong" }""", false)]
    [InlineData("""{ "unevaluatedProperties": { "type": "integer" } }""", """{ "a": 1, "\u0061": 2 }""", true)]

    [InlineData("""{ "properties": { "id": { "type": "integer" } }, "unevaluatedProperties": { "type": "string", "maxLength": 3 } }""", """{ "id": 1, "role": "abc", "role": { "admin": true } }""", false)]
    [InlineData("""{ "properties": { "id": { "type": "integer" } }, "unevaluatedProperties": { "type": "string", "maxLength": 3 } }""", """{ "id": 1, "role": "abc", "role": "def" }""", true)]

    // properties evaluated the name before unevaluatedProperties runs, so unevaluatedProperties applies to neither member.
    [InlineData("""{ "properties": { "a": { "type": "integer" } }, "unevaluatedProperties": false }""", """{ "a": 1, "a": 2 }""", true)]
    [InlineData("""{ "allOf": [ { "properties": { "a": { "type": "integer" } } } ], "unevaluatedProperties": false }""", """{ "a": 1, "a": 2 }""", true)]

    // What the inner keyword evaluated still counts for the outer one, and only when both members passed.
    [InlineData("""{ "allOf": [ { "unevaluatedProperties": { "type": "integer" } } ], "unevaluatedProperties": false }""", """{ "a": 1, "a": 2 }""", true)]
    [InlineData("""{ "anyOf": [ { "unevaluatedProperties": { "type": "integer" } }, true ], "unevaluatedProperties": false }""", """{ "a": 1, "a": "wrong" }""", false)]
    public void Each_member_of_a_repeated_name_is_checked(string schemaText, string instanceJson, bool expected)
    {
        foreach (Dialect dialect in new[] { Dialect.Draft202012, Dialect.Draft201909 })
        {
            foreach (OutputFormat? call in Calls)
            {
                bool valid = Evaluate(dialect, schemaText, instanceJson, call).Valid;
                Assert.True(expected == valid, $"{dialect}, {call?.ToString() ?? "the two-argument call"}: Valid is {valid}.");
            }
        }
    }

    [Theory]
    [InlineData(Dialect.Draft202012, """{ "a": 1, "a": "wrong" }""", true, false)]
    [InlineData(Dialect.Draft202012, """{ "a": "wrong", "a": 1 }""", false, true)]
    [InlineData(Dialect.Draft202012, """{ "a": 1, "\u0061": 2 }""", true, true)]
    [InlineData(Dialect.Draft201909, """{ "a": 1, "a": "wrong" }""", true, false)]
    [InlineData(Dialect.Draft201909, """{ "a": "wrong", "a": 1 }""", false, true)]
    [InlineData(Dialect.Draft201909, """{ "a": 1, "\u0061": 2 }""", true, true)]
    public void Verbose_has_one_nested_result_for_each_member_and_the_annotation_names_each(Dialect dialect, string instanceJson, bool firstPasses, bool secondPasses)
    {
        OutputUnit unit = GetVerboseUnit(dialect, """{ "unevaluatedProperties": { "type": "integer" } }""", instanceJson);

        Assert.Equal(firstPasses && secondPasses, unit.Valid);
        OutputUnit[] nested = unit.Errors.Concat(unit.Annotations).ToArray();
        Assert.Equal(2, nested.Length);
        Assert.All(nested, result => Assert.Equal("/a", result.InstanceLocation));
        Assert.Equal(new[] { firstPasses, secondPasses }.Count(passes => passes), nested.Count(result => result.Valid));
        Assert.Equal(["a", "a"], unit.Annotation!.Value.EnumerateArray().Select(name => name.GetString()));
    }

    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    public void Verbose_has_no_nested_result_for_a_repeated_name_that_properties_evaluated(Dialect dialect)
    {
        OutputUnit unit = GetVerboseUnit(dialect, """{ "properties": { "a": { "type": "integer" } }, "unevaluatedProperties": false }""", """{ "a": 1, "a": 2 }""");

        Assert.True(unit.Valid);
        Assert.Empty(unit.Errors);
        Assert.Empty(unit.Annotations);
        Assert.Equal(0, unit.Annotation!.Value.GetArrayLength());
    }
}
