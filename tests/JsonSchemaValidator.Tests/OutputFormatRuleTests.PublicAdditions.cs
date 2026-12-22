using System.Reflection;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// <see cref="OutputFormat"/>, the overload of <c>Evaluate</c> that takes one and every exception it throws for its arguments
    /// and its schema, and the members of <see cref="EvaluationResult"/> and <see cref="OutputUnit"/> that hold annotations and
    /// nested results.
    /// </summary>
    public class PublicAdditions
    {
        // OutputFormat.

        [Fact]
        public void Output_format_has_exactly_the_four_formats_with_the_values_one_to_four()
        {
            Assert.Equal(1, (int)OutputFormat.Flag);
            Assert.Equal(2, (int)OutputFormat.Basic);
            Assert.Equal(3, (int)OutputFormat.Detailed);
            Assert.Equal(4, (int)OutputFormat.Verbose);
            Assert.Equal(["Flag", "Basic", "Detailed", "Verbose"], Enum.GetNames<OutputFormat>());
        }

        [Fact]
        public void No_member_of_output_format_has_the_value_zero_so_the_default_is_not_a_format()
        {
            Assert.False(Enum.IsDefined(default(OutputFormat)));
            Assert.DoesNotContain(Enum.GetValues<OutputFormat>(), value => (int)value == 0);
        }

        // The overload with an output format: its signature and names.

        [Fact]
        public void The_overload_with_an_output_format_has_the_expected_signature()
        {
            MethodInfo? method = typeof(Validator).GetMethod("Evaluate", [typeof(Uri), typeof(JsonElement), typeof(OutputFormat)]);

            Assert.NotNull(method);
            Assert.Equal(typeof(EvaluationResult), method.ReturnType);
            Assert.Equal(["schemaUri", "instance", "outputFormat"], method.GetParameters().Select(parameter => parameter.Name));
            Assert.All(method.GetParameters(), parameter => Assert.False(parameter.IsOptional));
        }

        [Fact]
        public void The_annotation_members_of_evaluation_result_and_output_unit_have_the_expected_types()
        {
            Assert.Equal(typeof(IReadOnlyList<OutputUnit>), typeof(EvaluationResult).GetProperty("Annotations")?.PropertyType);
            Assert.Equal(typeof(OutputFormat), typeof(EvaluationResult).GetProperty("OutputFormat")?.PropertyType);
            Assert.Equal(typeof(bool), typeof(EvaluationResult).GetProperty("AnnotationsCollected")?.PropertyType);

            MethodInfo? getExamples = typeof(EvaluationResult).GetMethod("GetExamples", [typeof(string)]);
            Assert.NotNull(getExamples);
            Assert.Equal(typeof(JsonElement?), getExamples.ReturnType);
            Assert.Equal("instanceLocation", Assert.Single(getExamples.GetParameters()).Name);

            Assert.Equal(typeof(bool), typeof(OutputUnit).GetProperty("Valid")?.PropertyType);
            Assert.Equal(typeof(JsonElement?), typeof(OutputUnit).GetProperty("Annotation")?.PropertyType);
            Assert.Equal(typeof(IReadOnlyList<OutputUnit>), typeof(OutputUnit).GetProperty("Errors")?.PropertyType);
            Assert.Equal(typeof(IReadOnlyList<OutputUnit>), typeof(OutputUnit).GetProperty("Annotations")?.PropertyType);
        }

        // The exceptions of the overload with an output format.

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_null_schema_uri_throws_argument_null_exception(OutputFormat outputFormat)
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1"), outputFormat));
        }

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_relative_schema_uri_throws_argument_exception(OutputFormat outputFormat)
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("s", UriKind.Relative), Parse("1"), outputFormat));
        }

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void An_instance_with_no_value_throws_argument_exception(OutputFormat outputFormat)
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default, outputFormat));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        [InlineData(-1)]
        [InlineData(int.MaxValue)]
        public void An_output_format_that_is_not_a_member_throws_argument_out_of_range_exception(int value)
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(SchemaUri, Parse("1"), (OutputFormat)value));
        }

        [Fact]
        public void A_call_that_throws_argument_out_of_range_exception_does_not_count_as_the_first_call()
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(SchemaUri, Parse("1"), (OutputFormat)0));

            // AddSchema throws InvalidOperationException after the first call to Evaluate. Here it must not.
            validator.AddSchema(new Uri("https://example.com/added-later"), """{ "type": "string" }""");
            Assert.False(validator.Evaluate(new Uri("https://example.com/added-later"), Parse("1"), OutputFormat.Basic).Valid);
        }

        [Fact]
        public void Calls_that_throw_argument_null_exception_or_argument_exception_do_not_count_as_the_first_call()
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1"), OutputFormat.Verbose));
            Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("s", UriKind.Relative), Parse("1"), OutputFormat.Verbose));
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default, OutputFormat.Verbose));

            validator.AddSchema(new Uri("https://example.com/added-later"), """{ "type": "string" }""");
            Assert.False(validator.Evaluate(new Uri("https://example.com/added-later"), Parse("1"), OutputFormat.Verbose).Valid);
        }

        [Fact]
        public void A_call_that_passes_its_checks_is_the_first_call_and_add_schema_then_throws()
        {
            Validator validator = CreateValidator("{}");

            validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Flag);

            Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/added-later"), "{}"));
        }

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_schema_uri_that_names_no_schema_throws_unresolvable_reference_exception(OutputFormat outputFormat)
        {
            Validator validator = CreateValidator("{}");

            UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(
                () => validator.Evaluate(new Uri("https://example.com/not-added"), Parse("1"), outputFormat));

            Assert.Equal("https://example.com/not-added", exception.Reference);
            Assert.Null(exception.AbsoluteKeywordLocation);
        }

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void A_schema_that_is_not_valid_against_its_meta_schema_throws_invalid_schema_exception(OutputFormat outputFormat)
        {
            Validator validator = CreateValidator("""{ "type": 42 }""");

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1"), outputFormat));

            Assert.Equal(SchemaUri, exception.RetrievalUri);
            Assert.NotEmpty(exception.Errors);
        }

        // AnnotationsCollected and OutputFormat on the result.

        [Theory]
        [InlineData(OutputFormat.Flag, false)]
        [InlineData(OutputFormat.Basic, true)]
        [InlineData(OutputFormat.Detailed, true)]
        [InlineData(OutputFormat.Verbose, true)]
        public void Annotations_are_collected_with_basic_detailed_and_verbose_and_not_with_flag(OutputFormat outputFormat, bool expected)
        {
            Assert.Equal(expected, Evaluate("""{ "title": "T" }""", "1", outputFormat).AnnotationsCollected);
            Assert.Equal(expected, Evaluate("""{ "type": "string" }""", "1", outputFormat).AnnotationsCollected);
        }

        [Fact]
        public void The_two_argument_evaluate_does_not_collect_annotations()
        {
            Assert.False(EvaluateTwoArgument("""{ "title": "T" }""", "1").AnnotationsCollected);
            Assert.False(EvaluateTwoArgument("""{ "type": "string" }""", "1").AnnotationsCollected);
        }

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void The_output_format_of_the_result_is_the_format_asked_for(OutputFormat outputFormat)
        {
            Assert.Equal(outputFormat, Evaluate("""{ "title": "T" }""", "1", outputFormat).OutputFormat);
            Assert.Equal(outputFormat, Evaluate("""{ "type": "string" }""", "1", outputFormat).OutputFormat);
        }

        [Fact]
        public void The_output_format_of_a_result_of_the_two_argument_evaluate_is_basic()
        {
            Assert.Equal(OutputFormat.Basic, EvaluateTwoArgument("""{ "title": "T" }""", "1").OutputFormat);
            Assert.Equal(OutputFormat.Basic, EvaluateTwoArgument("""{ "type": "string" }""", "1").OutputFormat);
        }

        // EvaluationResult.Annotations.

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Annotations_of_the_result_is_never_null(OutputFormat outputFormat)
        {
            Assert.NotNull(Evaluate("""{ "title": "T" }""", "1", outputFormat).Annotations);
            Assert.NotNull(Evaluate("""{ "title": "T", "type": "string" }""", "1", outputFormat).Annotations);
            Assert.NotNull(EvaluateTwoArgument("""{ "title": "T" }""", "1").Annotations);
        }

        [Theory]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Annotations_of_the_result_is_empty_when_valid_is_false(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate("""{ "title": "T", "type": "string" }""", "1", outputFormat);

            Assert.False(result.Valid);
            Assert.Empty(result.Annotations);
        }

        [Fact]
        public void Annotations_of_the_result_is_empty_when_annotations_are_not_collected()
        {
            EvaluationResult flag = Evaluate("""{ "title": "T" }""", "1", OutputFormat.Flag);
            EvaluationResult twoArgument = EvaluateTwoArgument("""{ "title": "T" }""", "1");

            Assert.True(flag.Valid);
            Assert.Empty(flag.Annotations);
            Assert.True(twoArgument.Valid);
            Assert.Empty(twoArgument.Annotations);
        }

        [Fact]
        public void Annotations_of_the_result_can_be_empty_when_valid_is_true()
        {
            EvaluationResult result = Evaluate("""{ "type": "integer" }""", "1", OutputFormat.Basic);

            Assert.True(result.Valid);
            Assert.True(result.AnnotationsCollected);
            Assert.Empty(result.Annotations);
        }

        [Fact]
        public void Annotations_of_a_valid_basic_result_holds_the_retained_annotations()
        {
            EvaluationResult result = Evaluate("""{ "title": "T", "type": "integer" }""", "1", OutputFormat.Basic);

            OutputUnit unit = Assert.Single(result.Annotations);
            Assert.Equal("/title", unit.KeywordLocation);
            Assert.Equal("\"T\"", AnnotationText(unit));
        }

        // GetExamples: its exceptions. Its values are in GetExamplesRules.

        [Theory]
        [InlineData(OutputFormat.Flag)]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Get_examples_with_null_throws_argument_null_exception(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate("""{ "examples": [ 1 ] }""", "1", outputFormat);

            Assert.Throws<ArgumentNullException>(() => result.GetExamples(null!));
        }

        [Fact]
        public void Get_examples_with_null_throws_argument_null_exception_on_a_result_of_the_two_argument_evaluate()
        {
            EvaluationResult result = EvaluateTwoArgument("""{ "examples": [ 1 ] }""", "1");

            Assert.Throws<ArgumentNullException>(() => result.GetExamples(null!));
        }

        [Theory]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void After_get_examples_throws_the_result_and_its_units_are_unchanged_and_usable(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate("""{ "examples": [ 1, 2 ], "title": "T" }""", "1", outputFormat);
            string? examplesBefore = result.GetExamples("")?.GetRawText();
            List<string> annotationsBefore = Sorted(AllUnits(result).Where(unit => unit.Annotation.HasValue).Select(AnnotationKey));

            Assert.Throws<ArgumentNullException>(() => result.GetExamples(null!));

            Assert.True(result.Valid);
            Assert.Equal("[1,2]", examplesBefore);
            Assert.Equal(examplesBefore, result.GetExamples("")?.GetRawText());
            Assert.Equal(annotationsBefore, Sorted(AllUnits(result).Where(unit => unit.Annotation.HasValue).Select(AnnotationKey)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("/")]
        [InlineData("/0")]
        [InlineData("/a~1b")]
        [InlineData("not a pointer")]
        [InlineData("#")]
        [InlineData("~")]
        [InlineData("/a~2")]
        [InlineData("/\u00e9")]
        public void Get_examples_throws_nothing_for_a_string_that_is_not_null(string instanceLocation)
        {
            foreach (OutputFormat outputFormat in AllFormats)
            {
                EvaluationResult result = Evaluate("""{ "examples": [ 1 ] }""", "1", outputFormat);
                _ = result.GetExamples(instanceLocation);
            }

            _ = EvaluateTwoArgument("""{ "examples": [ 1 ] }""", "1").GetExamples(instanceLocation);
        }

        // OutputUnit.Valid, Annotation, Errors and Annotations.

        [Theory]
        [InlineData(OutputFormat.Basic)]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Errors_and_annotations_of_every_unit_are_never_null(OutputFormat outputFormat)
        {
            foreach ((string schema, string instance) in new[]
            {
                ("""{ "properties": { "a": { "type": "string", "title": "A" } }, "title": "T" }""", """{ "a": 1 }"""),
                ("""{ "properties": { "a": { "type": "string", "title": "A" } }, "title": "T" }""", """{ "a": "x" }"""),
            })
            {
                EvaluationResult result = Evaluate(schema, instance, outputFormat);
                Assert.NotEmpty(AllUnits(result));
                Assert.All(AllUnits(result), unit =>
                {
                    Assert.NotNull(unit.Errors);
                    Assert.NotNull(unit.Annotations);
                });
            }
        }

        [Theory]
        [InlineData(OutputFormat.Detailed)]
        [InlineData(OutputFormat.Verbose)]
        public void Errors_of_a_unit_is_empty_when_it_passed_and_annotations_is_empty_when_it_failed(OutputFormat outputFormat)
        {
            EvaluationResult result = Evaluate(
                """{ "anyOf": [ { "properties": { "a": { "type": "string" } } }, { "properties": { "a": { "title": "A" } } } ] }""",
                """{ "a": 1 }""",
                outputFormat);

            Assert.True(result.Valid);
            Assert.All(AllUnits(result), unit => Assert.Empty(unit.Valid ? unit.Errors : unit.Annotations));
        }

        [Theory]
        [InlineData("""{ "properties": { "a": { "type": "string" } } }""", """{ "a": 1 }""")]
        [InlineData("""{ "items": { "title": "T" } }""", "[ 1 ]")]
        [InlineData("""{ "allOf": [ { "title": "T" }, { "type": "string" } ] }""", "1")]
        public void Errors_and_annotations_of_every_unit_are_empty_in_basic(string schemaText, string instanceJson)
        {
            EvaluationResult result = Evaluate(schemaText, instanceJson, OutputFormat.Basic);

            Assert.NotEmpty(result.Errors.Concat(result.Annotations));
            Assert.All(result.Errors.Concat(result.Annotations), unit =>
            {
                Assert.Empty(unit.Errors);
                Assert.Empty(unit.Annotations);
            });
        }

        [Fact]
        public void A_json_null_annotation_is_a_present_value_whose_kind_is_null()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate("""{ "default": null }""", "1", outputFormat);

                OutputUnit unit = Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/default");
                Assert.True(unit.Annotation.HasValue);
                Assert.Equal(JsonValueKind.Null, unit.Annotation.Value.ValueKind);
                Assert.Equal("null", unit.Annotation.Value.GetRawText());
            }
        }

        [Fact]
        public void A_unit_with_no_annotation_has_null_and_never_a_value_whose_kind_is_undefined()
        {
            EvaluationResult result = Evaluate("""{ "type": "integer", "title": "T" }""", "1", OutputFormat.Verbose);

            OutputUnit type = Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/type");
            Assert.Null(type.Annotation);
            Assert.All(AllUnits(result), unit =>
            {
                if (unit.Annotation is JsonElement value)
                {
                    Assert.NotEqual(JsonValueKind.Undefined, value.ValueKind);
                }
            });
        }

        [Fact]
        public void In_verbose_a_failed_branch_of_an_any_of_that_passed_is_in_annotations_with_valid_false()
        {
            EvaluationResult result = Evaluate("""{ "anyOf": [ { "type": "string" }, { "type": "integer" } ] }""", "1", OutputFormat.Verbose);

            Assert.True(result.Valid);
            OutputUnit anyOf = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/anyOf");
            Assert.True(anyOf.Valid);
            Assert.Empty(anyOf.Errors);
            OutputUnit failedBranch = Assert.Single(anyOf.Annotations, unit => unit.KeywordLocation == "/anyOf/0");
            Assert.False(failedBranch.Valid);
            Assert.Single(anyOf.Annotations, unit => unit.KeywordLocation == "/anyOf/1" && unit.Valid);
        }

        [Fact]
        public void In_verbose_a_passing_type_under_a_failed_schema_is_in_errors_with_valid_true()
        {
            EvaluationResult result = Evaluate("""{ "type": "integer", "minimum": 5 }""", "1", OutputFormat.Verbose);

            Assert.False(result.Valid);
            OutputUnit type = Assert.Single(result.Errors, unit => unit.KeywordLocation == "/type");
            Assert.True(type.Valid);
            Assert.Single(result.Errors, unit => unit.KeywordLocation == "/minimum" && !unit.Valid);
        }

        [Fact]
        public void The_keyword_that_produced_an_annotation_is_the_last_token_of_the_keyword_location_with_escapes_read()
        {
            EvaluationResult result = Evaluate("""{ "a/b~c": 1, "properties": { "x": { "~title/": 2 } } }""", """{ "x": 0 }""", OutputFormat.Basic);

            OutputUnit unknownAtRoot = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/a~1b~0c");
            Assert.Equal("a/b~c", KeywordName(unknownAtRoot));
            Assert.Equal("1", AnnotationText(unknownAtRoot));

            OutputUnit unknownInProperty = Assert.Single(result.Annotations, unit => unit.KeywordLocation == "/properties/x/~0title~1");
            Assert.Equal("~title/", KeywordName(unknownInProperty));
            Assert.Equal("/x", unknownInProperty.InstanceLocation);
        }
    }
}
