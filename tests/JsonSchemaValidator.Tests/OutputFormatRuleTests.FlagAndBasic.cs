namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// The rules for Flag and Basic. Where Flag stops is not specified, so no test depends on it.
    /// </summary>
    public class FlagAndBasic
    {
        // Flag.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Flag_sets_valid_and_nothing_else(string schemaText, string instanceJson)
        {
            EvaluationResult flag = Evaluate(schemaText, instanceJson, OutputFormat.Flag);

            Assert.Equal(EvaluateTwoArgument(schemaText, instanceJson).Valid, flag.Valid);
            Assert.Empty(flag.Errors);
            Assert.Empty(flag.Annotations);
            Assert.False(flag.AnnotationsCollected);
            Assert.Equal(OutputFormat.Flag, flag.OutputFormat);
            Assert.Null(flag.GetExamples(""));
        }

        [Fact]
        public void Flag_gives_null_from_get_examples_where_the_other_formats_give_an_array()
        {
            const string Schema = """{ "examples": [ 1 ], "properties": { "a": { "examples": [ 2 ] } } }""";

            EvaluationResult flag = Evaluate(Schema, """{ "a": 0 }""", OutputFormat.Flag);
            EvaluationResult basic = Evaluate(Schema, """{ "a": 0 }""", OutputFormat.Basic);

            Assert.Null(flag.GetExamples(""));
            Assert.Null(flag.GetExamples("/a"));
            Assert.Equal("[1]", basic.GetExamples("")?.GetRawText());
            Assert.Equal("[2]", basic.GetExamples("/a")?.GetRawText());
        }

        [Theory]
        [InlineData("""[ "a", "b" ]""", true)]
        [InlineData("""[ "a", "b", 1 ]""", false)]
        [InlineData("""[ 1, "a", "b" ]""", false)]
        public void Contains_applies_its_subschema_to_every_item_in_flag(string instanceJson, bool expected)
        {
            // If contains stopped at the first item that passed, the second string would not be successfully evaluated,
            // and unevaluatedItems would reject it.
            const string Schema = """{ "contains": { "type": "string" }, "unevaluatedItems": false }""";

            Assert.Equal(expected, Evaluate(Schema, instanceJson, OutputFormat.Flag).Valid);
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal(expected, Evaluate(Schema, instanceJson, outputFormat).Valid);
            }
        }

        // Basic.

        [Theory]
        [MemberData(nameof(SmallCaseData), MemberType = typeof(OutputFormatRuleTests))]
        public void Every_basic_annotation_unit_passed_has_no_error_has_an_annotation_and_has_no_nested_results(string schemaText, string instanceJson)
        {
            EvaluationResult basic = Evaluate(schemaText, instanceJson, OutputFormat.Basic);

            Assert.Equal(OutputFormat.Basic, basic.OutputFormat);
            Assert.True(basic.AnnotationsCollected);
            Assert.All(basic.Annotations, unit =>
            {
                Assert.True(unit.Valid);
                Assert.Null(unit.Error);
                Assert.True(unit.Annotation.HasValue);
                Assert.Empty(unit.Errors);
                Assert.Empty(unit.Annotations);
            });
        }

        [Fact]
        public void Basic_annotations_has_one_unit_for_each_retained_annotation()
        {
            EvaluationResult basic = Evaluate(
                """{ "title": "T", "allOf": [ { "description": "D" }, { "title": "T" } ], "items": { "default": 0 } }""",
                "[ 1, 2 ]",
                OutputFormat.Basic);

            Assert.True(basic.Valid);
            Assert.Equal(
                Sorted([
                    "/title @  = \"T\"",
                    "/allOf/0/description @  = \"D\"",
                    "/allOf/1/title @  = \"T\"",
                    "/items @  = true",
                    "/items/default @ /0 = 0",
                    "/items/default @ /1 = 0",
                ]),
                BasicAnnotationTriples(basic));
        }

        [Fact]
        public void Basic_annotation_units_have_the_absolute_location_of_their_keyword()
        {
            EvaluationResult basic = Evaluate("""{ "items": { "$ref": "#/$defs/t" }, "$defs": { "t": { "title": "T" } } }""", "[ 1 ]", OutputFormat.Basic);

            OutputUnit title = Assert.Single(basic.Annotations, unit => unit.KeywordLocation == "/items/$ref/title");
            Assert.Equal(AbsolutePrefix + "/$defs/t/title", title.AbsoluteKeywordLocation);
            Assert.Equal("/0", title.InstanceLocation);
        }
    }
}
