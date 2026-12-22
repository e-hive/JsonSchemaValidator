using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The keywords "unevaluatedProperties" and "unevaluatedItems", by section 11 and section 7.7.1.2 of the JSON Schema
/// Core standard for 2020-12, and the units of <see cref="EvaluationResult.Errors"/>: one for each keyword that failed and is
/// part of why the instance is not valid. The order of the units is not promised, so no test depends on it.
/// </summary>
public class UnevaluatedTests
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

    private static void AssertValid(string schemaText, string instanceJson)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson);

        Assert.True(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Asserts that the result is not valid and that its units are exactly the given pairs of keyword location
    /// and instance location, in any order. Also checks the fields every unit must have.
    /// </summary>
    private static void AssertUnits(EvaluationResult result, params (string KeywordLocation, string InstanceLocation)[] expected)
    {
        Assert.False(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.All(result.Errors, unit =>
        {
            Assert.NotNull(unit.KeywordLocation);
            Assert.NotNull(unit.InstanceLocation);
            Assert.NotNull(unit.AbsoluteKeywordLocation);
            Assert.False(string.IsNullOrEmpty(unit.Error));

            // Through a reference the absolute location names the schema the reference reached, so only a
            // location with no reference in it is checked here.
            bool passesThroughReference = unit.KeywordLocation.Contains("$ref", StringComparison.Ordinal)
                || unit.KeywordLocation.Contains("$dynamicRef", StringComparison.Ordinal);
            if (!passesThroughReference && PointerThatNeedsNoEncoding.IsMatch(unit.KeywordLocation))
            {
                Assert.Equal(AbsolutePrefix + unit.KeywordLocation, unit.AbsoluteKeywordLocation);
            }
        });

        List<(string, string)> expectedSorted = expected
            .Select(pair => (pair.KeywordLocation, pair.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal)
            .ThenBy(pair => pair.Item2, StringComparer.Ordinal)
            .ToList();
        List<(string, string)> actualSorted = result.Errors
            .Select(unit => (unit.KeywordLocation, unit.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal)
            .ThenBy(pair => pair.Item2, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(expectedSorted, actualSorted);
    }

    // unevaluatedProperties with nothing else in the schema.

    [Fact]
    public void Unevaluated_properties_false_with_no_other_keyword_accepts_an_empty_object()
    {
        AssertValid("""{ "unevaluatedProperties": false }""", "{}");
    }

    [Fact]
    public void Unevaluated_properties_false_gives_one_unit_for_each_property_it_rejects()
    {
        // With the schema false, the keyword and the schema share one unit at each rejected place.
        EvaluationResult result = Evaluate("""{ "unevaluatedProperties": false }""", """{ "a": 1, "b": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/a"), ("/unevaluatedProperties", "/b"));
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[ 1, 2 ]")]
    public void Unevaluated_properties_ignores_an_instance_that_is_not_an_object(string instanceJson)
    {
        AssertValid("""{ "unevaluatedProperties": false }""", instanceJson);
    }

    // Adjacent keywords.

    private const string AdjacentPropertiesSchema = """{ "properties": { "foo": true }, "unevaluatedProperties": false }""";

    [Fact]
    public void Unevaluated_properties_sees_adjacent_properties()
    {
        AssertValid(AdjacentPropertiesSchema, """{ "foo": 1 }""");
    }

    [Fact]
    public void Unevaluated_properties_rejects_a_property_adjacent_properties_does_not_name()
    {
        EvaluationResult result = Evaluate(AdjacentPropertiesSchema, """{ "foo": 1, "bar": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/bar"));
    }

    [Fact]
    public void Unevaluated_properties_sees_adjacent_pattern_properties()
    {
        const string schema = """{ "patternProperties": { "^f": true }, "unevaluatedProperties": false }""";

        AssertValid(schema, """{ "foo": 1, "fizz": 2 }""");
        AssertUnits(Evaluate(schema, """{ "foo": 1, "bar": 2 }"""), ("/unevaluatedProperties", "/bar"));
    }

    [Fact]
    public void Unevaluated_properties_sees_adjacent_additional_properties()
    {
        AssertValid("""{ "properties": { "foo": true }, "additionalProperties": true, "unevaluatedProperties": false }""", """{ "foo": 1, "bar": 2 }""");
    }

    // A schema that is not false.

    private const string StringOnlySchema = """{ "properties": { "foo": true }, "unevaluatedProperties": { "type": "string" } }""";

    [Fact]
    public void Unevaluated_properties_with_a_schema_accepts_properties_that_match_it()
    {
        AssertValid(StringOnlySchema, """{ "foo": 1, "bar": "text" }""");
    }

    [Fact]
    public void Unevaluated_properties_with_a_schema_has_a_unit_at_the_object_and_the_failed_keyword_has_one_at_the_property()
    {
        EvaluationResult result = Evaluate(StringOnlySchema, """{ "foo": 1, "bar": 2, "baz": "text" }""");

        AssertUnits(result, ("/unevaluatedProperties", ""), ("/unevaluatedProperties/type", "/bar"));
    }

    // References.

    private const string ReferenceSchema = """
        {
          "$defs": { "base": { "properties": { "foo": true } } },
          "$ref": "#/$defs/base",
          "unevaluatedProperties": false
        }
        """;

    [Fact]
    public void Unevaluated_properties_sees_properties_reached_through_ref()
    {
        AssertValid(ReferenceSchema, """{ "foo": 1 }""");
    }

    [Fact]
    public void Unevaluated_properties_rejects_a_property_the_ref_target_does_not_name()
    {
        EvaluationResult result = Evaluate(ReferenceSchema, """{ "foo": 1, "bar": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/bar"));
    }

    [Fact]
    public void Unevaluated_properties_sees_properties_reached_through_dynamic_ref()
    {
        // The dynamic anchor is in the only schema resource, so "#addons" reaches "$defs/base".
        const string schema = """
            {
              "$defs": { "base": { "$dynamicAnchor": "addons", "properties": { "foo": true } } },
              "$dynamicRef": "#addons",
              "unevaluatedProperties": false
            }
            """;

        AssertValid(schema, """{ "foo": 1 }""");
        AssertUnits(Evaluate(schema, """{ "foo": 1, "bar": 2 }"""), ("/unevaluatedProperties", "/bar"));
    }

    // In-place applicators.

    [Fact]
    public void Unevaluated_properties_sees_properties_under_all_of()
    {
        const string schema = """{ "allOf": [ { "properties": { "foo": true } } ], "unevaluatedProperties": false }""";

        AssertValid(schema, """{ "foo": 1 }""");
        AssertUnits(Evaluate(schema, """{ "foo": 1, "bar": 2 }"""), ("/unevaluatedProperties", "/bar"));
    }

    [Fact]
    public void Unevaluated_properties_sees_properties_at_any_depth()
    {
        const string schema = """
            {
              "$defs": { "deep": { "anyOf": [ { "properties": { "foo": true } } ] } },
              "allOf": [ { "allOf": [ { "$ref": "#/$defs/deep" } ] } ],
              "unevaluatedProperties": false
            }
            """;

        AssertValid(schema, """{ "foo": 1 }""");
        AssertUnits(Evaluate(schema, """{ "foo": 1, "bar": 2 }"""), ("/unevaluatedProperties", "/bar"));
    }

    private const string AnyOfSchema = """
        {
          "anyOf": [
            { "properties": { "foo": true }, "required": [ "foo" ] },
            { "properties": { "bar": true }, "required": [ "qux" ] }
          ],
          "unevaluatedProperties": false
        }
        """;

    [Fact]
    public void Unevaluated_properties_sees_a_passing_any_of_branch()
    {
        AssertValid(AnyOfSchema, """{ "foo": 1 }""");
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_a_failed_any_of_branch_even_though_its_properties_named_the_property()
    {
        // The second branch fails because "qux" is missing, so its annotations are dropped (Core 7.7.1.2).
        // "anyOf" passed, so the failed branch has no unit.
        EvaluationResult result = Evaluate(AnyOfSchema, """{ "foo": 1, "bar": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/bar"));
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_a_failed_all_of_branch()
    {
        // The branch fails at "foo", so it gives no annotation and "foo" is not evaluated.
        const string schema = """{ "allOf": [ { "properties": { "foo": { "type": "string" } } } ], "unevaluatedProperties": false }""";

        EvaluationResult result = Evaluate(schema, """{ "foo": 1 }""");

        AssertUnits(result,
            ("/allOf", ""),
            ("/allOf/0/properties", ""),
            ("/allOf/0/properties/foo/type", "/foo"),
            ("/unevaluatedProperties", "/foo"));
    }

    private const string OneOfSchema = """
        {
          "oneOf": [
            { "properties": { "foo": true }, "required": [ "foo" ] },
            { "properties": { "bar": true }, "required": [ "bar" ] }
          ],
          "unevaluatedProperties": false
        }
        """;

    [Theory]
    [InlineData("""{ "foo": 1 }""")]
    [InlineData("""{ "bar": 1 }""")]
    public void Unevaluated_properties_sees_the_one_of_branch_that_passed(string instanceJson)
    {
        AssertValid(OneOfSchema, instanceJson);
    }

    [Fact]
    public void Unevaluated_properties_rejects_a_property_the_passing_one_of_branch_does_not_name()
    {
        EvaluationResult result = Evaluate(OneOfSchema, """{ "foo": 1, "baz": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/baz"));
    }

    // if, then and else.

    private const string IfThenElseSchema = """
        {
          "if": { "properties": { "foo": { "const": "then" } }, "required": [ "foo" ] },
          "then": { "properties": { "bar": true } },
          "else": { "properties": { "baz": true } },
          "unevaluatedProperties": false
        }
        """;

    [Theory]
    [InlineData("""{ "foo": "then", "bar": 1 }""")]
    [InlineData("""{ "baz": 1 }""")]
    public void Unevaluated_properties_sees_if_when_it_passed_and_the_branch_that_applied(string instanceJson)
    {
        AssertValid(IfThenElseSchema, instanceJson);
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_if_when_it_failed()
    {
        // "if" fails on "foo", so "else" applies and "foo" is not evaluated.
        EvaluationResult result = Evaluate(IfThenElseSchema, """{ "foo": "else", "baz": 1 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/foo"));
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_the_branch_that_did_not_apply()
    {
        // "if" passes, so "then" applies and "else" is not evaluated. "baz" is not evaluated.
        EvaluationResult result = Evaluate(IfThenElseSchema, """{ "foo": "then", "baz": 1 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/baz"));
    }

    private const string IfAloneSchema = """{ "if": { "properties": { "foo": { "const": "a" } } }, "unevaluatedProperties": false }""";

    [Fact]
    public void Unevaluated_properties_sees_if_that_passed_with_no_then_or_else()
    {
        AssertValid(IfAloneSchema, """{ "foo": "a" }""");
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_if_that_failed_with_no_then_or_else()
    {
        // A failure under "if" has no unit, because "if" never makes an instance not valid, but "foo" is not evaluated.
        EvaluationResult result = Evaluate(IfAloneSchema, """{ "foo": "b" }""");

        AssertUnits(result, ("/unevaluatedProperties", "/foo"));
    }

    // dependentSchemas.

    private const string DependentSchemasSchema = """
        {
          "properties": { "foo": true },
          "dependentSchemas": { "foo": { "properties": { "bar": true } } },
          "unevaluatedProperties": false
        }
        """;

    [Fact]
    public void Unevaluated_properties_sees_dependent_schemas_that_applied()
    {
        AssertValid(DependentSchemasSchema, """{ "foo": 1, "bar": 2 }""");
    }

    [Fact]
    public void Unevaluated_properties_does_not_see_dependent_schemas_that_did_not_apply()
    {
        EvaluationResult result = Evaluate(DependentSchemasSchema, """{ "bar": 2 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/bar"));
    }

    // not.

    [Fact]
    public void Unevaluated_properties_does_not_see_under_not()
    {
        // The inner "not" fails, so the outer "not" passes. Nothing under "not" gives an annotation.
        EvaluationResult result = Evaluate("""{ "not": { "not": { "properties": { "foo": true } } }, "unevaluatedProperties": false }""", """{ "foo": 1 }""");

        AssertUnits(result, ("/unevaluatedProperties", "/foo"));
    }

    // Cousins.

    [Fact]
    public void Unevaluated_properties_in_one_all_of_branch_does_not_see_properties_of_a_sibling_branch()
    {
        EvaluationResult result = Evaluate("""{ "allOf": [ { "properties": { "foo": true } }, { "unevaluatedProperties": false } ] }""", """{ "foo": 1 }""");

        AssertUnits(result, ("/allOf", ""), ("/allOf/1/unevaluatedProperties", "/foo"));
    }

    // Nested unevaluatedProperties.

    [Fact]
    public void An_outer_unevaluated_properties_sees_what_a_nested_one_evaluated()
    {
        const string schema = """
            {
              "allOf": [ { "properties": { "foo": true }, "unevaluatedProperties": true } ],
              "unevaluatedProperties": false
            }
            """;

        AssertValid(schema, """{ "foo": 1, "bar": 2 }""");
    }

    [Fact]
    public void A_nested_unevaluated_properties_with_a_schema_that_failed_gives_the_outer_one_nothing()
    {
        const string schema = """
            {
              "allOf": [ { "properties": { "foo": true }, "unevaluatedProperties": { "type": "string" } } ],
              "unevaluatedProperties": false
            }
            """;

        AssertValid(schema, """{ "foo": 1, "bar": "text" }""");

        // The branch fails at "bar", so it gives the outer keyword no annotation, and "foo" and "bar" are not evaluated.
        EvaluationResult result = Evaluate(schema, """{ "foo": 1, "bar": 2 }""");

        AssertUnits(result,
            ("/allOf", ""),
            ("/allOf/0/unevaluatedProperties", ""),
            ("/allOf/0/unevaluatedProperties/type", "/bar"),
            ("/unevaluatedProperties", "/foo"),
            ("/unevaluatedProperties", "/bar"));
    }

    // Each schema object has its own scope.

    [Fact]
    public void Unevaluated_properties_in_a_subschema_applies_to_the_property_value_and_reports_its_place()
    {
        const string schema = """{ "properties": { "foo": { "properties": { "bar": true }, "unevaluatedProperties": false } } }""";

        AssertValid(schema, """{ "foo": { "bar": 1 }, "other": 2 }""");
        AssertUnits(Evaluate(schema, """{ "foo": { "bar": 1, "baz": 2 } }"""),
            ("/properties", ""),
            ("/properties/foo/unevaluatedProperties", "/foo/baz"));
    }

    // unevaluatedItems with nothing else in the schema.

    [Fact]
    public void Unevaluated_items_false_with_no_other_keyword_accepts_an_empty_array()
    {
        AssertValid("""{ "unevaluatedItems": false }""", "[]");
    }

    [Fact]
    public void Unevaluated_items_false_gives_one_unit_for_each_item_it_rejects()
    {
        EvaluationResult result = Evaluate("""{ "unevaluatedItems": false }""", "[ 1, 2 ]");

        AssertUnits(result, ("/unevaluatedItems", "/0"), ("/unevaluatedItems", "/1"));
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("false")]
    [InlineData("""{ "a": 1 }""")]
    public void Unevaluated_items_ignores_an_instance_that_is_not_an_array(string instanceJson)
    {
        AssertValid("""{ "unevaluatedItems": false }""", instanceJson);
    }

    // Adjacent keywords.

    private const string AdjacentPrefixItemsSchema = """{ "prefixItems": [ true ], "unevaluatedItems": false }""";

    [Fact]
    public void Unevaluated_items_sees_adjacent_prefix_items()
    {
        AssertValid(AdjacentPrefixItemsSchema, "[ 1 ]");
    }

    [Fact]
    public void Unevaluated_items_rejects_an_item_after_adjacent_prefix_items()
    {
        EvaluationResult result = Evaluate(AdjacentPrefixItemsSchema, "[ 1, 2, 3 ]");

        AssertUnits(result, ("/unevaluatedItems", "/1"), ("/unevaluatedItems", "/2"));
    }

    [Theory]
    [InlineData("""{ "items": true, "unevaluatedItems": false }""", "[ 1, 2, 3 ]")]
    [InlineData("""{ "prefixItems": [ { "type": "string" } ], "items": { "type": "integer" }, "unevaluatedItems": false }""", """[ "a", 1, 2 ]""")]
    public void Unevaluated_items_sees_adjacent_items_and_prefix_items(string schemaText, string instanceJson)
    {
        AssertValid(schemaText, instanceJson);
    }

    private const string ContainsSchema = """{ "contains": { "type": "string" }, "unevaluatedItems": false }""";

    [Fact]
    public void Unevaluated_items_sees_the_items_contains_matched()
    {
        AssertValid(ContainsSchema, """[ "a", "b" ]""");
    }

    [Fact]
    public void Unevaluated_items_rejects_the_items_contains_did_not_match()
    {
        EvaluationResult result = Evaluate(ContainsSchema, """[ "a", 1, "b", 2 ]""");

        AssertUnits(result, ("/unevaluatedItems", "/1"), ("/unevaluatedItems", "/3"));
    }

    [Fact]
    public void Unevaluated_items_rejects_every_item_when_contains_matched_none()
    {
        // No item matched, so "contains" evaluated no item, whether or not its failure drops its annotation.
        EvaluationResult result = Evaluate(ContainsSchema, "[ 1, 2 ]");

        AssertUnits(result, ("/contains", ""), ("/unevaluatedItems", "/0"), ("/unevaluatedItems", "/1"));
    }

    // A schema that is not false.

    private const string ItemsStringOnlySchema = """{ "prefixItems": [ true ], "unevaluatedItems": { "type": "string" } }""";

    [Fact]
    public void Unevaluated_items_with_a_schema_accepts_items_that_match_it()
    {
        AssertValid(ItemsStringOnlySchema, """[ 1, "a", "b" ]""");
    }

    [Fact]
    public void Unevaluated_items_with_a_schema_has_a_unit_at_the_array_and_the_failed_keyword_has_one_at_the_item()
    {
        EvaluationResult result = Evaluate(ItemsStringOnlySchema, """[ 1, "a", 2 ]""");

        AssertUnits(result, ("/unevaluatedItems", ""), ("/unevaluatedItems/type", "/2"));
    }

    [Fact]
    public void Unevaluated_items_with_a_schema_does_not_apply_to_items_contains_matched()
    {
        const string schema = """{ "contains": { "type": "string" }, "unevaluatedItems": { "type": "integer" } }""";

        AssertValid(schema, """[ "a", 1 ]""");
        AssertUnits(Evaluate(schema, """[ "a", true ]"""), ("/unevaluatedItems", ""), ("/unevaluatedItems/type", "/1"));
    }

    // References.

    [Fact]
    public void Unevaluated_items_sees_prefix_items_reached_through_ref()
    {
        const string schema = """
            {
              "$defs": { "pair": { "prefixItems": [ true, true ] } },
              "$ref": "#/$defs/pair",
              "unevaluatedItems": false
            }
            """;

        AssertValid(schema, "[ 1, 2 ]");
        AssertUnits(Evaluate(schema, "[ 1, 2, 3 ]"), ("/unevaluatedItems", "/2"));
    }

    // In-place applicators.

    [Fact]
    public void Unevaluated_items_sees_prefix_items_under_all_of()
    {
        const string schema = """{ "allOf": [ { "prefixItems": [ true ] } ], "unevaluatedItems": false }""";

        AssertValid(schema, "[ 1 ]");
        AssertUnits(Evaluate(schema, "[ 1, 2 ]"), ("/unevaluatedItems", "/1"));
    }

    private const string ItemsAnyOfSchema = """
        {
          "anyOf": [
            { "prefixItems": [ true ] },
            { "prefixItems": [ true, { "type": "string" } ] }
          ],
          "unevaluatedItems": false
        }
        """;

    [Fact]
    public void Unevaluated_items_sees_every_any_of_branch_that_passed()
    {
        AssertValid(ItemsAnyOfSchema, """[ 1, "a" ]""");
    }

    [Fact]
    public void Unevaluated_items_does_not_see_a_failed_any_of_branch_even_though_its_prefix_items_reached_the_item()
    {
        EvaluationResult result = Evaluate(ItemsAnyOfSchema, "[ 1, 2 ]");

        AssertUnits(result, ("/unevaluatedItems", "/1"));
    }

    [Fact]
    public void Unevaluated_items_does_not_see_a_failed_all_of_branch()
    {
        const string schema = """{ "allOf": [ { "prefixItems": [ { "type": "string" } ] } ], "unevaluatedItems": false }""";

        EvaluationResult result = Evaluate(schema, "[ 1 ]");

        AssertUnits(result,
            ("/allOf", ""),
            ("/allOf/0/prefixItems", ""),
            ("/allOf/0/prefixItems/0/type", "/0"),
            ("/unevaluatedItems", "/0"));
    }

    private const string ItemsOneOfSchema = """
        {
          "oneOf": [
            { "prefixItems": [ { "const": "a" } ] },
            { "prefixItems": [ { "const": "b" }, true ] }
          ],
          "unevaluatedItems": false
        }
        """;

    [Theory]
    [InlineData("""[ "a" ]""")]
    [InlineData("""[ "b", 1 ]""")]
    public void Unevaluated_items_sees_the_one_of_branch_that_passed(string instanceJson)
    {
        AssertValid(ItemsOneOfSchema, instanceJson);
    }

    [Fact]
    public void Unevaluated_items_does_not_see_a_one_of_branch_that_failed()
    {
        EvaluationResult result = Evaluate(ItemsOneOfSchema, """[ "a", 1 ]""");

        AssertUnits(result, ("/unevaluatedItems", "/1"));
    }

    // if, then and else.

    private const string ItemsIfThenSchema = """
        {
          "if": { "prefixItems": [ { "const": "a" } ] },
          "then": { "prefixItems": [ true, true ] },
          "unevaluatedItems": false
        }
        """;

    [Fact]
    public void Unevaluated_items_sees_if_that_passed_and_then()
    {
        AssertValid(ItemsIfThenSchema, """[ "a", 1 ]""");
    }

    [Fact]
    public void Unevaluated_items_rejects_an_item_after_what_if_and_then_evaluated()
    {
        EvaluationResult result = Evaluate(ItemsIfThenSchema, """[ "a", 1, 2 ]""");

        AssertUnits(result, ("/unevaluatedItems", "/2"));
    }

    [Fact]
    public void Unevaluated_items_does_not_see_if_that_failed()
    {
        EvaluationResult result = Evaluate(ItemsIfThenSchema, """[ "b" ]""");

        AssertUnits(result, ("/unevaluatedItems", "/0"));
    }

    [Fact]
    public void Unevaluated_items_sees_if_that_passed_with_no_then_or_else()
    {
        const string schema = """{ "if": { "prefixItems": [ { "const": "a" } ] }, "unevaluatedItems": false }""";

        AssertValid(schema, """[ "a" ]""");
        AssertUnits(Evaluate(schema, """[ "b" ]"""), ("/unevaluatedItems", "/0"));
    }

    [Fact]
    public void Unevaluated_items_sees_else_when_if_failed()
    {
        const string schema = """
            {
              "if": { "prefixItems": [ { "const": "a" } ] },
              "else": { "prefixItems": [ true ] },
              "unevaluatedItems": false
            }
            """;

        AssertValid(schema, """[ "b" ]""");
        AssertUnits(Evaluate(schema, """[ "b", 1 ]"""), ("/unevaluatedItems", "/1"));
    }

    // not.

    [Fact]
    public void Unevaluated_items_does_not_see_under_not()
    {
        EvaluationResult result = Evaluate("""{ "not": { "not": { "prefixItems": [ true ] } }, "unevaluatedItems": false }""", "[ 1 ]");

        AssertUnits(result, ("/unevaluatedItems", "/0"));
    }

    // Cousins.

    [Fact]
    public void Unevaluated_items_in_one_all_of_branch_does_not_see_prefix_items_of_a_sibling_branch()
    {
        EvaluationResult result = Evaluate("""{ "allOf": [ { "prefixItems": [ true ] }, { "unevaluatedItems": false } ] }""", "[ 1 ]");

        AssertUnits(result, ("/allOf", ""), ("/allOf/1/unevaluatedItems", "/0"));
    }

    // Nested unevaluatedItems.

    [Fact]
    public void An_outer_unevaluated_items_sees_what_a_nested_one_evaluated()
    {
        const string schema = """
            {
              "allOf": [ { "prefixItems": [ true ], "unevaluatedItems": true } ],
              "unevaluatedItems": false
            }
            """;

        AssertValid(schema, "[ 1, 2, 3 ]");
    }

    [Fact]
    public void Unevaluated_items_in_a_subschema_applies_to_the_item_and_reports_its_place()
    {
        const string schema = """{ "items": { "prefixItems": [ true ], "unevaluatedItems": false } }""";

        AssertValid(schema, "[ [ 1 ], [ 2 ] ]");
        AssertUnits(Evaluate(schema, "[ [ 1 ], [ 2, 3 ] ]"),
            ("/items", ""),
            ("/items/unevaluatedItems", "/1/1"));
    }
}
