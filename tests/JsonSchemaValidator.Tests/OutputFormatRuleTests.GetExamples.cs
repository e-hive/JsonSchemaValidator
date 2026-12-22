using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// The annotations <c>examples</c> and <c>default</c>, and <see cref="EvaluationResult.GetExamples"/>, by sections 9.5 and 9.2
    /// of the JSON Schema Validation standard. The limit of a JsonElement, int.MaxValue bytes, is not tested: a run needs more
    /// than 2 GB.
    /// </summary>
    public class GetExamplesRules
    {
        private static string? Examples(string schemaText, string instanceJson, OutputFormat outputFormat, string instanceLocation = "")
        {
            return Evaluate(schemaText, instanceJson, outputFormat).GetExamples(instanceLocation)?.GetRawText();
        }

        // Which format.

        [Theory]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Get_examples_gives_the_array_for_every_format_that_collects_annotations(OutputFormat outputFormat)
        {
            Assert.Equal("[1,\"two\"]", Examples("""{ "examples": [ 1, "two" ] }""", "0", outputFormat));
        }

        [Fact]
        public void Get_examples_gives_null_when_annotations_are_not_collected()
        {
            Assert.Null(Examples("""{ "examples": [ 1 ] }""", "0", OutputFormat.Flag));
            Assert.Null(EvaluateTwoArgument("""{ "examples": [ 1 ] }""", "0").GetExamples(""));
        }

        // The array: flat, every item of every value that counts, the items of one value together and in order.

        [Fact]
        public void Get_examples_gives_a_flat_array_of_all_values_at_the_place()
        {
            const string Schema = """{ "examples": [ 1, 2 ], "$ref": "#/$defs/d", "$defs": { "d": { "examples": [ [ 3 ], 4 ] } } }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                string? examples = Examples(Schema, "0", outputFormat);

                Assert.Contains(examples, new[] { "[1,2,[3],4]", "[[3],4,1,2]" });
            }
        }

        [Fact]
        public void Get_examples_keeps_the_items_of_each_value_together_and_in_their_order()
        {
            const string Schema = """{ "allOf": [ { "examples": [ "a1", "a2", "a3" ] }, { "examples": [ "b1", "b2" ] }, { "examples": [ "c1" ] } ] }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                string? examples = Examples(Schema, "0", outputFormat);
                Assert.NotNull(examples);

                string[] groups = ["\"a1\",\"a2\",\"a3\"", "\"b1\",\"b2\"", "\"c1\""];
                Assert.True(
                    Permutations(groups).Any(order => examples == "[" + string.Join(",", order) + "]"),
                    $"The array {examples} does not keep each value's items together and in order.");
            }

            static IEnumerable<string[]> Permutations(string[] items)
            {
                if (items.Length <= 1)
                {
                    yield return items;
                    yield break;
                }

                for (int index = 0; index < items.Length; index++)
                {
                    string[] rest = [.. items[..index], .. items[(index + 1)..]];
                    foreach (string[] tail in Permutations(rest))
                    {
                        yield return [items[index], .. tail];
                    }
                }
            }
        }

        [Fact]
        public void Get_examples_keeps_duplicates()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal("[1,1,1]", Examples("""{ "allOf": [ { "examples": [ 1 ] }, { "examples": [ 1, 1 ] } ] }""", "0", outputFormat));
            }
        }

        [Fact]
        public void Get_examples_gives_the_values_at_a_place_inside_the_instance()
        {
            const string Schema = """{ "properties": { "a": { "examples": [ "x" ] } }, "items": { "examples": [ "y" ] } }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal("[\"x\"]", Examples(Schema, """{ "a": 1 }""", outputFormat, "/a"));
                Assert.Null(Examples(Schema, """{ "a": 1 }""", outputFormat, ""));
                Assert.Equal("[\"y\"]", Examples(Schema, "[ 1, 2 ]", outputFormat, "/1"));
                Assert.Null(Examples(Schema, "[ 1, 2 ]", outputFormat, "/2"));
            }
        }

        [Fact]
        public void Get_examples_matches_the_instance_location_as_written_as_a_json_pointer()
        {
            const string Schema = """{ "properties": { "a/b": { "examples": [ 1 ] }, "c~d": { "examples": [ 2 ] } } }""";

            Assert.Equal("[1]", Examples(Schema, """{ "a/b": 0, "c~d": 0 }""", OutputFormat.Basic, "/a~1b"));
            Assert.Equal("[2]", Examples(Schema, """{ "a/b": 0, "c~d": 0 }""", OutputFormat.Basic, "/c~0d"));
        }

        // null and [].

        [Theory]
        [InlineData("""{ "title": "no examples" }""")]
        [InlineData("""{ "default": [ 1 ] }""")]
        [InlineData("""{ "x-examples": [ 1 ] }""")]
        public void Get_examples_gives_null_when_no_annotation_that_counts_is_at_the_place(string schemaText)
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Null(Examples(schemaText, "0", outputFormat));
            }
        }

        [Theory]
        [InlineData("not a pointer")]
        [InlineData("a")]
        [InlineData("#")]
        [InlineData("#/a")]
        public void Get_examples_gives_null_for_a_string_that_is_not_a_json_pointer(string instanceLocation)
        {
            const string Schema = """{ "examples": [ 1 ], "properties": { "a": { "examples": [ 2 ] } } }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Null(Examples(Schema, """{ "a": 0 }""", outputFormat, instanceLocation));
            }
        }

        [Fact]
        public void Get_examples_gives_an_empty_array_when_annotations_that_count_have_no_item()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal("[]", Examples("""{ "allOf": [ { "examples": [] }, { "examples": [] } ] }""", "0", outputFormat));
            }
        }

        [Fact]
        public void An_empty_examples_value_adds_no_item_next_to_one_that_has_items()
        {
            Assert.Equal("[5]", Examples("""{ "allOf": [ { "examples": [] }, { "examples": [ 5 ] } ] }""", "0", OutputFormat.Basic));
        }

        // Only retained annotations count.

        [Fact]
        public void An_examples_annotation_that_is_not_retained_does_not_count()
        {
            const string Schema = """{ "anyOf": [ { "examples": [ 1 ], "type": "string" }, { "examples": [ 2 ] } ] }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal("[2]", Examples(Schema, "0", outputFormat));
            }

            // Verbose shows the annotation on the failed branch, and still leaves it out.
            EvaluationResult verbose = Evaluate(Schema, "0", OutputFormat.Verbose);
            Assert.Equal("[1]", AnnotationText(Assert.Single(UnitsAt(verbose, "/anyOf/0/examples", ""))));
        }

        [Fact]
        public void Get_examples_gives_null_when_the_result_is_not_valid()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Null(Examples("""{ "examples": [ 1 ], "type": "string" }""", "0", outputFormat));
            }
        }

        [Fact]
        public void Examples_under_property_names_do_not_count()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Null(Examples("""{ "propertyNames": { "examples": [ "n" ] } }""", """{ "a": 1 }""", outputFormat, "/a"));
            }
        }

        // Only the Meta-Data vocabulary's examples counts.

        [Fact]
        public void An_examples_member_where_the_meta_data_vocabulary_is_not_in_effect_is_an_unknown_keyword_and_does_not_count()
        {
            const string Schema = """{ "$schema": "https://example.com/m", "examples": [ 1, 2 ] }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate(Schema, "0", outputFormat);

                Assert.Null(result.GetExamples(""));
                Assert.Equal("[1,2]", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/examples")));
            }
        }

        [Fact]
        public void A_meta_data_examples_value_that_is_not_an_array_goes_in_as_one_item()
        {
            // The pointer lands inside an unknown keyword, so the meta-schema did not check that value as a schema.
            const string Schema = """{ "$ref": "#/x-holder/inner", "x-holder": { "inner": { "examples": { "k": 1 } } }, "examples": [ 2 ] }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                string? examples = Examples(Schema, "0", outputFormat);

                Assert.Contains(examples, new[] { "[{\"k\":1},2]", "[2,{\"k\":1}]" });
            }
        }

        // Repeated members, strict form, lifetime.

        [Fact]
        public void Only_the_last_of_repeated_examples_members_counts()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Assert.Equal("[2,3]", Examples("""{ "examples": [ 1 ], "examples": [ 2, 3 ] }""", "0", outputFormat));
            }
        }

        [Fact]
        public void Get_examples_gives_strict_json_for_a_schema_parsed_with_comments_and_trailing_commas()
        {
            JsonElement schema = ParseLenient("""{ "examples": [ 1 , /* two */ { "a" : [ 2 , ] , } , ] }""");

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Validator validator = new();
                validator.AddSchema(SchemaUri, schema);

                string? examples = validator.Evaluate(SchemaUri, Parse("0"), outputFormat).GetExamples("")?.GetRawText();

                Assert.Equal("[1,{\"a\":[2]}]", examples);
            }
        }

        [Fact]
        public void Get_examples_does_not_depend_on_the_instance_json_document()
        {
            Validator validator = CreateValidator("""{ "properties": { "a": { "examples": [ "x" ] } } }""");
            EvaluationResult result;
            using (JsonDocument document = JsonDocument.Parse("""{ "a": 1 }"""))
            {
                result = validator.Evaluate(SchemaUri, document.RootElement, OutputFormat.Basic);
            }

            Assert.Equal("[\"x\"]", result.GetExamples("/a")?.GetRawText());
        }

        [Fact]
        public void The_examples_units_in_annotations_are_where_each_value_came_from()
        {
            const string Schema = """{ "examples": [ 1 ], "allOf": [ { "examples": [ 2 ] } ] }""";

            EvaluationResult basic = Evaluate(Schema, "0", OutputFormat.Basic);

            Assert.Equal(
                Sorted(["/allOf/0/examples @  = [2]", "/examples @  = [1]"]),
                BasicAnnotationTriples(basic));
        }

        // default: section 9.2 of the Validation standard says an implementation SHOULD remove duplicates. The library keeps them, each with its schema location.

        [Fact]
        public void Equal_default_values_at_one_place_are_kept_one_unit_for_each_schema_location()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate("""{ "default": 1, "allOf": [ { "default": 1 }, { "default": 1 } ] }""", "0", outputFormat);

                List<OutputUnit> defaults = AllUnits(result).Where(unit => unit.Annotation.HasValue && KeywordName(unit) == "default").ToList();
                Assert.Equal(Sorted(["/allOf/0/default", "/allOf/1/default", "/default"]), Sorted(defaults.Select(unit => unit.KeywordLocation)));
                Assert.All(defaults, unit => Assert.Equal("1", AnnotationText(unit)));
            }
        }
    }
}
