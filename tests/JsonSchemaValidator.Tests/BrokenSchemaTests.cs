using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// A schema whose keyword has a value of the wrong shape is refused by <see cref="Validator.Evaluate"/> with
/// <see cref="InvalidSchemaException"/>, whatever the instance is, because the schema is checked before the instance
/// is looked at. Schemas whose values only look broken are evaluated normally.
/// </summary>
public class BrokenSchemaTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    // One instance of each JSON type. A keyword that applies to one type only is not reached by the others.
    private static readonly string[] Instances = [ "null", "true", "1", "1.5", "\"x\"", "[ 1, 1 ]", """{ "a": 1 }""" ];

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Theory]
    [InlineData("""{ "type": 5 }""")]
    [InlineData("""{ "type": "text" }""")]
    [InlineData("""{ "type": [ "string", 1 ] }""")]
    [InlineData("""{ "minimum": "x" }""")]
    [InlineData("""{ "multipleOf": 0 }""")]
    [InlineData("""{ "multipleOf": -1 }""")]
    [InlineData("""{ "maxLength": -1 }""")]
    [InlineData("""{ "maxLength": 1.5 }""")]
    [InlineData("""{ "minItems": "2" }""")]
    [InlineData("""{ "pattern": 5 }""")]
    [InlineData("""{ "pattern": "(" }""")]
    [InlineData("""{ "required": "a" }""")]
    [InlineData("""{ "required": [ 1 ] }""")]
    [InlineData("""{ "enum": 1 }""")]
    [InlineData("""{ "allOf": [] }""")]
    [InlineData("""{ "allOf": {} }""")]
    [InlineData("""{ "anyOf": [ 1 ] }""")]
    [InlineData("""{ "properties": [] }""")]
    [InlineData("""{ "properties": { "a": 1 } }""")]
    [InlineData("""{ "patternProperties": { "(": {} } }""")]
    [InlineData("""{ "items": 1 }""")]
    [InlineData("""{ "not": "x" }""")]
    [InlineData("""{ "dependentRequired": { "a": "b" } }""")]
    [InlineData("""{ "uniqueItems": 1 }""")]
    [InlineData("""{ "minContains": -1 }""")]
    [InlineData("""{ "contains": {}, "minContains": -1 }""")]
    [InlineData("""{ "$defs": { "a": { "type": 5 } } }""")]
    [InlineData("""{ "properties": { "a": { "$schema": "https://json-schema.org/draft/2020-12/schema" } } }""")]
    [InlineData("""{ "properties": { "a": { "properties": { "b": { "minLength": "1" } } } } }""")]
    public void A_keyword_with_a_value_of_the_wrong_shape_makes_evaluate_throw_for_every_instance(string schemaText)
    {
        foreach (string instanceJson in Instances)
        {
            Validator validator = new();
            validator.AddSchema(SchemaUri, schemaText);

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse(instanceJson)));

            Assert.Equal(SchemaUri, exception.RetrievalUri);
        }
    }

    [Theory]
    [InlineData("""{ "type": 5 }""")]
    [InlineData("""{ "$defs": { "a": { "type": 5 } } }""")]
    public void A_keyword_with_a_value_of_the_wrong_shape_does_not_make_add_schema_throw(string schemaText)
    {
        new Validator().AddSchema(SchemaUri, schemaText);
    }

    [Theory]
    [InlineData("""{ "maxLength": 2.0 }""", "\"ab\"", true)]
    [InlineData("""{ "maxLength": 2.0 }""", "\"abc\"", false)]
    [InlineData("""{ "minItems": 0 }""", "[]", true)]
    [InlineData("""{ "x-anything": { "type": 5 } }""", "1", true)]
    [InlineData("""{ "unknownKeyword": [ 1, "two", null, { "minimum": "x" } ] }""", "\"x\"", true)]
    [InlineData("""{ "unknownKeyword": -1 }""", "null", true)]
    [InlineData("""{ "enum": [ { "type": 5 } ] }""", """{ "type": 5 }""", true)]
    [InlineData("""{ "enum": [ { "type": 5 } ] }""", "5", false)]
    [InlineData("""{ "const": { "type": 5 } }""", """{ "type": 5 }""", true)]
    [InlineData("""{ "const": { "type": 5 } }""", """{ "type": 6 }""", false)]
    [InlineData("""{ "const": { "$schema": "https://json-schema.org/draft/2020-12/schema", "allOf": [] } }""", "1", false)]
    [InlineData("""{ "default": { "type": 5 } }""", "1", true)]
    [InlineData("""{ "examples": [ { "type": 5 }, { "required": "a" } ] }""", "1", true)]
    [InlineData("""{ "uniqueItems": false }""", "[ 1, 1 ]", true)]
    public void A_value_that_only_looks_like_a_broken_schema_is_evaluated_normally(string schemaText, string instanceJson, bool expectedValid)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(expectedValid, result.Valid);
        if (expectedValid)
        {
            Assert.Empty(result.Errors);
        }
        else
        {
            Assert.NotEmpty(result.Errors);
        }
    }

    // The message for a schema that is not valid against its meta-schema names the most specific failure: the deepest instance
    // location, then the deepest keyword location, then the first instance location and the first keyword location in ordinal
    // order.

    private const string WrongTypeNameInProperties = """{ "type": "object", "properties": { "a": { "title": "A", "properties": { "b": { "type": "int" } } } } }""";
    private const string NegativeMinLengthInItems = """{ "type": "array", "items": { "type": "string", "minLength": -1 } }""";
    private const string RequiredThatIsNotAnArrayInDefs = """{ "$ref": "#/$defs/a", "$defs": { "a": { "type": "object", "required": "b" }, "c": {} } }""";
    private const string FaultAtTheRoot = """{ "title": "A", "type": "object", "maxProperties": "1" }""";
    private const string TwoFaultsAtDifferentDepths = """{ "minLength": -1, "properties": { "a": { "items": { "type": "int" } }, "b": {} } }""";
    private const string TwoFaultsEquallyDeep = """{ "properties": { "b": { "type": "int" }, "a": { "type": "int" } } }""";

    [Theory]
    [InlineData(WrongTypeNameInProperties, "/properties/a/properties/b/type")]
    [InlineData(NegativeMinLengthInItems, "/items/minLength")]
    [InlineData(RequiredThatIsNotAnArrayInDefs, "/$defs/a/required")]
    [InlineData(FaultAtTheRoot, "/maxProperties")]
    [InlineData(TwoFaultsAtDifferentDepths, "/properties/a/items/type")]
    [InlineData(TwoFaultsEquallyDeep, "/properties/a/type")]
    public void The_message_names_the_most_specific_failure_against_the_meta_schema(string schemaText, string expectedInstanceLocation)
    {
        InvalidSchemaException exception = EvaluateBrokenSchema(schemaText);

        // The rule, applied here to Errors on its own.
        int deepestInstance = exception.Errors.Max(unit => TokenCount(unit.InstanceLocation));
        List<OutputUnit> deepest = exception.Errors.Where(unit => TokenCount(unit.InstanceLocation) == deepestInstance).ToList();
        int deepestKeyword = deepest.Max(unit => TokenCount(unit.KeywordLocation));
        OutputUnit mostSpecific = deepest
            .Where(unit => TokenCount(unit.KeywordLocation) == deepestKeyword)
            .OrderBy(unit => unit.InstanceLocation, StringComparer.Ordinal)
            .ThenBy(unit => unit.KeywordLocation, StringComparer.Ordinal)
            .First();

        Assert.Equal(expectedInstanceLocation, mostSpecific.InstanceLocation);
        Assert.Contains("most specific", exception.Message, StringComparison.Ordinal);
        Assert.EndsWith($"'{expectedInstanceLocation}': {mostSpecific.Error}", exception.Message, StringComparison.Ordinal);
    }

    // The number of units at each instance location. The message names one failure, and Errors holds every one.
    [Theory]
    [InlineData(WrongTypeNameInProperties, "''=3 '/properties'=1 '/properties/a'=4 '/properties/a/properties'=1 '/properties/a/properties/b'=4 '/properties/a/properties/b/type'=4")]
    [InlineData(NegativeMinLengthInItems, "''=3 '/items'=4 '/items/minLength'=3")]
    [InlineData(RequiredThatIsNotAnArrayInDefs, "''=3 '/$defs'=1 '/$defs/a'=4 '/$defs/a/required'=2")]
    [InlineData(FaultAtTheRoot, "''=3 '/maxProperties'=2")]
    [InlineData(TwoFaultsAtDifferentDepths, "''=5 '/minLength'=3 '/properties'=1 '/properties/a'=4 '/properties/a/items'=4 '/properties/a/items/type'=4")]
    public void The_errors_of_a_schema_that_is_not_valid_against_its_meta_schema_hold_every_failure(string schemaText, string expectedUnits)
    {
        InvalidSchemaException exception = EvaluateBrokenSchema(schemaText);

        IEnumerable<string> units = exception.Errors
            .GroupBy(unit => unit.InstanceLocation, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"'{group.Key}'={group.Count()}");
        Assert.Equal(expectedUnits, string.Join(' ', units));
    }

    [Theory]
    [InlineData(WrongTypeNameInProperties)]
    [InlineData(NegativeMinLengthInItems)]
    [InlineData(RequiredThatIsNotAnArrayInDefs)]
    [InlineData(FaultAtTheRoot)]
    [InlineData(TwoFaultsAtDifferentDepths)]
    [InlineData(TwoFaultsEquallyDeep)]
    public void The_message_is_the_same_on_every_run_and_for_every_order_of_the_members(string schemaText)
    {
        string expected = EvaluateBrokenSchema(schemaText).Message;
        List<string> orders = EveryOrderOfTheMembers(Parse(schemaText)).ToList();

        Assert.True(orders.Count > 1);
        Assert.Equal(orders.Count, orders.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(expected, EvaluateBrokenSchema(schemaText).Message);
        foreach (string order in orders)
        {
            Assert.Equal(expected, EvaluateBrokenSchema(order).Message);
        }
    }

    private static InvalidSchemaException EvaluateBrokenSchema(string schemaText)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        return Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    private static int TokenCount(string pointer)
    {
        return pointer.Split('/').Length - 1;
    }

    /// <summary>The JSON text of a value in every order of the members of every object in it. Arrays keep their order and are not looked into.</summary>
    private static IEnumerable<string> EveryOrderOfTheMembers(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return [ value.GetRawText() ];
        }

        return Orders(value.EnumerateObject().ToList()).Select(members => "{" + string.Join(',', members) + "}");

        static IEnumerable<List<string>> Orders(List<JsonProperty> members)
        {
            if (members.Count == 0)
            {
                return [ [] ];
            }

            return
                from first in members
                from text in EveryOrderOfTheMembers(first.Value)
                from rest in Orders(members.Where(member => member.Name != first.Name).ToList())
                select (List<string>)[ $"{JsonSerializer.Serialize(first.Name)}:{text}", .. rest ];
        }
    }
}
