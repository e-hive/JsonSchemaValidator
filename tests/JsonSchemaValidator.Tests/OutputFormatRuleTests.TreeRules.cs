using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// The rules that hold in every output tree, on small schemas.
    /// <para>
    /// A keyword has its meaning only when a vocabulary in effect defines it. Any other member is an unknown keyword.
    /// Under the 2020-12 meta-schema <c>definitions</c> is treated as <c>$defs</c>.
    /// Each schema applied at an instance location has a schema node, boolean schemas included.
    /// Each member of an object schema has a keyword node, except identifiers, <c>$schema</c>, <c>$vocabulary</c>,
    /// <c>$defs</c>, <c>$comment</c>, and a <c>then</c> or <c>else</c> that is not evaluated. Of repeated members only the last counts.
    /// An object schema's node passes when all its keyword nodes pass. The schema true passes and false fails.
    /// A keyword node has the keyword's own result, and passes when the keyword does not apply or has no effect.
    /// A keyword node holds the nodes of the schemas it applied, and a schema node holds its keyword nodes.
    /// Nested results are in Errors when the unit that holds them failed, and in Annotations when it passed.
    /// Every failed keyword node and every node of the schema false has an Error. An object schema's node never has one.
    /// A keyword node in Verbose has the annotation its keyword produced, also when it or a unit above it failed.
    /// No unit under <c>propertyNames</c> has an annotation, in any format.
    /// The order of units in a list is not fixed, so no test here depends on it.
    /// The formats never disagree about one evaluation.
    /// </para>
    /// <para>
    /// The rules about nodes and their results define the Verbose tree, so they are tested on Verbose. The rules about lists,
    /// messages, <c>propertyNames</c> and agreement are tested on every format they speak of.
    /// </para>
    /// </summary>
    public class TreeRules
    {
        // The rules on every small case, as far as they can be read from the tree alone.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Every_verbose_tree_keeps_the_rules_for_nodes_results_messages_and_annotations(string schemaText, string instanceJson)
        {
            AssertVerboseTreeRules(Evaluate(schemaText, instanceJson, OutputFormat.Verbose));
        }

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Every_detailed_tree_keeps_the_rules_for_lists_and_messages(string schemaText, string instanceJson)
        {
            AssertDetailedTreeRules(Evaluate(schemaText, instanceJson, OutputFormat.Detailed));
        }

        // A keyword has its meaning only when a vocabulary in effect defines it.

        [Fact]
        public void Under_a_core_only_meta_schema_applicator_and_validation_members_are_unknown_keywords_with_annotations()
        {
            const string Schema = """{ "$schema": "https://example.com/core-only", "if": false, "then": false, "type": "string" }""";

            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.True(basic.Valid);
            Assert.Equal(
                Sorted(["/if @  = false", "/then @  = false", "/type @  = \"string\""]),
                BasicAnnotationTriples(basic));

            // Each is an unknown keyword: a node with Valid true, its value as the annotation, and no nested results. $schema has no node.
            Assert.True(verbose.Valid);
            Assert.Equal(Sorted(["/if @ ", "/then @ ", "/type @ "]), LocationPairs(verbose.Annotations));
            Assert.All(verbose.Annotations, unit =>
            {
                Assert.True(unit.Valid);
                Assert.Empty(unit.Errors);
                Assert.Empty(unit.Annotations);
                Assert.True(unit.Annotation.HasValue);
            });
        }

        [Fact]
        public void Under_a_meta_schema_without_validation_min_contains_does_not_change_contains()
        {
            const string Schema = """{ "$schema": "https://example.com/m", "contains": false, "minContains": 0 }""";

            EvaluationResult basic = Evaluate(Schema, "[ 1, 2 ]", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate(Schema, "[ 1, 2 ]", OutputFormat.Verbose);

            Assert.False(basic.Valid);
            Assert.Contains(basic.Errors, unit => unit.KeywordLocation == "/contains" && unit.InstanceLocation.Length == 0);
            OutputUnit minContains = Assert.Single(verbose.Errors, unit => unit.KeywordLocation == "/minContains");
            Assert.True(minContains.Valid);
            Assert.Equal("0", AnnotationText(minContains));
            Assert.False(Assert.Single(verbose.Errors, unit => unit.KeywordLocation == "/contains").Valid);
        }

        [Fact]
        public void With_the_validation_vocabulary_in_effect_min_contains_zero_makes_contains_pass()
        {
            EvaluationResult result = Evaluate("""{ "contains": false, "minContains": 0 }""", "[ 1, 2 ]", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.True(Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/contains").Valid);
            OutputUnit minContains = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/minContains");
            Assert.Null(minContains.Annotation);
        }

        [Fact]
        public void Definitions_under_the_2020_12_meta_schema_has_no_node_and_no_annotation()
        {
            const string Schema = """{ "definitions": { "y": { "type": "string" } }, "title": "T" }""";

            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.Equal(["/title @  = \"T\""], BasicAnnotationTriples(basic));
            Assert.Equal(["/title @ "], LocationPairs(verbose.Annotations));
        }

        [Fact]
        public void Definitions_under_another_meta_schema_is_an_unknown_keyword()
        {
            const string Schema = """{ "$schema": "https://example.com/m", "definitions": { "y": { "type": "string" } } }""";

            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.Equal(["/definitions @  = {\"y\":{\"type\":\"string\"}}"], BasicAnnotationTriples(basic));
            OutputUnit definitions = Assert.Single(verbose.Annotations);
            Assert.Equal("/definitions", definitions.KeywordLocation);
            Assert.True(definitions.Valid);
            Assert.Empty(definitions.Annotations);
        }

        [Fact]
        public void Content_schema_without_the_content_vocabulary_is_an_unknown_keyword_and_always_annotates()
        {
            // With the Content vocabulary in effect, contentSchema without contentMediaType produces nothing, also for a string.
            EvaluationResult unknownOnNumber = Evaluate("""{ "$schema": "https://example.com/m", "contentSchema": { "type": "string" } }""", "1", OutputFormat.Basic);
            EvaluationResult unknownOnString = Evaluate("""{ "$schema": "https://example.com/m", "contentSchema": { "type": "string" } }""", "\"x\"", OutputFormat.Basic);
            EvaluationResult known = Evaluate("""{ "contentSchema": { "type": "string" } }""", "\"x\"", OutputFormat.Basic);

            Assert.Equal(["/contentSchema @  = {\"type\":\"string\"}"], BasicAnnotationTriples(unknownOnNumber));
            Assert.Equal(["/contentSchema @  = {\"type\":\"string\"}"], BasicAnnotationTriples(unknownOnString));
            Assert.True(known.Valid);
            Assert.Empty(known.Annotations);
        }

        [Fact]
        public void Then_does_not_depend_on_if_when_the_applicator_vocabulary_is_not_in_effect()
        {
            // Under the core-only meta-schema, then is not skipped although if is missing: it is an unknown keyword with a node.
            EvaluationResult unknown = Evaluate("""{ "$schema": "https://example.com/core-only", "then": { "type": "string" } }""", "1", OutputFormat.Verbose);
            EvaluationResult known = Evaluate("""{ "then": { "type": "string" } }""", "1", OutputFormat.Verbose);

            OutputUnit then = Assert.Single(unknown.Annotations);
            Assert.Equal("/then", then.KeywordLocation);
            Assert.Equal("{\"type\":\"string\"}", AnnotationText(then));
            Assert.Empty(then.Annotations);
            Assert.True(known.Valid);
            Assert.Empty(known.Annotations);
        }

        // A schema node for each schema applied, boolean schemas included.

        [Fact]
        public void Each_subschema_applied_has_a_schema_node_and_a_boolean_schema_gets_one_too()
        {
            EvaluationResult result = Evaluate("""{ "properties": { "a": true, "b": false, "c": { "type": "integer" } } }""", """{ "a": 1, "b": 2, "c": 3 }""", OutputFormat.Verbose);

            Assert.False(result.Valid);
            OutputUnit properties = Assert.Single(result.Errors);
            Assert.Equal("/properties", properties.KeywordLocation);
            Assert.Equal(Sorted(["/properties/a @ /a", "/properties/b @ /b", "/properties/c @ /c"]), LocationPairs(properties.Errors));

            OutputUnit a = Assert.Single(properties.Errors, unit => unit.KeywordLocation == "/properties/a");
            Assert.True(a.Valid);
            Assert.Null(a.Error);
            Assert.Empty(a.Errors);
            Assert.Empty(a.Annotations);
            Assert.Equal(AbsolutePrefix + "/properties/a", a.AbsoluteKeywordLocation);

            OutputUnit b = Assert.Single(properties.Errors, unit => unit.KeywordLocation == "/properties/b");
            Assert.False(b.Valid);
            Assert.False(string.IsNullOrEmpty(b.Error));
            Assert.Empty(b.Errors);

            OutputUnit c = Assert.Single(properties.Errors, unit => unit.KeywordLocation == "/properties/c");
            Assert.True(c.Valid);
            Assert.Equal(["/properties/c/type @ /c"], LocationPairs(c.Annotations));
        }

        [Fact]
        public void A_schema_applied_at_each_item_has_a_schema_node_at_each_item()
        {
            EvaluationResult result = Evaluate("""{ "prefixItems": [ true ], "items": { "type": "integer" } }""", """[ "x", 1, 2 ]""", OutputFormat.Verbose);

            OutputUnit prefixItems = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/prefixItems");
            Assert.Equal(["/prefixItems/0 @ /0"], LocationPairs(prefixItems.Annotations));
            OutputUnit items = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/items");
            Assert.Equal(Sorted(["/items @ /1", "/items @ /2"]), LocationPairs(items.Annotations));
        }

        [Fact]
        public void The_schema_a_reference_names_has_a_schema_node_each_time_it_is_applied()
        {
            EvaluationResult result = Evaluate(
                """{ "items": { "$ref": "#/$defs/n" }, "$defs": { "n": { "type": "integer" } } }""",
                "[ 1, 2 ]",
                OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Single(UnitsAt(result, "/items/$ref", "/0"), unit => unit.AbsoluteKeywordLocation == AbsolutePrefix + "/$defs/n");
            Assert.Single(UnitsAt(result, "/items/$ref", "/1"), unit => unit.AbsoluteKeywordLocation == AbsolutePrefix + "/$defs/n");
            Assert.Single(UnitsAt(result, "/items/$ref/type", "/0"));
            Assert.Single(UnitsAt(result, "/items/$ref/type", "/1"));
        }

        // A keyword node for each effective member, except the members with no node.

        [Fact]
        public void The_identifier_and_reserved_location_members_have_no_node()
        {
            const string Schema = """
                {
                  "$schema": "https://json-schema.org/draft/2020-12/schema",
                  "$id": "https://example.com/s",
                  "$anchor": "a",
                  "$dynamicAnchor": "d",
                  "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true },
                  "$defs": { "x": true },
                  "definitions": { "y": true },
                  "$comment": "c",
                  "type": "integer",
                  "title": "t",
                  "x-unknown": 1
                }
                """;

            EvaluationResult result = Evaluate(Schema, "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Equal(Sorted(["/title @ ", "/type @ ", "/x-unknown @ "]), LocationPairs(result.Annotations));
        }

        [Fact]
        public void Only_the_last_of_repeated_members_counts_for_assertions_annotations_and_unknown_keywords()
        {
            const string Schema = """{ "title": "first", "type": "string", "x-unknown": 1, "title": "second", "type": "integer", "x-unknown": 2 }""";

            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);
            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);

            Assert.True(verbose.Valid);
            Assert.Equal(Sorted(["/title @ ", "/type @ ", "/x-unknown @ "]), LocationPairs(verbose.Annotations));
            Assert.Equal(Sorted(["/title @  = \"second\"", "/x-unknown @  = 2"]), BasicAnnotationTriples(basic));
        }

        [Fact]
        public void Then_has_a_node_only_when_if_passed_and_else_only_when_if_failed()
        {
            EvaluationResult ifPassed = Evaluate("""{ "if": true, "then": true, "else": false }""", "1", OutputFormat.Verbose);
            EvaluationResult ifFailed = Evaluate("""{ "if": false, "then": false, "else": true }""", "1", OutputFormat.Verbose);

            Assert.True(ifPassed.Valid);
            Assert.Equal(Sorted(["/if @ ", "/then @ "]), LocationPairs(ifPassed.Annotations));
            Assert.True(ifFailed.Valid);
            Assert.Equal(Sorted(["/else @ ", "/if @ "]), LocationPairs(ifFailed.Annotations));
        }

        [Fact]
        public void Then_and_else_without_if_have_no_node()
        {
            EvaluationResult result = Evaluate("""{ "then": false, "else": false }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Empty(result.Annotations);
            Assert.Empty(result.Errors);
        }

        // The Valid of a schema node.

        [Fact]
        public void An_object_schema_node_fails_when_one_of_its_keyword_nodes_fails()
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ { "type": "string", "maxLength": 1 }, { "type": "string" } ] }""", "\"ab\"", OutputFormat.Verbose);

            Assert.False(result.Valid);
            OutputUnit first = Assert.Single(UnitsAt(result, "/allOf/0", ""));
            Assert.False(first.Valid);
            Assert.True(Assert.Single(first.Errors, unit => unit.KeywordLocation == "/allOf/0/type").Valid);
            Assert.False(Assert.Single(first.Errors, unit => unit.KeywordLocation == "/allOf/0/maxLength").Valid);
            OutputUnit second = Assert.Single(UnitsAt(result, "/allOf/1", ""));
            Assert.True(second.Valid);
        }

        [Fact]
        public void A_schema_node_for_true_passes_and_for_false_fails()
        {
            EvaluationResult result = Evaluate("""{ "anyOf": [ true, false ] }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.True(Assert.Single(UnitsAt(result, "/anyOf/0", "")).Valid);
            Assert.False(Assert.Single(UnitsAt(result, "/anyOf/1", "")).Valid);
        }

        [Fact]
        public void An_object_schema_with_no_keyword_node_passes()
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ { "$comment": "nothing to check" } ] }""", "1", OutputFormat.Verbose);

            OutputUnit schema = Assert.Single(UnitsAt(result, "/allOf/0", ""));
            Assert.True(schema.Valid);
            Assert.Empty(schema.Annotations);
        }

        // The Valid of a keyword node.

        [Fact]
        public void A_keyword_that_does_not_apply_to_the_instance_type_passes_and_has_no_error()
        {
            EvaluationResult result = Evaluate(
                """{ "minLength": 5, "required": [ "a" ], "minItems": 1, "maximum": 0, "uniqueItems": true, "dependentRequired": { "a": [ "b" ] } }""",
                "true",
                OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Equal(
                Sorted(["/dependentRequired @ ", "/maximum @ ", "/minItems @ ", "/minLength @ ", "/required @ ", "/uniqueItems @ "]),
                LocationPairs(result.Annotations));
            Assert.All(result.Annotations, unit =>
            {
                Assert.True(unit.Valid);
                Assert.Null(unit.Error);
            });
        }

        [Fact]
        public void A_keyword_with_no_effect_has_a_node_that_passes()
        {
            EvaluationResult result = Evaluate("""{ "maxContains": 0, "minContains": 5 }""", "[ 1 ]", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Equal(Sorted(["/maxContains @ ", "/minContains @ "]), LocationPairs(result.Annotations));
            Assert.All(result.Annotations, unit => Assert.True(unit.Valid));
        }

        // Nested results.

        [Fact]
        public void A_keyword_node_holds_schema_nodes_and_a_schema_node_holds_keyword_nodes()
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ { "type": "integer", "minimum": 0 } ] }""", "1", OutputFormat.Verbose);

            OutputUnit allOf = Assert.Single(result.Annotations);
            OutputUnit schema = Assert.Single(allOf.Annotations);
            Assert.Equal("/allOf/0", schema.KeywordLocation);
            Assert.Equal(Sorted(["/allOf/0/minimum @ ", "/allOf/0/type @ "]), LocationPairs(schema.Annotations));
            Assert.All(schema.Annotations, keyword =>
            {
                Assert.Empty(keyword.Annotations);
                Assert.Empty(keyword.Errors);
            });
        }

        [Fact]
        public void A_boolean_schema_node_has_no_nested_results()
        {
            EvaluationResult result = Evaluate("""{ "allOf": [ true ], "not": false }""", "1", OutputFormat.Verbose);

            OutputUnit trueSchema = Assert.Single(UnitsAt(result, "/allOf/0", ""));
            Assert.Empty(trueSchema.Errors);
            Assert.Empty(trueSchema.Annotations);
            OutputUnit notNode = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/not");
            OutputUnit falseSchema = Assert.Single(notNode.Annotations);
            Assert.False(falseSchema.Valid);
            Assert.Empty(falseSchema.Errors);
            Assert.Empty(falseSchema.Annotations);
        }

        [Fact]
        public void A_root_schema_that_is_true_gives_no_unit_in_verbose()
        {
            EvaluationResult result = Evaluate("true", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            Assert.Empty(result.Annotations);
            Assert.Empty(result.Errors);
        }

        // Where nested results go.

        [Fact]
        public void Nested_results_of_a_failed_unit_are_in_errors_and_of_a_passed_unit_in_annotations()
        {
            EvaluationResult result = Evaluate("""{ "not": { "type": "integer" }, "anyOf": [ { "type": "string" }, true ] }""", "1", OutputFormat.Verbose);

            Assert.False(result.Valid);
            OutputUnit not = Assert.Single(result.Errors, unit => unit.KeywordLocation == "/not");
            Assert.False(not.Valid);
            Assert.Single(not.Errors);
            Assert.Empty(not.Annotations);

            OutputUnit anyOf = Assert.Single(result.Errors, unit => unit.KeywordLocation == "/anyOf");
            Assert.True(anyOf.Valid);
            Assert.Equal(2, anyOf.Annotations.Count);
            Assert.Empty(anyOf.Errors);
        }

        // Messages.

        [Fact]
        public void A_failed_keyword_under_a_passing_any_of_has_a_message()
        {
            EvaluationResult result = Evaluate("""{ "anyOf": [ { "minimum": 5 }, true ] }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit branch = Assert.Single(UnitsAt(result, "/anyOf/0", ""));
            Assert.False(branch.Valid);
            Assert.Null(branch.Error);
            OutputUnit minimum = Assert.Single(branch.Errors);
            Assert.Equal("/anyOf/0/minimum", minimum.KeywordLocation);
            Assert.False(minimum.Valid);
            Assert.False(string.IsNullOrEmpty(minimum.Error));
        }

        [Fact]
        public void A_failed_keyword_under_a_not_that_passed_has_a_message()
        {
            EvaluationResult result = Evaluate("""{ "not": { "minimum": 5 } }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit not = Assert.Single(result.Annotations);
            Assert.True(not.Valid);
            Assert.Null(not.Error);
            OutputUnit schema = Assert.Single(not.Annotations);
            Assert.False(schema.Valid);
            Assert.Null(schema.Error);
            OutputUnit minimum = Assert.Single(schema.Errors);
            Assert.False(string.IsNullOrEmpty(minimum.Error));
        }

        [Fact]
        public void A_failed_keyword_under_if_has_a_message()
        {
            EvaluationResult result = Evaluate("""{ "if": { "maximum": 0 } }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit maximum = Assert.Single(UnitsAt(result, "/if/maximum", ""));
            Assert.False(maximum.Valid);
            Assert.False(string.IsNullOrEmpty(maximum.Error));
        }

        [Fact]
        public void The_items_that_did_not_match_contains_have_messages_in_verbose()
        {
            EvaluationResult result = Evaluate("""{ "contains": { "type": "string" } }""", """[ 1, "a" ]""", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit failedItem = Assert.Single(UnitsAt(result, "/contains/type", "/0"));
            Assert.False(failedItem.Valid);
            Assert.False(string.IsNullOrEmpty(failedItem.Error));
        }

        [Fact]
        public void The_message_does_not_depend_on_whether_basic_reports_the_failure()
        {
            // oneOf failed because two branches passed. Basic reports only /oneOf. The failure of type in the third branch
            // is not reported in Basic and still has a message in Verbose.
            EvaluationResult basic = Evaluate("""{ "oneOf": [ true, true, { "type": "string" } ] }""", "1", OutputFormat.Basic);
            EvaluationResult verbose = Evaluate("""{ "oneOf": [ true, true, { "type": "string" } ] }""", "1", OutputFormat.Verbose);

            Assert.Equal(["/oneOf @ "], LocationPairs(basic.Errors));
            OutputUnit type = Assert.Single(UnitsAt(verbose, "/oneOf/2/type", ""));
            Assert.False(string.IsNullOrEmpty(type.Error));
        }

        // Annotations on any keyword node, whatever its Valid and the units above it.

        [Fact]
        public void A_passing_annotation_keyword_under_a_failed_root_shows_its_annotation_in_verbose_only()
        {
            const string Schema = """{ "description": "D", "minimum": 5 }""";

            EvaluationResult verbose = Evaluate(Schema, "1", OutputFormat.Verbose);
            EvaluationResult detailed = Evaluate(Schema, "1", OutputFormat.Detailed);
            EvaluationResult basic = Evaluate(Schema, "1", OutputFormat.Basic);

            OutputUnit description = Assert.Single(verbose.Errors, unit => unit.KeywordLocation == "/description");
            Assert.True(description.Valid);
            Assert.Equal("\"D\"", AnnotationText(description));
            Assert.Empty(basic.Annotations);
            Assert.DoesNotContain(AllUnits(detailed), unit => unit.Annotation.HasValue);
        }

        [Fact]
        public void A_failed_keyword_can_have_error_and_annotation_both()
        {
            EvaluationResult contains = Evaluate("""{ "contains": { "type": "string" } }""", "[ 1, 2 ]", OutputFormat.Verbose);
            EvaluationResult properties = Evaluate("""{ "properties": { "a": { "type": "string" } } }""", """{ "a": 1, "b": 2 }""", OutputFormat.Verbose);

            OutputUnit containsNode = Assert.Single(contains.Errors);
            Assert.False(containsNode.Valid);
            Assert.False(string.IsNullOrEmpty(containsNode.Error));
            Assert.Equal("[]", AnnotationText(containsNode));

            OutputUnit propertiesNode = Assert.Single(properties.Errors);
            Assert.False(propertiesNode.Valid);
            Assert.False(string.IsNullOrEmpty(propertiesNode.Error));
            Assert.Equal("[\"a\"]", AnnotationText(propertiesNode));
        }

        [Fact]
        public void A_format_that_fails_under_assertion_has_error_and_annotation_in_verbose()
        {
            ValidatorOptions options = new() { AssertFormat = true };

            EvaluationResult result = Evaluate("""{ "format": "ipv4" }""", "\"not an address\"", OutputFormat.Verbose, options);

            OutputUnit format = Assert.Single(result.Errors);
            Assert.False(format.Valid);
            Assert.False(string.IsNullOrEmpty(format.Error));
            Assert.Equal("\"ipv4\"", AnnotationText(format));
        }

        [Fact]
        public void An_annotation_under_a_failed_subschema_is_shown_in_verbose()
        {
            EvaluationResult result = Evaluate("""{ "anyOf": [ { "title": "x", "type": "string" }, true ] }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit title = Assert.Single(UnitsAt(result, "/anyOf/0/title", ""));
            Assert.True(title.Valid);
            Assert.Equal("\"x\"", AnnotationText(title));
        }

        // No annotation under propertyNames, in any format.

        [Theory]
        [InlineData("""{ "abc": 1 }""")]
        [InlineData("""{ "abcdefg": 1 }""")]
        public void No_unit_under_property_names_has_an_annotation_in_any_format(string instanceJson)
        {
            const string Schema = """{ "propertyNames": { "title": "N", "maxLength": 5, "examples": [ "e" ], "x-unknown": 1, "contains": true } }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate(Schema, instanceJson, outputFormat);

                Assert.DoesNotContain(AllUnits(result), unit => unit.KeywordLocation.StartsWith("/propertyNames", StringComparison.Ordinal) && unit.Annotation.HasValue);
                string property = instanceJson.Contains("abcdefg", StringComparison.Ordinal) ? "/abcdefg" : "/abc";
                Assert.Null(result.GetExamples(property));
            }
        }

        [Fact]
        public void The_keyword_nodes_under_property_names_exist_in_verbose_with_no_annotation()
        {
            EvaluationResult result = Evaluate("""{ "propertyNames": { "title": "N" } }""", """{ "abc": 1 }""", OutputFormat.Verbose);

            OutputUnit title = Assert.Single(UnitsAt(result, "/propertyNames/title", "/abc"));
            Assert.True(title.Valid);
            Assert.Null(title.Annotation);
        }

        // The formats never disagree.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void The_formats_never_disagree(string schemaText, string instanceJson)
        {
            AssertFormatsAgree(schemaText, instanceJson);
        }

        [Theory]
        [InlineData("""{ "format": "ipv4", "title": "T" }""", "\"not an address\"")]
        [InlineData("""{ "format": "ipv4", "title": "T" }""", "\"127.0.0.1\"")]
        [InlineData("""{ "properties": { "a": { "format": "ipv4" } }, "examples": [ { "a": "1.1.1.1" } ] }""", """{ "a": "x" }""")]
        public void The_formats_never_disagree_with_assert_format(string schemaText, string instanceJson)
        {
            AssertFormatsAgree(schemaText, instanceJson, new ValidatorOptions { AssertFormat = true });
        }

        [Theory]
        [InlineData("""{ "$schema": "https://example.com/m", "contains": false, "minContains": 0, "examples": [ 1 ] }""", "[ 1 ]")]
        [InlineData("""{ "$schema": "https://example.com/core-only", "if": false, "then": false, "examples": [ 1 ] }""", "1")]
        public void The_formats_never_disagree_under_other_meta_schemas(string schemaText, string instanceJson)
        {
            AssertFormatsAgree(schemaText, instanceJson);
        }
    }
}
