namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// Which items and properties are successfully evaluated when an unevaluated keyword runs, by section 11 of the JSON Schema
    /// Core standard, and which annotations are retained, by its section 7.7.1.2.
    /// <para>
    /// For "successfully evaluated" each test checks three things: whether the
    /// instance is valid, in every format; the places where the unevaluated keyword applied its subschema, which are the
    /// schema nodes under its Verbose node; and that Basic reports an unevaluated failure at exactly those places.
    /// </para>
    /// </summary>
    public class SuccessfullyEvaluatedAndRetained
    {
        /// <summary>
        /// Checks validity in every format, and the places where the unevaluated keyword at <paramref name="keywordLocation"/>
        /// applied its subschema in Verbose. With a false subschema, Basic has a unit of that keyword at each of those places.
        /// </summary>
        private static void AssertUnevaluated(string schemaText, string instanceJson, bool expectedValid, string keywordLocation, params string[] expectedPlaces)
        {
            foreach (OutputFormat outputFormat in AllFormats)
            {
                Assert.Equal(expectedValid, Evaluate(schemaText, instanceJson, outputFormat).Valid);
            }

            EvaluationResult verbose = Evaluate(schemaText, instanceJson, OutputFormat.Verbose);
            OutputUnit unevaluated = Assert.Single(TopLevelUnits(verbose), unit => unit.KeywordLocation == keywordLocation);
            Assert.Equal(Sorted(expectedPlaces), Sorted(NestedResults(unevaluated).Select(unit => unit.InstanceLocation)));
            Assert.All(NestedResults(unevaluated), unit => Assert.Equal(keywordLocation, unit.KeywordLocation));

            EvaluationResult basic = Evaluate(schemaText, instanceJson, OutputFormat.Basic);
            List<string> basicPlaces = basic.Errors.Where(unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation.Length > 0).Select(unit => unit.InstanceLocation).ToList();
            Assert.Equal(Sorted(expectedPlaces), Sorted(basicPlaces));
        }

        // properties of the same schema object.

        [Fact]
        public void A_property_whose_properties_subschema_passed_is_evaluated_and_one_whose_subschema_failed_is_not()
        {
            AssertUnevaluated(
                """{ "properties": { "a": { "type": "integer" }, "b": true }, "unevaluatedProperties": false }""",
                """{ "a": "x", "b": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        // additionalProperties of the same schema object.

        [Fact]
        public void A_property_whose_additional_properties_subschema_passed_is_evaluated()
        {
            const string Schema = """{ "additionalProperties": { "type": "integer" }, "unevaluatedProperties": { "type": "string" } }""";

            EvaluationResult verbose = Evaluate(Schema, """{ "x": "s", "y": 1 }""", OutputFormat.Verbose);

            // additionalProperties fails for x and passes for y. unevaluatedProperties applies its schema to x only, and passes.
            Assert.False(verbose.Valid);
            OutputUnit unevaluated = Assert.Single(verbose.Errors, unit => unit.KeywordLocation == "/unevaluatedProperties");
            Assert.True(unevaluated.Valid);
            Assert.Equal(["/unevaluatedProperties @ /x"], LocationPairs(unevaluated.Annotations));
            Assert.Equal("[\"x\"]", AnnotationText(unevaluated));
        }

        // patternProperties of the same schema object: every matching pattern must pass.

        [Fact]
        public void A_property_matched_by_two_patterns_that_both_pass_is_evaluated()
        {
            AssertUnevaluated(
                """{ "patternProperties": { "^a": { "type": "integer" }, "b$": { "minimum": 0 } }, "unevaluatedProperties": false }""",
                """{ "ab": 5 }""",
                expectedValid: true,
                "/unevaluatedProperties");
        }

        [Fact]
        public void A_property_matched_by_two_patterns_one_of_which_fails_is_not_evaluated()
        {
            AssertUnevaluated(
                """{ "patternProperties": { "^a": { "type": "integer" }, "b$": { "minimum": 0 } }, "unevaluatedProperties": false }""",
                """{ "ab": -1, "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/ab");
        }

        [Fact]
        public void A_property_that_properties_passed_is_evaluated_even_when_a_matching_pattern_fails_for_it()
        {
            AssertUnevaluated(
                """{ "properties": { "ab": true }, "patternProperties": { "b$": { "minimum": 0 } }, "unevaluatedProperties": false }""",
                """{ "ab": -1 }""",
                expectedValid: false,
                "/unevaluatedProperties");
        }

        // In-place applicators. The schema object they applied must pass. Their own result does not matter.

        [Fact]
        public void A_passing_branch_of_an_all_of_whose_other_branch_failed_counts()
        {
            AssertUnevaluated(
                """{ "allOf": [ { "properties": { "a": true } }, { "required": [ "z" ] } ], "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties");
        }

        [Fact]
        public void A_passing_branch_of_a_one_of_that_failed_because_two_passed_counts()
        {
            AssertUnevaluated(
                """{ "oneOf": [ { "properties": { "a": true } }, { "properties": { "b": true } } ], "unevaluatedProperties": false }""",
                """{ "a": 1, "b": 2 }""",
                expectedValid: false,
                "/unevaluatedProperties");
        }

        [Fact]
        public void A_failed_branch_of_an_any_of_that_passed_does_not_count()
        {
            AssertUnevaluated(
                """{ "anyOf": [ { "properties": { "a": true }, "required": [ "b" ] }, true ], "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        [Fact]
        public void A_subschema_that_failed_as_a_whole_does_not_count_although_its_properties_passed_for_one_name()
        {
            AssertUnevaluated(
                """{ "allOf": [ { "properties": { "a": true, "b": { "type": "string" } } } ], "unevaluatedProperties": false }""",
                """{ "a": 1, "b": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a",
                "/b");
        }

        [Fact]
        public void Not_gives_nothing_even_when_it_passes()
        {
            AssertUnevaluated(
                """{ "not": { "not": { "properties": { "a": true } } }, "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        [Fact]
        public void A_boolean_schema_applied_in_place_gives_nothing()
        {
            AssertUnevaluated(
                """{ "allOf": [ true ], "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        [Fact]
        public void The_schema_of_if_counts_when_it_passed()
        {
            AssertUnevaluated(
                """{ "if": { "properties": { "a": true } }, "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: true,
                "/unevaluatedProperties");
        }

        [Fact]
        public void The_schema_of_if_does_not_count_when_it_failed()
        {
            AssertUnevaluated(
                """{ "if": { "properties": { "a": true }, "required": [ "b" ] }, "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        [Theory]
        [InlineData("""{ "if": true, "then": { "properties": { "a": true } }, "unevaluatedProperties": false }""")]
        [InlineData("""{ "if": false, "else": { "properties": { "a": true } }, "unevaluatedProperties": false }""")]
        [InlineData("""{ "dependentSchemas": { "a": { "properties": { "a": true } } }, "unevaluatedProperties": false }""")]
        [InlineData("""{ "$ref": "#/$defs/p", "$defs": { "p": { "properties": { "a": true } } }, "unevaluatedProperties": false }""")]
        [InlineData("""{ "$dynamicRef": "#p", "$defs": { "p": { "$dynamicAnchor": "p", "properties": { "a": true } } }, "unevaluatedProperties": false }""")]
        [InlineData("""{ "allOf": [ { "unevaluatedProperties": true } ], "unevaluatedProperties": false }""")]
        [InlineData("""{ "anyOf": [ { "properties": { "a": true } }, false ], "unevaluatedProperties": false }""")]
        public void A_passing_schema_applied_in_place_by_each_in_place_applicator_counts(string schemaText)
        {
            AssertUnevaluated(schemaText, """{ "a": 1 }""", expectedValid: true, "/unevaluatedProperties");
        }

        [Fact]
        public void Dependent_schemas_gives_nothing_for_a_member_whose_name_the_object_does_not_have()
        {
            AssertUnevaluated(
                """{ "dependentSchemas": { "z": { "properties": { "a": true } } }, "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        [Fact]
        public void Property_names_gives_nothing_to_the_object()
        {
            AssertUnevaluated(
                """{ "propertyNames": true, "unevaluatedProperties": false }""",
                """{ "a": 1 }""",
                expectedValid: false,
                "/unevaluatedProperties",
                "/a");
        }

        // Items.

        [Fact]
        public void An_item_whose_prefix_items_subschema_failed_is_not_evaluated()
        {
            AssertUnevaluated(
                """{ "prefixItems": [ { "type": "integer" }, true ], "unevaluatedItems": false }""",
                """[ "x", 1, 2 ]""",
                expectedValid: false,
                "/unevaluatedItems",
                "/0",
                "/2");
        }

        [Fact]
        public void An_item_whose_items_subschema_failed_is_not_evaluated()
        {
            AssertUnevaluated(
                """{ "items": { "type": "integer" }, "unevaluatedItems": false }""",
                """[ 1, "x" ]""",
                expectedValid: false,
                "/unevaluatedItems",
                "/1");
        }

        [Fact]
        public void Contains_evaluates_the_items_its_subschema_passed_for()
        {
            AssertUnevaluated(
                """{ "contains": { "type": "string" }, "unevaluatedItems": false }""",
                """[ "a", 1, "b" ]""",
                expectedValid: false,
                "/unevaluatedItems",
                "/1");
        }

        [Fact]
        public void Contains_evaluates_the_items_its_subschema_passed_for_also_when_min_contains_fails()
        {
            const string Schema = """{ "contains": { "type": "string" }, "minContains": 3, "unevaluatedItems": false }""";

            AssertUnevaluated(Schema, """[ "a", "b" ]""", expectedValid: false, "/unevaluatedItems");

            EvaluationResult basic = Evaluate(Schema, """[ "a", "b" ]""", OutputFormat.Basic);
            Assert.Equal(["/minContains @ "], LocationPairs(basic.Errors));
        }

        [Fact]
        public void An_item_evaluated_in_a_passing_branch_counts_and_one_only_in_a_failed_branch_does_not()
        {
            AssertUnevaluated(
                """{ "anyOf": [ { "prefixItems": [ true ] }, { "prefixItems": [ true, true ], "minItems": 5 } ], "unevaluatedItems": false }""",
                "[ 1, 2 ]",
                expectedValid: false,
                "/unevaluatedItems",
                "/1");
        }

        // Retained.

        [Fact]
        public void An_annotation_in_a_passing_branch_is_retained_and_one_in_a_failed_branch_is_not()
        {
            const string Schema = """{ "anyOf": [ { "title": "one", "type": "string" }, { "title": "two" } ] }""";

            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);
            EvaluationResult detailed = Evaluate(Schema, "1", OutputFormat.Detailed);
            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.Equal(["/anyOf/1/title @  = \"two\""], BasicAnnotationTriples(basic));
            Assert.Equal(["/anyOf/1/title"], AllUnits(detailed).Where(unit => unit.Annotation.HasValue).Select(unit => unit.KeywordLocation));
            Assert.Equal("\"one\"", AnnotationText(Assert.Single(UnitsAt(verbose, "/anyOf/0/title", ""))));
        }

        [Fact]
        public void An_annotation_in_a_passing_schema_under_a_failed_schema_is_not_retained()
        {
            const string Schema = """{ "anyOf": [ { "allOf": [ { "title": "deep" } ], "type": "string" }, true ] }""";

            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.True(basic.Valid);
            Assert.Empty(basic.Annotations);
            Assert.Equal("\"deep\"", AnnotationText(Assert.Single(UnitsAt(verbose, "/anyOf/0/allOf/0/title", ""))));
        }

        [Fact]
        public void The_annotations_in_the_schema_of_if_are_retained_when_it_passed_and_not_when_it_failed()
        {
            EvaluationResult passed = Evaluate("""{ "if": { "title": "condition" }, "then": { "title": "then" } }""", "1", OutputFormat.Basic);
            EvaluationResult failed = Evaluate("""{ "if": { "title": "condition", "type": "string" }, "else": { "title": "else" } }""", "1", OutputFormat.Basic);

            Assert.Equal(Sorted(["/if/title @  = \"condition\"", "/then/title @  = \"then\""]), BasicAnnotationTriples(passed));
            Assert.Equal(["/else/title @  = \"else\""], BasicAnnotationTriples(failed));
        }

        [Fact]
        public void The_annotations_in_the_schema_of_a_not_that_passed_are_not_retained()
        {
            EvaluationResult result = Evaluate("""{ "not": { "title": "negated", "type": "string" } }""", "1", OutputFormat.Basic);

            Assert.True(result.Valid);
            Assert.Empty(result.Annotations);
        }

        [Fact]
        public void A_result_that_is_not_valid_retains_no_annotation()
        {
            const string Schema = """{ "title": "T", "properties": { "a": { "title": "A" } }, "required": [ "b" ] }""";

            EvaluationResult basic = Evaluate(Schema, """{ "a": 1 }""", OutputFormat.Basic);
            EvaluationResult detailed = Evaluate(Schema, """{ "a": 1 }""", OutputFormat.Detailed);

            Assert.False(basic.Valid);
            Assert.Empty(basic.Annotations);
            Assert.DoesNotContain(AllUnits(detailed), unit => unit.Annotation.HasValue);
        }

        [Fact]
        public void Annotations_at_items_and_properties_are_retained_at_their_own_places()
        {
            EvaluationResult result = Evaluate(
                """{ "items": { "title": "item" }, "properties": { "a": { "title": "A" } } }""",
                "[ 1, 2 ]",
                OutputFormat.Basic);

            Assert.Equal(
                Sorted(["/items @  = true", "/items/title @ /0 = \"item\"", "/items/title @ /1 = \"item\""]),
                BasicAnnotationTriples(result));
        }

        [Fact]
        public void An_annotation_of_a_passing_keyword_in_a_passing_schema_is_retained_whatever_other_branches_did()
        {
            EvaluationResult result = Evaluate(
                """{ "oneOf": [ { "title": "a", "type": "string" }, { "title": "b" } ], "properties": { "x": { "title": "X" } } }""",
                """{ "x": 1 }""",
                OutputFormat.Basic);

            Assert.True(result.Valid);
            Assert.Equal(
                Sorted(["/oneOf/1/title @  = \"b\"", "/properties @  = [\"x\"]", "/properties/x/title @ /x = \"X\""]),
                BasicAnnotationTriples(result));
        }
    }
}
