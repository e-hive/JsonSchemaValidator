using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The message of a <c>$dynamicRef</c> or a <c>$recursiveRef</c> that failed names the schema that was applied and that refused the
/// value. The wording of a message is not promised to a program, so when the dynamic scope led to another schema these tests check
/// only which schema the message names. For a reference that led to the schema its URI names the whole message is checked.
/// </summary>
public class DynamicReferenceMessageTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    // The formats that give the message. The two-argument call is null. Flag has no messages. In Detailed a unit with exactly one
    // nested result is replaced by it, section 12.4.3 of the Core standard, and a reference always has exactly one.
    private static readonly OutputFormat?[] Calls = [null, OutputFormat.Basic, OutputFormat.Verbose];

    private static IEnumerable<OutputUnit> WithNested(OutputUnit unit)
    {
        return unit.Errors.Concat(unit.Annotations).SelectMany(WithNested).Prepend(unit);
    }

    /// <summary>The messages at one keyword location, one for each call that gives messages.</summary>
    private static List<string> GetMessages(Dialect dialect, string schemaText, string instanceJson, string keywordLocation, string absoluteKeywordLocation)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new(new ValidatorOptions { DefaultDialect = dialect });
        validator.AddSchema(SchemaUri, schemaText);

        List<string> messages = [];
        foreach (OutputFormat? call in Calls)
        {
            EvaluationResult result = call is null ? validator.Evaluate(SchemaUri, instance.RootElement) : validator.Evaluate(SchemaUri, instance.RootElement, call.Value);
            Assert.False(result.Valid);

            // In the Verbose tree the schema that was applied has a unit at the same keyword location, with no message of its own.
            foreach (OutputUnit unit in result.Errors.SelectMany(WithNested).Where(unit => unit.KeywordLocation == keywordLocation && unit.AbsoluteKeywordLocation == absoluteKeywordLocation))
            {
                messages.Add(unit.Error!);
            }
        }

        return messages;
    }

    [Fact]
    public void A_dynamic_reference_that_the_dynamic_scope_led_elsewhere_names_the_schema_that_was_applied()
    {
        List<string> messages = GetMessages(
            Dialect.Draft202012,
            """{"$defs":{"override":{"$dynamicAnchor":"n","type":"string"},"base":{"$id":"https://example.com/base","$dynamicAnchor":"n"}},"$dynamicRef":"https://example.com/base#n"}""",
            "1",
            "/$dynamicRef",
            "https://example.com/schema.json#/$dynamicRef");

        Assert.Equal(Calls.Length, messages.Count);
        Assert.All(messages, message =>
        {
            Assert.Contains("'https://example.com/schema.json#/$defs/override'", message, StringComparison.Ordinal);
            Assert.DoesNotContain("https://example.com/base", message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_dynamic_reference_that_led_to_the_schema_it_names_keeps_its_message()
    {
        List<string> messages = GetMessages(
            Dialect.Draft202012,
            """{"$defs":{"base":{"$id":"https://example.com/base","$dynamicAnchor":"n","type":"string"}},"$dynamicRef":"https://example.com/base#n"}""",
            "1",
            "/$dynamicRef",
            "https://example.com/schema.json#/$dynamicRef");

        Assert.Equal(Calls.Length, messages.Count);
        Assert.All(messages, message => Assert.Equal("The value is not valid against the schema that $dynamicRef names, 'https://example.com/base#n'.", message));
    }

    [Fact]
    public void A_recursive_reference_that_the_dynamic_scope_led_elsewhere_names_the_schema_that_was_applied()
    {
        // The $recursiveRef names the root of tree, which accepts 1. The outermost schema with "$recursiveAnchor": true is the root of
        // the document, which refuses a number.
        List<string> messages = GetMessages(
            Dialect.Draft201909,
            """{"$recursiveAnchor":true,"type":["array","string"],"$ref":"tree","$defs":{"tree":{"$id":"tree","$recursiveAnchor":true,"items":{"$recursiveRef":"#"}}}}""",
            "[1]",
            "/$ref/items/$recursiveRef",
            "https://example.com/tree#/items/$recursiveRef");

        Assert.Equal(Calls.Length, messages.Count);
        Assert.All(messages, message =>
        {
            Assert.Contains("'https://example.com/schema.json#'", message, StringComparison.Ordinal);
            Assert.DoesNotContain("https://example.com/tree", message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_recursive_reference_that_led_to_the_schema_it_names_keeps_its_message()
    {
        List<string> messages = GetMessages(
            Dialect.Draft201909,
            """{"type":["array","string"],"items":{"$recursiveRef":"#"}}""",
            "[1]",
            "/items/$recursiveRef",
            "https://example.com/schema.json#/items/$recursiveRef");

        Assert.Equal(Calls.Length, messages.Count);
        Assert.All(messages, message => Assert.Equal("The value is not valid against the schema that $recursiveRef names, 'https://example.com/schema.json#'.", message));
    }
}
