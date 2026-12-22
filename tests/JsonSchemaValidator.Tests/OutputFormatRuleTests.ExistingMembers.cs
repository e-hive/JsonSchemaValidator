using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// Small schemas and instances, used by the theories that check a rule on many results.
    /// Valid and not valid results, every applicator, boolean schemas, references and annotation keywords.
    /// </summary>
    private static readonly (string Schema, string Instance)[] SmallCases =
    [
        ("{}", "1"),
        ("true", "1"),
        ("false", "1"),
        ("""{ "type": "string" }""", "1"),
        ("""{ "type": "integer", "minimum": 5, "title": "T" }""", "1"),
        ("""{ "properties": { "a": { "type": "string", "minimum": 5 }, "b": true }, "required": [ "c" ] }""", """{ "a": 1, "b": 2 }"""),
        ("""{ "properties": { "a": { "type": "string", "title": "A" }, "b": true } }""", """{ "a": "x", "b": 2 }"""),
        ("""{ "items": { "type": "integer" }, "prefixItems": [ { "type": "string" } ] }""", """[ "x", 1, "y" ]"""),
        ("""{ "items": { "title": "I" }, "prefixItems": [ { "type": "string" } ] }""", """[ "x", 1, 2 ]"""),
        ("""{ "anyOf": [ { "type": "string" }, { "minimum": 0, "title": "non-negative" } ] }""", "3"),
        ("""{ "anyOf": [ { "type": "string" }, { "minimum": 0 } ] }""", "-3"),
        ("""{ "oneOf": [ { "type": "integer" }, { "minimum": 0 } ] }""", "3"),
        ("""{ "oneOf": [ { "type": "integer" }, { "type": "string" } ] }""", "null"),
        ("""{ "oneOf": [ { "type": "integer", "title": "I" }, { "type": "string" } ] }""", "1"),
        ("""{ "not": { "type": "string", "title": "S" } }""", "1"),
        ("""{ "not": { "type": "integer" } }""", "1"),
        ("""{ "if": { "minimum": 10 }, "then": { "multipleOf": 2 }, "else": { "maximum": 5 } }""", "7"),
        ("""{ "if": { "minimum": 10, "title": "big" }, "then": { "multipleOf": 2 }, "else": { "maximum": 5 } }""", "12"),
        ("""{ "contains": { "type": "string" }, "minContains": 2, "maxContains": 3 }""", """[ "a", 1, "b", "c", "d" ]"""),
        ("""{ "contains": { "type": "string" }, "minContains": 2, "maxContains": 3 }""", """[ "a", 1, "b" ]"""),
        ("""{ "contains": { "type": "string" } }""", "[]"),
        ("""{ "additionalProperties": false, "properties": { "a": true } }""", """{ "a": 1, "b": 2, "c": 3 }"""),
        ("""{ "additionalProperties": { "title": "extra" }, "patternProperties": { "^p": true } }""", """{ "p1": 1, "q": 2 }"""),
        ("""{ "patternProperties": { "^x": { "type": "integer" } }, "unevaluatedProperties": false }""", """{ "x1": "s", "y": 1 }"""),
        ("""{ "$ref": "#/$defs/point", "$defs": { "point": { "type": "object", "required": [ "x" ], "minProperties": 2 } } }""", "{}"),
        ("""{ "$ref": "#/$defs/point", "$defs": { "point": { "type": "object", "title": "P" } } }""", "{}"),
        ("""{ "$ref": "#/$defs/f", "$defs": { "f": false } }""", "1"),
        ("""{ "propertyNames": { "maxLength": 1, "title": "N" } }""", """{ "ab": 1, "c": 2 }"""),
        ("""{ "propertyNames": { "maxLength": 2, "title": "N" } }""", """{ "ab": 1, "c": 2 }"""),
        ("""{ "dependentSchemas": { "a": { "required": [ "b" ] } }, "dependentRequired": { "c": [ "d" ] } }""", """{ "a": 1, "c": 2 }"""),
        ("""{ "allOf": [ { "examples": [ 1 ], "default": 0 }, { "description": "D" } ], "examples": [ 2 ] }""", "5"),
        ("""{ "unevaluatedItems": false, "prefixItems": [ true ] }""", "[ 1, 2 ]"),
        ("""{ "unevaluatedItems": { "title": "rest" }, "prefixItems": [ true ] }""", "[ 1, 2 ]"),
        ("""{ "$dynamicRef": "#node", "$defs": { "n": { "$dynamicAnchor": "node", "type": "array", "items": { "$dynamicRef": "#node" } } } }""", "[ [ 1 ], [] ]"),
        ("""{ "$dynamicRef": "#node", "$defs": { "n": { "$dynamicAnchor": "node", "type": "array", "items": { "$dynamicRef": "#node" } } } }""", "[ [ [] ], [] ]"),
        ("""{ "format": "ipv4", "contentMediaType": "application/json", "contentEncoding": "base64", "contentSchema": { "type": "object" } }""", "\"x\""),
        ("""{ "uniqueItems": true, "enum": [ [ 1, 1 ], [ 1 ] ], "const": [ 1 ] }""", "[ 1, 1 ]"),
        ("""{ "deprecated": true, "readOnly": true, "writeOnly": false, "x-unknown": { "k": [ 1 ] }, "$comment": "c" }""", "1"),
    ];

    public static TheoryData<string, string> SmallCaseData()
    {
        TheoryData<string, string> data = [];
        foreach ((string schema, string instance) in SmallCases)
        {
            data.Add(schema, instance);
        }

        return data;
    }

    /// <summary>
    /// The rule in each format of the members every format uses: Valid, Errors, the three locations and Error.
    /// </summary>
    public class ExistingMembers
    {
        // EvaluationResult.Valid.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Valid_is_the_instance_result_in_every_format(string schemaText, string instanceJson)
        {
            bool expected = EvaluateTwoArgument(schemaText, instanceJson).Valid;

            foreach (OutputFormat outputFormat in AllFormats)
            {
                Assert.Equal(expected, Evaluate(schemaText, instanceJson, outputFormat).Valid);
            }
        }

        // EvaluationResult.Errors.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Errors_is_always_empty_in_flag(string schemaText, string instanceJson)
        {
            EvaluationResult result = Evaluate(schemaText, instanceJson, OutputFormat.Flag);

            Assert.NotNull(result.Errors);
            Assert.Empty(result.Errors);
        }

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Errors_in_basic_is_empty_when_valid_and_otherwise_holds_failed_units_with_a_message(string schemaText, string instanceJson)
        {
            EvaluationResult result = Evaluate(schemaText, instanceJson, OutputFormat.Basic);

            if (result.Valid)
            {
                Assert.Empty(result.Errors);
                return;
            }

            Assert.NotEmpty(result.Errors);
            Assert.All(result.Errors, unit =>
            {
                Assert.False(unit.Valid);
                Assert.False(string.IsNullOrEmpty(unit.Error));
                Assert.Null(unit.Annotation);
            });
        }

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Errors_in_basic_holds_exactly_the_units_the_two_argument_evaluate_gives(string schemaText, string instanceJson)
        {
            Validator validator = CreateValidator(schemaText);
            JsonElement instance = Parse(instanceJson);

            EvaluationResult twoArgument = validator.Evaluate(SchemaUri, instance);
            EvaluationResult basic = validator.Evaluate(SchemaUri, instance, OutputFormat.Basic);

            Assert.Equal(twoArgument.Valid, basic.Valid);
            Assert.Equal(Sorted(twoArgument.Errors.Select(ErrorKey)), Sorted(basic.Errors.Select(ErrorKey)));
        }

        [Fact]
        public void Errors_in_basic_holds_exactly_the_units_the_two_argument_evaluate_gives_with_assert_format()
        {
            ValidatorOptions options = new() { AssertFormat = true };
            Validator validator = CreateValidator("""{ "properties": { "address": { "format": "ipv4", "title": "A" } } }""", options);
            JsonElement instance = Parse("""{ "address": "not an address" }""");

            EvaluationResult twoArgument = validator.Evaluate(SchemaUri, instance);
            EvaluationResult basic = validator.Evaluate(SchemaUri, instance, OutputFormat.Basic);

            Assert.False(basic.Valid);
            Assert.Equal(Sorted(twoArgument.Errors.Select(ErrorKey)), Sorted(basic.Errors.Select(ErrorKey)));
        }

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Errors_in_detailed_is_empty_when_valid_and_otherwise_holds_only_failed_units(string schemaText, string instanceJson)
        {
            EvaluationResult result = Evaluate(schemaText, instanceJson, OutputFormat.Detailed);

            if (result.Valid)
            {
                Assert.Empty(result.Errors);
                return;
            }

            Assert.NotEmpty(result.Errors);
            Assert.All(Walk(result.Errors), entry => Assert.False(entry.Unit.Valid));
        }

        [Fact]
        public void Errors_in_detailed_can_hold_a_unit_that_stands_for_a_schema()
        {
            // The schema at /properties/a fails three times, so its node has three nested results and Detailed keeps it.
            // It has no Error of its own, because it stands for an object schema.
            EvaluationResult threeFailures = Evaluate("""{ "properties": { "a": { "type": "string", "minimum": 5, "multipleOf": 2 } } }""", """{ "a": 1 }""", OutputFormat.Detailed);
            OutputUnit schemaNode = Assert.Single(threeFailures.Errors);
            Assert.Equal("/properties/a", schemaNode.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/properties/a", schemaNode.AbsoluteKeywordLocation);
            Assert.Equal("/a", schemaNode.InstanceLocation);
            Assert.False(schemaNode.Valid);
            Assert.Null(schemaNode.Error);
            Assert.Equal(
                Sorted(["/properties/a/multipleOf @ /a", "/properties/a/minimum @ /a", "/properties/a/type @ /a"]),
                LocationPairs(schemaNode.Errors));
        }

        [Fact]
        public void Errors_in_verbose_holds_one_unit_for_each_keyword_node_of_the_root_also_those_that_passed()
        {
            EvaluationResult result = Evaluate("""{ "type": "integer", "minimum": 5, "title": "T", "$comment": "no node" }""", "1", OutputFormat.Verbose);

            Assert.False(result.Valid);
            Assert.Equal(Sorted(["/minimum @ ", "/title @ ", "/type @ "]), LocationPairs(result.Errors));
            Assert.True(Assert.Single(result.Errors, unit => unit.KeywordLocation == "/type").Valid);
            Assert.True(Assert.Single(result.Errors, unit => unit.KeywordLocation == "/title").Valid);
            Assert.False(Assert.Single(result.Errors, unit => unit.KeywordLocation == "/minimum").Valid);
        }

        [Fact]
        public void Errors_in_verbose_is_empty_when_valid()
        {
            EvaluationResult result = Evaluate("""{ "type": "integer", "title": "T" }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Empty(result.Errors);
            Assert.Equal(Sorted(["/title @ ", "/type @ "]), LocationPairs(result.Annotations));
        }

        [Theory]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_root_schema_that_is_false_gives_one_unit_the_one_basic_gives(OutputFormat outputFormat)
        {
            EvaluationResult basic = Evaluate("false", "1", OutputFormat.Basic);
            EvaluationResult result = Evaluate("false", "1", outputFormat);

            OutputUnit basicUnit = Assert.Single(basic.Errors);
            OutputUnit unit = Assert.Single(result.Errors);
            Assert.False(result.Valid);
            Assert.Empty(result.Annotations);
            Assert.Equal(ErrorKey(basicUnit), ErrorKey(unit));
            Assert.Equal(string.Empty, unit.KeywordLocation);
            Assert.Equal(string.Empty, unit.InstanceLocation);
            Assert.Equal(AbsolutePrefix, unit.AbsoluteKeywordLocation);
            Assert.False(unit.Valid);
            Assert.Empty(unit.Errors);
            Assert.Empty(unit.Annotations);
        }

        // OutputUnit.KeywordLocation and AbsoluteKeywordLocation.

        [Fact]
        public void In_basic_an_annotation_unit_has_the_location_of_the_keyword_that_produced_it()
        {
            EvaluationResult result = Evaluate("""{ "properties": { "a": { "title": "A" } } }""", """{ "a": 1 }""", OutputFormat.Basic);

            Assert.True(result.Valid);
            Assert.Equal(Sorted(["/properties @ ", "/properties/a/title @ /a"]), LocationPairs(result.Annotations));
            OutputUnit title = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/properties/a/title");
            Assert.Equal(AbsolutePrefix + "/properties/a/title", title.AbsoluteKeywordLocation);
            OutputUnit properties = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/properties");
            Assert.Equal(AbsolutePrefix + "/properties", properties.AbsoluteKeywordLocation);
        }

        [Fact]
        public void In_basic_an_annotation_unit_through_a_reference_has_the_path_evaluation_took_and_the_keyword_own_absolute_location()
        {
            EvaluationResult result = Evaluate("""{ "$ref": "#/$defs/d", "$defs": { "d": { "description": "D" } } }""", "1", OutputFormat.Basic);

            OutputUnit unit = Assert.Single(result.Annotations);
            Assert.Equal("/$ref/description", unit.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/d/description", unit.AbsoluteKeywordLocation);
            Assert.Equal(string.Empty, unit.InstanceLocation);
        }

        [Theory]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void The_schema_node_a_reference_names_has_a_keyword_location_ending_in_ref_and_its_own_absolute_location(OutputFormat outputFormat)
        {
            // Two keywords fail in the schema $ref names, so its node has two nested results and stays in Detailed too.
            EvaluationResult result = Evaluate(
                """{ "$ref": "#/$defs/point", "$defs": { "point": { "type": "object", "required": [ "x" ], "minProperties": 2 } } }""",
                "{}",
                outputFormat);

            Assert.False(result.Valid);
            OutputUnit schemaNode = SingleUnit(result, "/$ref", "", AbsolutePrefix + "/$defs/point");
            Assert.False(schemaNode.Valid);
            Assert.Null(schemaNode.Error);
            OutputUnit required = Assert.Single(schemaNode.Errors, unit => unit.KeywordLocation == "/$ref/required");
            Assert.Equal(AbsolutePrefix + "/$defs/point/required", required.AbsoluteKeywordLocation);
            OutputUnit minProperties = Assert.Single(schemaNode.Errors, unit => unit.KeywordLocation == "/$ref/minProperties");
            Assert.Equal(AbsolutePrefix + "/$defs/point/minProperties", minProperties.AbsoluteKeywordLocation);
        }

        [Fact]
        public void In_verbose_the_reference_keyword_node_has_the_keyword_absolute_location_and_holds_the_schema_node()
        {
            EvaluationResult result = Evaluate(
                """{ "$ref": "#/$defs/point", "$defs": { "point": { "type": "object" } } }""",
                "{}",
                OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit keywordNode = Assert.Single(result.Annotations);
            Assert.Equal("/$ref", keywordNode.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$ref", keywordNode.AbsoluteKeywordLocation);
            OutputUnit schemaNode = Assert.Single(keywordNode.Annotations);
            Assert.Equal("/$ref", schemaNode.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/point", schemaNode.AbsoluteKeywordLocation);
            OutputUnit type = Assert.Single(schemaNode.Annotations);
            Assert.Equal("/$ref/type", type.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/point/type", type.AbsoluteKeywordLocation);
        }

        [Fact]
        public void In_verbose_the_schema_node_of_a_dynamic_reference_has_a_keyword_location_ending_in_dynamic_ref()
        {
            EvaluationResult result = Evaluate(
                """{ "$dynamicRef": "#node", "$defs": { "n": { "$dynamicAnchor": "node", "type": "integer" } } }""",
                "1",
                OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit keywordNode = Assert.Single(result.Annotations);
            Assert.Equal("/$dynamicRef", keywordNode.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$dynamicRef", keywordNode.AbsoluteKeywordLocation);
            OutputUnit schemaNode = Assert.Single(keywordNode.Annotations);
            Assert.Equal("/$dynamicRef", schemaNode.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/n", schemaNode.AbsoluteKeywordLocation);
            OutputUnit type = Assert.Single(schemaNode.Annotations);
            Assert.Equal("/$dynamicRef/type", type.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/n/type", type.AbsoluteKeywordLocation);
        }

        [Fact]
        public void In_verbose_a_schema_node_that_starts_a_schema_resource_has_that_resource_uri_as_its_absolute_location()
        {
            // The schema of then has its own $id, so its node is at https://example.com/inner#. The then node is at https://example.com/s#/then.
            EvaluationResult result = Evaluate(
                """{ "if": true, "then": { "$id": "https://example.com/inner", "type": "string" } }""",
                "\"x\"",
                OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit thenNode = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/then");
            Assert.Equal(AbsolutePrefix + "/then", thenNode.AbsoluteKeywordLocation);
            OutputUnit schemaNode = Assert.Single(thenNode.Annotations);
            Assert.Equal("/then", schemaNode.KeywordLocation);
            Assert.Equal("https://example.com/inner#", schemaNode.AbsoluteKeywordLocation);
            OutputUnit type = Assert.Single(schemaNode.Annotations);
            Assert.Equal("/then/type", type.KeywordLocation);
            Assert.Equal("https://example.com/inner#/type", type.AbsoluteKeywordLocation);
        }

        // OutputUnit.InstanceLocation.

        [Theory]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_schema_node_under_property_names_is_at_the_place_of_the_property_whose_name_it_checks(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate("""{ "propertyNames": { "maxLength": 1, "minLength": 2 } }""", """{ "ab": 1, "c": 2 }""", outputFormat);

            Assert.False(result.Valid);

            // Each name fails one keyword, so each schema node has one nested result. In Verbose both schema nodes are there.
            if (outputFormat == OutputFormat.Verbose)
            {
                OutputUnit keywordNode = Assert.Single(result.Errors);
                Assert.Equal("/propertyNames", keywordNode.KeywordLocation);
                Assert.Equal(string.Empty, keywordNode.InstanceLocation);
                Assert.Equal(Sorted(["/propertyNames @ /ab", "/propertyNames @ /c"]), LocationPairs(keywordNode.Errors));
            }

            Assert.Single(UnitsAt(result, "/propertyNames/maxLength", "/ab"));
            Assert.Single(UnitsAt(result, "/propertyNames/minLength", "/c"));
        }

        [Fact]
        public void In_verbose_a_schema_node_under_items_is_at_the_item()
        {
            EvaluationResult result = Evaluate("""{ "items": { "type": "integer" } }""", "[ 1, 2 ]", OutputFormat.Verbose);

            OutputUnit items = Assert.Single(result.Annotations);
            Assert.Equal(string.Empty, items.InstanceLocation);
            Assert.Equal(Sorted(["/items @ /0", "/items @ /1"]), LocationPairs(items.Annotations));
            Assert.Single(UnitsAt(result, "/items/type", "/0"));
            Assert.Single(UnitsAt(result, "/items/type", "/1"));
        }

        // OutputUnit.Error.

        [Fact]
        public void In_basic_error_is_set_on_every_error_unit_and_null_on_every_annotation_unit()
        {
            EvaluationResult failed = Evaluate("""{ "properties": { "a": { "type": "string" } }, "title": "T" }""", """{ "a": 1 }""", OutputFormat.Basic);
            EvaluationResult passed = Evaluate("""{ "properties": { "a": { "type": "string" } }, "title": "T" }""", """{ "a": "x" }""", OutputFormat.Basic);

            Assert.NotEmpty(failed.Errors);
            Assert.All(failed.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));
            Assert.NotEmpty(passed.Annotations);
            Assert.All(passed.Annotations, unit => Assert.Null(unit.Error));
        }

        [Theory]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Error_is_set_on_a_failed_boolean_schema_false_and_null_on_a_failed_object_schema(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ false, { "type": "string", "minimum": 2, "multipleOf": 2 } ] }""", "1", outputFormat);

            Assert.False(result.Valid);
            OutputUnit falseSchema = Assert.Single(UnitsAt(result, "/allOf/0", ""));
            Assert.False(falseSchema.Valid);
            Assert.False(string.IsNullOrEmpty(falseSchema.Error));
            OutputUnit objectSchema = Assert.Single(UnitsAt(result, "/allOf/1", ""));
            Assert.False(objectSchema.Valid);
            Assert.Null(objectSchema.Error);
            OutputUnit failedKeyword = Assert.Single(UnitsAt(result, "/allOf/1/type", ""));
            Assert.False(string.IsNullOrEmpty(failedKeyword.Error));
        }

        [Fact]
        public void In_verbose_error_is_null_on_every_unit_that_passed()
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ true, { "type": "integer", "title": "T" } ], "minimum": 5 }""", "1", OutputFormat.Verbose);

            Assert.False(result.Valid);
            List<OutputUnit> passed = AllUnits(result).Where(unit => unit.Valid).ToList();
            Assert.NotEmpty(passed);
            Assert.All(passed, unit => Assert.Null(unit.Error));
        }

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Error_is_never_empty_in_any_format(string schemaText, string instanceJson)
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.All(AllUnits(Evaluate(schemaText, instanceJson, outputFormat)), unit => Assert.NotEqual(string.Empty, unit.Error));
            }
        }

        // InvalidSchemaException.Errors.

        [Fact]
        public void The_units_of_invalid_schema_exception_are_basic_error_units_with_valid_false()
        {
            InvalidSchemaException fromTwoArgument = Assert.Throws<InvalidSchemaException>(() => EvaluateTwoArgument("""{ "type": 42, "minimum": "x" }""", "1"));
            AssertBasicErrorUnits(fromTwoArgument.Errors);

            foreach (OutputFormat outputFormat in AllFormats)
            {
                InvalidSchemaException fromOverload = Assert.Throws<InvalidSchemaException>(() => Evaluate("""{ "type": 42, "minimum": "x" }""", "1", outputFormat));
                AssertBasicErrorUnits(fromOverload.Errors);
            }

            static void AssertBasicErrorUnits(IReadOnlyList<OutputUnit> units)
            {
                Assert.NotEmpty(units);
                Assert.All(units, unit =>
                {
                    Assert.False(unit.Valid);
                    Assert.False(string.IsNullOrEmpty(unit.Error));
                    Assert.Null(unit.Annotation);
                    Assert.Empty(unit.Errors);
                    Assert.Empty(unit.Annotations);
                });
            }
        }
    }
}
