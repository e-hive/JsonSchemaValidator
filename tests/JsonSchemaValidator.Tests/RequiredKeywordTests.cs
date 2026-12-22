using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// "required", by section 6.5.3 of the Validation standard for 2020-12: "An object instance is valid against this keyword if every
/// item in the array is the name of a property in the instance." The library reads the instance in another way when the schema has
/// at least 20 names and the number of names times the number of members is 256 or more. That must not show: the result and the
/// text of the unit are the same on both sides, with the missing names in the order of the schema.
/// </summary>
public class RequiredKeywordTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    /// <summary>The number of names in the schema and the number of members in the instance, on both sides of the change.</summary>
    public static TheoryData<int, int> Shapes => new()
    {
        { 1, 1 },
        { 5, 8 },
        { 15, 17 },
        { 16, 16 },
        { 17, 15 },
        { 255, 1 },
        { 256, 1 },
        { 300, 1 },
        { 1, 255 },
        { 1, 256 },
        { 1, 300 },
        { 1, 10000 },
        { 7, 1000 },
        { 8, 31 },
        { 8, 32 },
        { 19, 1000 },
        { 20, 12 },
        { 20, 13 },
        { 20, 1000 },
        { 1000, 1000 },
    };

    private static string Name(int index) => string.Create(CultureInfo.InvariantCulture, $"name{index:D4}");

    /// <summary>
    /// Evaluates in each way of calling and checks the result against the names that are missing, given in the order of the schema.
    /// </summary>
    /// <param name="names">The names in the schema.</param>
    /// <param name="instanceText">The instance, as JSON text.</param>
    /// <param name="missing">The names the unit must give, in that order.</param>
    private static void Check(IEnumerable<string> names, string instanceText, params string[] missing)
    {
        // A name with half of a surrogate pair cannot go through JsonSerializer, so the schema text is written here.
        string schemaText = "{ \"required\": [" + string.Join(",", names.Select(ToJsonString)) + "] }";
        using JsonDocument instance = JsonDocument.Parse(instanceText);
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);

        bool expected = missing.Length == 0;
        Assert.Equal(expected, validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Flag).Valid);
        foreach (OutputFormat? call in new OutputFormat?[] { null, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
        {
            EvaluationResult result = call is null
                ? validator.Evaluate(SchemaUri, instance.RootElement)
                : validator.Evaluate(SchemaUri, instance.RootElement, call.Value);

            Assert.Equal(expected, result.Valid);
            if (expected)
            {
                Assert.Empty(result.Errors);
                continue;
            }

            // The trees of Detailed and Verbose may put the unit under one for the schema object.
            OutputUnit unit = Assert.Single(result.Errors.SelectMany(WithNestedUnits), unit => unit.Error is not null);
            Assert.Equal("/required", unit.KeywordLocation);
            Assert.Equal("https://example.com/schema.json#/required", unit.AbsoluteKeywordLocation);
            Assert.Equal("", unit.InstanceLocation);
            Assert.Equal("The object does not have the required property(ies) '" + string.Join("', '", missing) + "'.", unit.Error);
        }
    }

    private static IEnumerable<OutputUnit> WithNestedUnits(OutputUnit unit)
    {
        return unit.Errors.SelectMany(WithNestedUnits).Prepend(unit);
    }

    /// <summary>A JSON string with every character written as an escape, so that any text, also half of a surrogate pair, can be a name.</summary>
    private static string ToJsonString(string text)
    {
        return "\"" + string.Concat(text.Select(character => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)character:x4}"))) + "\"";
    }

    /// <summary>
    /// An object with the given names, last one first, and other members after them up to the count. When there are more names than
    /// members, the object has only as many of them as fit.
    /// </summary>
    private static (string Text, HashSet<string> Present) BuildInstance(IEnumerable<string> present, int memberCount)
    {
        List<string> members = present.Take(memberCount).Reverse().ToList();
        HashSet<string> presentNames = members.ToHashSet(StringComparer.Ordinal);
        for (int index = members.Count; index < memberCount; index++)
        {
            members.Add(string.Create(CultureInfo.InvariantCulture, $"other{index}"));
        }

        return ("{" + string.Join(",", members.Select(member => $"\"{member}\":1")) + "}", presentNames);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void The_missing_names_are_the_ones_the_instance_does_not_have_in_the_order_of_the_schema(int nameCount, int memberCount)
    {
        string[] names = Enumerable.Range(0, nameCount).Select(Name).ToArray();
        int[][] leftOut =
        [
            [],
            [0],
            [nameCount / 2],
            [nameCount - 1],
            [0, nameCount / 2, nameCount - 1],
            Enumerable.Range(0, nameCount).ToArray(),
        ];

        foreach (int[] indexes in leftOut)
        {
            (string text, HashSet<string> present) = BuildInstance(names.Where((_, index) => !indexes.Contains(index)), memberCount);

            Check(names, text, names.Where(name => !present.Contains(name)).ToArray());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(400)]
    public void The_text_of_the_unit_is_the_same_for_a_small_and_a_large_object(int otherMembers)
    {
        // The schema requires the other members too, so that with many of them it has at least 20 names.
        string[] otherNames = Enumerable.Range(0, otherMembers).Select(index => $"other{index}").ToArray();
        string others = string.Join(",", otherNames.Select(name => $"\"{name}\":null"));

        Check(["a", "b", "c", .. otherNames], $$"""{ {{others}}, "b": 1 }""", "a", "c");
        Check(["c", "b", "a", .. otherNames], $$"""{ {{others}}, "b": 1 }""", "c", "a");
        Check(["a", "b", "c", .. otherNames], $$"""{ "c": 1, "a": null, {{others}}, "b": false }""");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(400)]
    public void A_name_that_appears_twice_in_the_instance_is_present_once(int otherMembers)
    {
        // The schema requires the other members too, so that with many of them it has at least 20 names.
        string[] otherNames = Enumerable.Range(0, otherMembers).Select(index => $"other{index}").ToArray();
        string others = string.Join(",", otherNames.Select(name => $"\"{name}\":null"));

        // Two members with one name do not stand in for a second name.
        Check(["a", "b", .. otherNames], $$"""{ "a": 1, {{others}}, "a": 2 }""", "b");
        Check(["a", "b", .. otherNames], $$"""{ "a": 1, {{others}}, "a": 2, "b": 3, "b": 4 }""");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(400)]
    public void A_name_with_escapes_is_compared_as_the_text_it_stands_for(int otherMembers)
    {
        string longName = new('n', 200);
        string[] names = ["plain", "quote\"", "back\\slash", "sla/sh", "line\nbreak", "é", "\U0001F600", "\uD800", "", "~'", longName];
        // The schema requires the other members too, so that with many of them it has at least 20 names.
        string[] otherNames = Enumerable.Range(0, otherMembers).Select(index => $"other{index}").ToArray();
        string others = string.Join(",", otherNames.Select(name => $"\"{name}\":null"));

        // Every name written with escapes.
        Check([.. names, .. otherNames], "{" + others + "," + string.Join(",", names.Select(name => ToJsonString(name) + ":1")) + "}");

        // Every name written with as few escapes as JSON allows. Half of a surrogate pair is always an escape.
        string shortForms = $$"""
            "plain": 1, "quote\"": 1, "back\\slash": 1, "sla/sh": 1, "line\nbreak": 1, "é": 1, "{{"\U0001F600"}}": 1, "\ud800": 1, "": 1, "~'": 1, "{{longName}}": 1
            """;
        Check([.. names, .. otherNames], "{" + shortForms + "," + others + "}");

        // Each name on its own is missing, and the other half of a pair does not stand in for the first.
        foreach (string missing in names)
        {
            string present = string.Join(",", names.Where(name => name != missing).Select(name => ToJsonString(name) + ":1"));

            Check([.. names, .. otherNames], "{" + present + ",\"\\udc00\":1," + others + "}", missing);
        }
    }

    [Theory]
    [InlineData("[ 1, 2 ]")]
    [InlineData("\"name0000\"")]
    [InlineData("null")]
    public void An_instance_that_is_not_an_object_passes(string instanceText)
    {
        Check(Enumerable.Range(0, 300).Select(Name), instanceText);
    }

    [Fact]
    public void An_empty_object_has_none_of_the_names()
    {
        string[] names = Enumerable.Range(0, 300).Select(Name).ToArray();

        Check(names, "{}", names);
    }
}
