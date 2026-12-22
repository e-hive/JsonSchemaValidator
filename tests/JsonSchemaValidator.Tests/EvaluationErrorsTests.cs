using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Which output units <see cref="EvaluationResult.Errors"/> holds in the Basic format of section 12.4.2 of the JSON
/// Schema Core standard for 2020-12, and the locations section 12.3 of that standard asks for. The order of the
/// units is not promised, so no test depends on it.
/// </summary>
public class EvaluationErrorsTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private const string AbsolutePrefix = "https://example.com/schema.json#";

    // A pointer made only of these characters is the same text in URI fragment form.
    private static readonly Regex PointerThatNeedsNoEncoding = new("^[A-Za-z0-9/$~_-]*$");

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, Parse(instanceJson));
    }

    /// <summary>
    /// Asserts that the result is not valid and that its units are exactly the given pairs of keyword location
    /// and instance location, in any order. Also checks the fields every unit must have.
    /// </summary>
    private static void AssertUnits(EvaluationResult result, params (string KeywordLocation, string InstanceLocation)[] expected)
    {
        Assert.False(result.Valid);
        AssertEveryUnitIsWellFormed(result);

        List<(string, string)> actual = result.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation)).ToList();
        List<(string, string)> expectedSorted = expected.Select(pair => (pair.KeywordLocation, pair.InstanceLocation)).OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();
        List<(string, string)> actualSorted = actual.OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();

        Assert.Equal(expectedSorted, actualSorted);
    }

    private static void AssertEveryUnitIsWellFormed(EvaluationResult result)
    {
        Assert.NotNull(result.Errors);
        Assert.All(result.Errors, unit =>
        {
            Assert.NotNull(unit.KeywordLocation);
            Assert.NotNull(unit.InstanceLocation);
            Assert.False(string.IsNullOrEmpty(unit.Error));
            Assert.StartsWith(AbsolutePrefix, unit.AbsoluteKeywordLocation, StringComparison.Ordinal);
            if (PointerThatNeedsNoEncoding.IsMatch(unit.KeywordLocation))
            {
                Assert.Equal(AbsolutePrefix + unit.KeywordLocation, unit.AbsoluteKeywordLocation);
            }
        });
    }

    private static void AssertHasUnit(EvaluationResult result, string keywordLocation, string instanceLocation, string absoluteKeywordLocation)
    {
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == keywordLocation
            && unit.InstanceLocation == instanceLocation
            && unit.AbsoluteKeywordLocation == absoluteKeywordLocation);
    }

    // Valid instances.

    [Theory]
    [InlineData("""{ "type": "string" }""", "\"text\"")]
    [InlineData("""{ "properties": { "a": { "type": "integer" } }, "required": [ "a" ] }""", """{ "a": 1 }""")]
    [InlineData("true", "null")]
    [InlineData("{}", """[ 1, "two", { "three": 3 } ]""")]
    public void A_valid_instance_gives_valid_and_no_errors(string schemaText, string instanceJson)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson);

        Assert.True(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.Empty(result.Errors);
    }

    // Evaluation does not stop at the first failure.

    [Fact]
    public void Two_failing_keywords_give_two_units()
    {
        EvaluationResult result = Evaluate("""{ "minimum": 5, "multipleOf": 2 }""", "3");

        AssertUnits(result, ("/minimum", ""), ("/multipleOf", ""));
    }

    [Fact]
    public void Failures_at_two_places_in_the_instance_give_a_unit_for_each_place()
    {
        EvaluationResult result = Evaluate("""{ "items": { "type": "string" } }""", """[ 1, "ok", 2 ]""");

        AssertUnits(result, ("/items", ""), ("/items/type", "/0"), ("/items/type", "/2"));
    }

    // A keyword that holds schemas has a unit of its own, and so does each failed keyword under it.

    [Fact]
    public void Properties_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_property()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "a": { "type": "string" } } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/properties", ""), ("/properties/a/type", "/a"));
    }

    [Fact]
    public void Items_has_a_unit_at_the_array_and_the_failed_keyword_has_one_at_the_item()
    {
        EvaluationResult result = Evaluate("""{ "items": { "type": "string" } }""", """[ "x", 1 ]""");

        AssertUnits(result, ("/items", ""), ("/items/type", "/1"));
    }

    [Fact]
    public void Prefix_items_has_a_unit_at_the_array_and_the_failed_keyword_has_one_at_the_item()
    {
        EvaluationResult result = Evaluate("""{ "prefixItems": [ { "type": "string" }, { "type": "integer" } ] }""", """[ "x", "y" ]""");

        AssertUnits(result, ("/prefixItems", ""), ("/prefixItems/1/type", "/1"));
    }

    [Fact]
    public void All_of_has_a_unit_at_the_value_and_the_failed_keyword_has_one_too()
    {
        EvaluationResult result = Evaluate("""{ "allOf": [ { "minimum": 5 }, { "maximum": 10 } ] }""", "1");

        AssertUnits(result, ("/allOf", ""), ("/allOf/0/minimum", ""));
    }

    [Fact]
    public void Pattern_properties_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_property()
    {
        EvaluationResult result = Evaluate("""{ "patternProperties": { "x": { "type": "string" } } }""", """{ "box": 1, "other": 2 }""");

        AssertUnits(result, ("/patternProperties", ""), ("/patternProperties/x/type", "/box"));
    }

    [Fact]
    public void Additional_properties_with_a_schema_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_property()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "a": true }, "additionalProperties": { "type": "string" } }""", """{ "a": 1, "b": 2 }""");

        AssertUnits(result, ("/additionalProperties", ""), ("/additionalProperties/type", "/b"));
    }

    [Fact]
    public void Dependent_schemas_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_object()
    {
        EvaluationResult result = Evaluate("""{ "dependentSchemas": { "a": { "required": [ "b" ] } } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/dependentSchemas", ""), ("/dependentSchemas/a/required", ""));
    }

    // Nested instance locations.

    [Fact]
    public void A_failure_inside_an_object_inside_an_array_has_the_instance_location_of_both_steps()
    {
        EvaluationResult result = Evaluate("""{ "items": { "properties": { "name": { "type": "string" } } } }""", """[ { "name": 1 } ]""");

        AssertUnits(result,
            ("/items", ""),
            ("/items/properties", "/0"),
            ("/items/properties/name/type", "/0/name"));
    }

    [Fact]
    public void A_failure_inside_an_array_inside_an_object_has_the_instance_location_of_both_steps()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "list": { "items": { "type": "integer" } } } }""", """{ "list": [ 1, 2, "x" ] }""");

        AssertUnits(result,
            ("/properties", ""),
            ("/properties/list/items", "/list"),
            ("/properties/list/items/type", "/list/2"));
    }

    // The boolean schema false.

    [Theory]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("{}")]
    public void A_root_schema_of_false_gives_one_unit_with_empty_locations(string instanceJson)
    {
        EvaluationResult result = Evaluate("false", instanceJson);

        AssertUnits(result, ("", ""));
        Assert.Equal(AbsolutePrefix, Assert.Single(result.Errors).AbsoluteKeywordLocation);
    }

    [Fact]
    public void Additional_properties_false_gives_one_unit_for_each_rejected_property_and_none_at_the_object()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "a": true }, "additionalProperties": false }""", """{ "a": 1, "b": 2, "c": 3 }""");

        AssertUnits(result, ("/additionalProperties", "/b"), ("/additionalProperties", "/c"));
    }

    [Fact]
    public void Items_false_gives_one_unit_for_each_rejected_item_and_none_at_the_array()
    {
        EvaluationResult result = Evaluate("""{ "prefixItems": [ true ], "items": false }""", "[ 1, 2, 3 ]");

        AssertUnits(result, ("/items", "/1"), ("/items", "/2"));
    }

    [Fact]
    public void Property_names_false_gives_one_unit_for_each_property_and_none_at_the_object()
    {
        EvaluationResult result = Evaluate("""{ "propertyNames": false }""", """{ "a": 1, "b": 2 }""");

        AssertUnits(result, ("/propertyNames", "/a"), ("/propertyNames", "/b"));
    }

    [Fact]
    public void Then_false_gives_one_unit_at_the_value()
    {
        EvaluationResult result = Evaluate("""{ "if": true, "then": false }""", "1");

        AssertUnits(result, ("/then", ""));
    }

    [Fact]
    public void Else_false_gives_one_unit_at_the_value()
    {
        EvaluationResult result = Evaluate("""{ "if": false, "else": false }""", "1");

        AssertUnits(result, ("/else", ""));
    }

    [Fact]
    public void False_under_properties_gives_a_unit_for_the_schema_and_one_for_the_keyword()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "a": false } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/properties", ""), ("/properties/a", "/a"));
    }

    [Fact]
    public void False_under_prefix_items_gives_a_unit_for_the_schema_and_one_for_the_keyword()
    {
        EvaluationResult result = Evaluate("""{ "prefixItems": [ false ] }""", "[ 1 ]");

        AssertUnits(result, ("/prefixItems", ""), ("/prefixItems/0", "/0"));
    }

    [Fact]
    public void False_under_all_of_gives_a_unit_for_the_schema_and_one_for_the_keyword()
    {
        EvaluationResult result = Evaluate("""{ "allOf": [ true, false ] }""", "1");

        AssertUnits(result, ("/allOf", ""), ("/allOf/1", ""));
    }

    [Fact]
    public void False_under_dependent_schemas_gives_a_unit_for_the_schema_and_one_for_the_keyword()
    {
        EvaluationResult result = Evaluate("""{ "dependentSchemas": { "a": false } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/dependentSchemas", ""), ("/dependentSchemas/a", ""));
    }

    [Fact]
    public void False_under_pattern_properties_gives_a_unit_for_the_schema_and_one_for_the_keyword()
    {
        EvaluationResult result = Evaluate("""{ "patternProperties": { "^a": false } }""", """{ "ab": 1, "b": 2 }""");

        AssertUnits(result, ("/patternProperties", ""), ("/patternProperties/^a", "/ab"));
        AssertHasUnit(result, "/patternProperties/^a", "/ab", AbsolutePrefix + "/patternProperties/%5Ea");
        AssertHasUnit(result, "/patternProperties", "", AbsolutePrefix + "/patternProperties");
    }

    // propertyNames with a schema that is not false.

    [Fact]
    public void Property_names_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_property_with_that_name()
    {
        EvaluationResult result = Evaluate("""{ "propertyNames": { "maxLength": 2 } }""", """{ "abc": 1, "ok": 2 }""");

        AssertUnits(result, ("/propertyNames", ""), ("/propertyNames/maxLength", "/abc"));
    }

    // then, else and if.

    [Fact]
    public void Then_has_a_unit_and_the_failed_keyword_under_it_has_one()
    {
        EvaluationResult result = Evaluate("""{ "if": { "minimum": 0 }, "then": { "minimum": 10 }, "else": { "maximum": -10 } }""", "5");

        AssertUnits(result, ("/then", ""), ("/then/minimum", ""));
    }

    [Fact]
    public void Else_has_a_unit_and_the_failed_keyword_under_it_has_one_and_nothing_under_if_has_one()
    {
        EvaluationResult result = Evaluate("""{ "if": { "minimum": 0 }, "then": { "minimum": 10 }, "else": { "maximum": -10 } }""", "-5");

        AssertUnits(result, ("/else", ""), ("/else/maximum", ""));
    }

    [Fact]
    public void A_failure_under_if_with_no_then_or_else_leaves_the_instance_valid()
    {
        EvaluationResult result = Evaluate("""{ "if": { "properties": { "a": { "type": "string" } } } }""", """{ "a": 1 }""");

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void A_failure_under_if_has_no_unit_when_another_keyword_fails()
    {
        EvaluationResult result = Evaluate("""{ "if": { "properties": { "a": { "type": "string" } } }, "required": [ "b" ] }""", """{ "a": 1 }""");

        AssertUnits(result, ("/required", ""));
        Assert.DoesNotContain(result.Errors, unit => unit.KeywordLocation.StartsWith("/if", StringComparison.Ordinal));
    }

    // required and dependentRequired.

    [Fact]
    public void Required_gives_one_unit_for_the_object_however_many_names_are_missing()
    {
        EvaluationResult result = Evaluate("""{ "required": [ "a", "b", "c" ] }""", """{ "b": 1 }""");

        AssertUnits(result, ("/required", ""));
    }

    [Fact]
    public void Dependent_required_gives_one_unit_for_the_object_however_many_names_are_missing()
    {
        EvaluationResult result = Evaluate("""{ "dependentRequired": { "a": [ "b", "c" ] } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/dependentRequired", ""));
    }

    // anyOf and oneOf.

    [Fact]
    public void Any_of_that_failed_has_a_unit_and_so_does_the_failed_keyword_of_every_branch()
    {
        EvaluationResult result = Evaluate("""{ "anyOf": [ { "type": "string" }, { "minimum": 5 } ] }""", "1");

        AssertUnits(result, ("/anyOf", ""), ("/anyOf/0/type", ""), ("/anyOf/1/minimum", ""));
    }

    [Fact]
    public void One_of_that_failed_because_no_branch_passed_has_a_unit_and_so_does_the_failed_keyword_of_every_branch()
    {
        EvaluationResult result = Evaluate("""{ "oneOf": [ { "type": "string" }, { "minimum": 5 } ] }""", "1");

        AssertUnits(result, ("/oneOf", ""), ("/oneOf/0/type", ""), ("/oneOf/1/minimum", ""));
    }

    [Fact]
    public void One_of_that_failed_because_more_than_one_branch_passed_has_one_unit_and_nothing_under_it_has_one()
    {
        EvaluationResult result = Evaluate("""{ "oneOf": [ { "minimum": 0 }, { "maximum": 10 }, { "type": "string" } ] }""", "5");

        AssertUnits(result, ("/oneOf", ""));
    }

    [Fact]
    public void Any_of_that_passed_gives_no_unit_for_a_branch_that_did_not_pass()
    {
        EvaluationResult result = Evaluate("""{ "anyOf": [ { "type": "string" }, { "minimum": 0 } ], "maximum": -1 }""", "5");

        AssertUnits(result, ("/maximum", ""));
    }

    [Fact]
    public void One_of_that_passed_gives_no_unit_for_a_branch_that_did_not_pass()
    {
        EvaluationResult result = Evaluate("""{ "oneOf": [ { "type": "string" }, { "minimum": 0 } ], "maximum": -1 }""", "5");

        AssertUnits(result, ("/maximum", ""));
    }

    // contains, minContains and maxContains.

    [Fact]
    public void Contains_with_no_matching_item_has_one_unit_at_the_array_and_none_for_the_items()
    {
        EvaluationResult result = Evaluate("""{ "contains": { "type": "string" } }""", "[ 1, 2 ]");

        AssertUnits(result, ("/contains", ""));
    }

    [Fact]
    public void Contains_with_no_matching_item_and_min_contains_of_two_gives_a_unit_for_each_keyword()
    {
        EvaluationResult result = Evaluate("""{ "contains": { "type": "string" }, "minContains": 2 }""", "[ 1 ]");

        AssertUnits(result, ("/contains", ""), ("/minContains", ""));
    }

    [Fact]
    public void Min_contains_that_failed_has_a_unit_and_contains_that_passed_has_none()
    {
        EvaluationResult result = Evaluate("""{ "contains": { "type": "string" }, "minContains": 2 }""", """[ "a", 1 ]""");

        AssertUnits(result, ("/minContains", ""));
    }

    [Fact]
    public void Max_contains_that_failed_has_a_unit_and_contains_that_passed_has_none()
    {
        EvaluationResult result = Evaluate("""{ "contains": { "type": "string" }, "maxContains": 1 }""", """[ "a", "b" ]""");

        AssertUnits(result, ("/maxContains", ""));
    }

    [Fact]
    public void Contains_with_no_matching_item_and_min_contains_of_zero_has_no_unit()
    {
        EvaluationResult result = Evaluate("""{ "contains": { "type": "string" }, "minContains": 0, "maxItems": 0 }""", "[ 1 ]");

        AssertUnits(result, ("/maxItems", ""));
    }

    // not.

    [Fact]
    public void Not_that_failed_has_one_unit_and_nothing_under_it_has_one()
    {
        EvaluationResult result = Evaluate("""{ "not": { "properties": { "a": { "type": "integer" } } } }""", """{ "a": 1 }""");

        AssertUnits(result, ("/not", ""));
    }

    // Pointer escaping, as RFC 6901 writes it.

    [Fact]
    public void Property_names_with_a_slash_and_a_tilde_are_escaped_in_both_locations()
    {
        EvaluationResult result = Evaluate(
            """{ "properties": { "a/b": { "type": "string" }, "m~n": { "type": "string" } } }""",
            """{ "a/b": 1, "m~n": 2 }""");

        AssertUnits(result,
            ("/properties", ""),
            ("/properties/a~1b/type", "/a~1b"),
            ("/properties/m~0n/type", "/m~0n"));
        AssertHasUnit(result, "/properties/a~1b/type", "/a~1b", AbsolutePrefix + "/properties/a~1b/type");
        AssertHasUnit(result, "/properties/m~0n/type", "/m~0n", AbsolutePrefix + "/properties/m~0n/type");
    }

    [Fact]
    public void A_rejected_property_with_a_slash_in_its_name_is_escaped_in_the_instance_location()
    {
        EvaluationResult result = Evaluate("""{ "additionalProperties": false }""", """{ "a/b": 1, "m~n": 2 }""");

        AssertUnits(result, ("/additionalProperties", "/a~1b"), ("/additionalProperties", "/m~0n"));
    }

    // Percent-encoding in the absolute keyword location.

    [Fact]
    public void A_space_in_a_property_name_is_percent_encoded_only_in_the_absolute_keyword_location()
    {
        EvaluationResult result = Evaluate("""{ "properties": { "first name": { "type": "string" } } }""", """{ "first name": 1 }""");

        AssertUnits(result, ("/properties", ""), ("/properties/first name/type", "/first name"));
        AssertHasUnit(result, "/properties/first name/type", "/first name", AbsolutePrefix + "/properties/first%20name/type");
    }

    [Fact]
    public void A_letter_outside_ascii_in_a_property_name_is_percent_encoded_as_utf8_only_in_the_absolute_keyword_location()
    {
        // The property name is "caf" and then U+00E9, a small e with an acute accent. It is C3 A9 in UTF-8.
        // The raw strings hold the JSON escape, which the JSON reader turns into the letter.
        EvaluationResult result = Evaluate("""{ "properties": { "caf\u00e9": { "type": "string" } } }""", """{ "caf\u00e9": 1 }""");

        AssertUnits(result, ("/properties", ""), ("/properties/caf\u00e9/type", "/caf\u00e9"));
        AssertHasUnit(result, "/properties/caf\u00e9/type", "/caf\u00e9", AbsolutePrefix + "/properties/caf%C3%A9/type");
    }

    [Fact]
    public void A_caret_in_a_pattern_properties_key_is_percent_encoded_only_in_the_absolute_keyword_location()
    {
        EvaluationResult result = Evaluate("""{ "patternProperties": { "^a": { "type": "string" } } }""", """{ "ab": 1 }""");

        AssertUnits(result, ("/patternProperties", ""), ("/patternProperties/^a/type", "/ab"));
        AssertHasUnit(result, "/patternProperties/^a/type", "/ab", AbsolutePrefix + "/patternProperties/%5Ea/type");
    }

    // A reference and the schema false it names share one unit.
    [Theory]
    [InlineData("$ref")]
    [InlineData("$dynamicRef")]
    public void A_reference_to_the_schema_false_shares_one_unit_with_it_that_ends_in_the_name_of_the_reference_keyword(string keyword)
    {
        EvaluationResult result = Evaluate($$"""{ "{{keyword}}": "#/$defs/f", "$defs": { "f": false } }""", "1");

        Assert.False(result.Valid);
        OutputUnit unit = Assert.Single(result.Errors);
        Assert.Equal("/" + keyword, unit.KeywordLocation);
        Assert.Equal(AbsolutePrefix + "/$defs/f", unit.AbsoluteKeywordLocation);
        Assert.Equal("", unit.InstanceLocation);
    }

    // The only value of $recursiveRef is "#", and the root of the resource that holds the keyword is an object, so it never names false.
    [Fact]
    public void A_recursive_reference_has_a_unit_of_its_own_that_ends_in_its_own_name()
    {
        EvaluationResult result = Evaluate(
            """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "type": "object", "properties": { "a": { "$recursiveRef": "#" } } }""",
            """{ "a": 1 }""");

        Assert.False(result.Valid);
        Assert.Equal(
            [("/properties", ""), ("/properties/a/$recursiveRef", "/a"), ("/properties/a/$recursiveRef/type", "/a")],
            result.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation)).Order());
    }
}
