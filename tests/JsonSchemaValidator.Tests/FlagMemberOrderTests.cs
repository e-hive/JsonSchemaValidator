using System.Text.Json;
using System.Text.Json.Nodes;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// With <see cref="OutputFormat.Flag"/> evaluation may stop as soon as the result is known, and may stop before a loop of references
/// that another format meets. The validity and the exception type are the same in every order of the members of
/// a schema document. So Flag may differ from Basic here, and never from itself.
/// </summary>
public class FlagMemberOrderTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    /// <summary>"valid", "not valid" or the type of the exception.</summary>
    private static string Run(string schemaText, string instanceJson, OutputFormat outputFormat)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        try
        {
            return validator.Evaluate(SchemaUri, instance.RootElement, outputFormat).Valid ? "valid" : "not valid";
        }
        catch (InvalidSchemaException exception)
        {
            return exception.GetType().Name;
        }
    }

    private static IEnumerable<T[]> Permutations<T>(T[] items)
    {
        if (items.Length == 0)
        {
            yield return [];
            yield break;
        }

        for (int index = 0; index < items.Length; index++)
        {
            T[] rest = [.. items[..index], .. items[(index + 1)..]];
            foreach (T[] tail in Permutations(rest))
            {
                yield return [items[index], .. tail];
            }
        }
    }

    /// <summary>One text for each choice of one text from each list.</summary>
    private static IEnumerable<string[]> Combinations(IReadOnlyList<string[]> lists, int start = 0)
    {
        if (start == lists.Count)
        {
            yield return [];
            yield break;
        }

        foreach (string first in lists[start])
        {
            foreach (string[] rest in Combinations(lists, start + 1))
            {
                yield return [first, .. rest];
            }
        }
    }

    /// <summary>The JSON value in every order of the members of every object in it. The items of an array keep their order.</summary>
    private static string[] EveryMemberOrder(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject members:
                List<string[]> memberTexts = members
                    .Select(member => EveryMemberOrder(member.Value).Select(value => $"{JsonSerializer.Serialize(member.Key)}:{value}").ToArray())
                    .ToList();
                return Combinations(memberTexts).SelectMany(Permutations).Select(texts => $"{{{string.Join(",", texts)}}}").ToArray();
            case JsonArray items:
                return Combinations(items.Select(EveryMemberOrder).ToList()).Select(texts => $"[{string.Join(",", texts)}]").ToArray();
            default:
                return [node?.ToJsonString() ?? "null"];
        }
    }

    [Theory]

    // Both patterns match the name. One fails, and the other comes to a loop of references.
    [InlineData("""{"patternProperties":{"^x":false,"x$":{"if":true,"then":{"$ref":"#/patternProperties/x$"}}}}""", """{"x":1}""", 4)]
    [InlineData("""{"patternProperties":{"^a":{"type":"string"},"b$":{"dependentSchemas":{"k":{"$ref":"#/patternProperties/b$"}}}}}""", """{"ab":{"k":1}}""", 2)]

    // The same inside a schema that is not the root, with a third pattern that does not match.
    [InlineData("""{"properties":{"p":{"patternProperties":{"^x":false,"x$":{"if":true,"then":{"$ref":"#/properties/p/patternProperties/x$"}},"q":true}}}}""", """{"p":{"x":1}}""", 12)]

    // Keywords beside each other in one schema object, one that fails and one that comes to a loop.
    [InlineData("""{"type":"string","if":true,"then":{"$ref":"#"}}""", "0", 6)]
    [InlineData("""{"properties":{"x":false},"patternProperties":{"x$":{"if":true,"then":{"$ref":"#/patternProperties/x$"}}}}""", """{"x":1}""", 4)]
    [InlineData("""{"unevaluatedProperties":false,"dependentSchemas":{"x":{"if":true,"then":{"$ref":"#"}}}}""", """{"x":1}""", 4)]

    // Members of dependentSchemas, one that fails and one that comes to a loop.
    [InlineData("""{"dependentSchemas":{"x":false,"y":{"$ref":"#"}}}""", """{"x":1,"y":1}""", 2)]
    public void Flag_gives_one_outcome_in_every_order_of_the_members(string schemaText, string instanceJson, int orderCount)
    {
        string[] schemaTexts = EveryMemberOrder(JsonNode.Parse(schemaText));
        Assert.Equal(orderCount, schemaTexts.Distinct(StringComparer.Ordinal).Count());

        // Basic comes to the loop in every order, so the loop is there for Flag to meet or to miss.
        Assert.All(schemaTexts, text => Assert.Equal(nameof(InvalidSchemaException), Run(text, instanceJson, OutputFormat.Basic)));
        Assert.Single(schemaTexts.Select(text => Run(text, instanceJson, OutputFormat.Flag)).Distinct(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("""{"ab":1}""", "not valid")]
    [InlineData("""{"ab":"x"}""", "not valid")]
    [InlineData("""{"ab":"long"}""", "valid")]
    [InlineData("""{"ab":"long","a":1}""", "not valid")]
    [InlineData("""{"ab":"long","a":"x","b":1}""", "valid")]
    public void Two_patterns_that_match_one_name_give_the_same_validity_in_every_order(string instanceJson, string expected)
    {
        foreach (string schemaText in EveryMemberOrder(JsonNode.Parse("""{"patternProperties":{"^a":{"type":"string"},"b$":{"minLength":2}}}""")))
        {
            Assert.Equal(expected, Run(schemaText, instanceJson, OutputFormat.Flag));
            Assert.Equal(expected, Run(schemaText, instanceJson, OutputFormat.Basic));
        }
    }
}
