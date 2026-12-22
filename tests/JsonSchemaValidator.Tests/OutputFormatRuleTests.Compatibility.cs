using System.Reflection;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// What the library promises about compatibility and exceptions, and only that. Not tested, because the library does not
    /// promise them: the output of JsonSerializer, equal cost, that every program that uses the library compiles again after
    /// an update, which exceptions a format meets during evaluation, and the stack each format needs.
    /// </summary>
    public class Compatibility
    {
        // Binary compatibility: these public members keep their names and signatures.

        [Fact]
        public void The_earlier_public_members_are_still_there_with_their_signatures()
        {
            Assert.NotNull(typeof(Validator).GetConstructor(Type.EmptyTypes));
            Assert.NotNull(typeof(Validator).GetConstructor([typeof(ValidatorOptions)]));
            AssertMethod(typeof(Validator), "AddSchema", typeof(void), typeof(Uri), typeof(JsonElement));
            AssertMethod(typeof(Validator), "AddSchema", typeof(void), typeof(Uri), typeof(string));
            AssertMethod(typeof(Validator), "Evaluate", typeof(EvaluationResult), typeof(Uri), typeof(JsonElement));

            AssertProperty(typeof(ValidatorOptions), "DefaultDialect", typeof(Dialect));
            // AssertFormat is a bool?. Null, the default, means that the option is not set.
            AssertProperty(typeof(ValidatorOptions), "AssertFormat", typeof(bool?));
            AssertProperty(typeof(EvaluationResult), "Valid", typeof(bool));
            AssertProperty(typeof(EvaluationResult), "Errors", typeof(IReadOnlyList<OutputUnit>));
            AssertProperty(typeof(OutputUnit), "KeywordLocation", typeof(string));
            AssertProperty(typeof(OutputUnit), "AbsoluteKeywordLocation", typeof(string));
            AssertProperty(typeof(OutputUnit), "InstanceLocation", typeof(string));
            AssertProperty(typeof(OutputUnit), "Error", typeof(string));
            AssertProperty(typeof(InvalidSchemaException), "RetrievalUri", typeof(Uri));
            AssertProperty(typeof(InvalidSchemaException), "Errors", typeof(IReadOnlyList<OutputUnit>));
            AssertProperty(typeof(UnresolvableReferenceException), "Reference", typeof(string));
            AssertProperty(typeof(UnresolvableReferenceException), "AbsoluteKeywordLocation", typeof(string));

            Assert.Equal(
                ["Draft202012", "Draft201909", "Draft07", "Draft06", "Draft04", "Draft03"],
                Enum.GetNames<Dialect>());
            Assert.Equal([0, 1, 2, 3, 4, 5], Enum.GetValues<Dialect>().Select(value => (int)value));

            static void AssertMethod(Type type, string name, Type returnType, params Type[] parameterTypes)
            {
                MethodInfo? method = type.GetMethod(name, parameterTypes);
                Assert.NotNull(method);
                Assert.True(method.IsPublic);
                Assert.Equal(returnType, method.ReturnType);
            }

            static void AssertProperty(Type type, string name, Type propertyType)
            {
                PropertyInfo? property = type.GetProperty(name);
                Assert.NotNull(property);
                Assert.Equal(propertyType, property.PropertyType);
                Assert.True(property.GetMethod?.IsPublic);
            }
        }

        // The results of the two-argument Evaluate.

        public static TheoryData<string, string, string[]> TwoArgumentCases()
        {
            // The units of each case, as pairs of keyword location and instance location. A keyword that failed and is part of why
            // the instance is not valid has a unit, and a keyword whose value is the schema false shares one unit with that schema.
            // Nothing under a failed not, a failed contains or a oneOf that failed because two branches passed has a unit.
            return new TheoryData<string, string, string[]>
            {
                { """{ "items": { "type": "string" } }""", """[ 1, "ok", 2 ]""", ["/items @ ", "/items/type @ /0", "/items/type @ /2"] },
                { """{ "additionalProperties": false, "properties": { "a": true } }""", """{ "a": 1, "b": 2 }""", ["/additionalProperties @ /b"] },
                { """{ "anyOf": [ { "type": "string" }, { "minimum": 5 } ] }""", "1", ["/anyOf @ ", "/anyOf/0/type @ ", "/anyOf/1/minimum @ "] },
                { """{ "oneOf": [ true, true ] }""", "1", ["/oneOf @ "] },
                { """{ "not": { "type": "integer" } }""", "1", ["/not @ "] },
                { """{ "contains": { "type": "string" } }""", "[ 1 ]", ["/contains @ "] },
                { """{ "$ref": "#/$defs/f", "$defs": { "f": false } }""", "1", ["/$ref @ "] },
                { "false", "1", [" @ "] },
                { """{ "required": [ "a", "b" ] }""", "{}", ["/required @ "] },
                { """{ "propertyNames": { "maxLength": 1 } }""", """{ "ab": 1 }""", ["/propertyNames @ ", "/propertyNames/maxLength @ /ab"] },
                { """{ "if": { "type": "string" }, "then": { "minLength": 2 }, "else": { "minimum": 5 } }""", "1", ["/else/minimum @ ", "/else @ "] },
                { """{ "type": "integer", "title": "T" }""", "1", [] },
            };
        }

        [Theory]
        [MemberData(nameof(TwoArgumentCases))]
        public void The_two_argument_evaluate_gives_the_expected_units(string schemaText, string instanceJson, string[] expectedPairs)
        {
            EvaluationResult result = EvaluateTwoArgument(schemaText, instanceJson);

            Assert.Equal(expectedPairs.Length == 0, result.Valid);
            Assert.Equal(Sorted(expectedPairs), LocationPairs(result.Errors));
            Assert.All(result.Errors, unit =>
            {
                Assert.False(string.IsNullOrEmpty(unit.Error));
                Assert.StartsWith(AbsolutePrefix, unit.AbsoluteKeywordLocation, StringComparison.Ordinal);
            });
        }

        [Fact]
        public void A_reference_to_false_shares_one_unit_whose_absolute_location_is_the_false_schema()
        {
            EvaluationResult result = EvaluateTwoArgument("""{ "$ref": "#/$defs/f", "$defs": { "f": false } }""", "1");

            OutputUnit unit = Assert.Single(result.Errors);
            Assert.Equal("/$ref", unit.KeywordLocation);
            Assert.Equal(AbsolutePrefix + "/$defs/f", unit.AbsoluteKeywordLocation);
        }

        [Theory]
        [MemberData(nameof(TwoArgumentCases))]
        public void The_new_members_have_fixed_values_on_results_of_the_two_argument_evaluate(string schemaText, string instanceJson, string[] expectedPairs)
        {
            _ = expectedPairs;
            EvaluationResult result = EvaluateTwoArgument(schemaText, instanceJson);

            Assert.Empty(result.Annotations);
            Assert.Equal(OutputFormat.Basic, result.OutputFormat);
            Assert.False(result.AnnotationsCollected);
            Assert.Null(result.GetExamples(""));
            Assert.Null(result.GetExamples("/0"));
            Assert.All(result.Errors, unit =>
            {
                Assert.False(unit.Valid);
                Assert.Null(unit.Annotation);
                Assert.Empty(unit.Errors);
                Assert.Empty(unit.Annotations);
            });
        }

        [Fact]
        public void The_two_argument_evaluate_collects_no_annotation_even_where_basic_from_the_overload_has_some()
        {
            const string Schema = """{ "title": "T", "examples": [ 1 ], "properties": { "a": { "default": 0 } } }""";

            EvaluationResult twoArgument = EvaluateTwoArgument(Schema, """{ "a": 1 }""");
            EvaluationResult basic = Evaluate(Schema, """{ "a": 1 }""", OutputFormat.Basic);

            Assert.Empty(twoArgument.Annotations);
            Assert.Null(twoArgument.GetExamples(""));
            Assert.NotEmpty(basic.Annotations);
            Assert.Equal("[1]", basic.GetExamples("")?.GetRawText());
        }

        [Fact]
        public void The_two_argument_evaluate_throws_the_expected_argument_exceptions()
        {
            Validator validator = CreateValidator("{}");

            Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1")));
            Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("s", UriKind.Relative), Parse("1")));
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default));
        }

        // Exceptions from loading and checking schemas are the same in every format.

        public static TheoryData<string, string> UnresolvableSchemas()
        {
            return new TheoryData<string, string>
            {
                // The reference is behind a keyword that fails first, so Flag could stop before it. Loading comes first.
                { """{ "type": "string", "allOf": [ { "$ref": "https://example.com/missing" } ] }""", "https://example.com/missing" },
                { """{ "$ref": "#/$defs/nothing" }""", "https://example.com/s#/$defs/nothing" },
                { """{ "$schema": "https://example.com/no-such-meta-schema" }""", "https://example.com/no-such-meta-schema" },
            };
        }

        [Theory]
        [MemberData(nameof(UnresolvableSchemas))]
        public void Unresolvable_reference_exception_is_the_same_in_every_format(string schemaText, string expectedReference)
        {
            UnresolvableReferenceException expected = Assert.Throws<UnresolvableReferenceException>(() => EvaluateTwoArgument(schemaText, "1"));
            Assert.Equal(expectedReference, expected.Reference);

            foreach (OutputFormat outputFormat in AllFormats)
            {
                UnresolvableReferenceException actual = Assert.Throws<UnresolvableReferenceException>(() => Evaluate(schemaText, "1", outputFormat));
                Assert.Equal(expected.Reference, actual.Reference);
                Assert.Equal(expected.AbsoluteKeywordLocation, actual.AbsoluteKeywordLocation);
            }
        }

        public static TheoryData<string> InvalidSchemas()
        {
            return new TheoryData<string>
            {
                // Not valid against the meta-schema, behind a keyword that fails first.
                """{ "type": "string", "properties": { "a": { "minimum": "five" } } }""",
                """{ "type": 42 }""",
                // A loop of references found before the instance is looked at.
                """{ "$ref": "#" }""",
                """{ "allOf": [ { "$ref": "#/$defs/a" } ], "$defs": { "a": { "$ref": "#/$defs/b" }, "b": { "$ref": "#/$defs/a" } } }""",
                // A pattern that is not a regular expression the library can use.
                """{ "type": "string", "pattern": "(?i)x" }""",
            };
        }

        [Theory]
        [MemberData(nameof(InvalidSchemas))]
        public void Invalid_schema_exception_from_checking_schemas_is_the_same_in_every_format(string schemaText)
        {
            InvalidSchemaException expected = Assert.Throws<InvalidSchemaException>(() => EvaluateTwoArgument(schemaText, "1"));

            foreach (OutputFormat outputFormat in AllFormats)
            {
                InvalidSchemaException actual = Assert.Throws<InvalidSchemaException>(() => Evaluate(schemaText, "1", outputFormat));
                Assert.Equal(expected.RetrievalUri, actual.RetrievalUri);
                Assert.Equal(Sorted(expected.Errors.Select(ErrorKey)), Sorted(actual.Errors.Select(ErrorKey)));
            }
        }

        [Fact]
        public void Two_schemas_that_claim_one_uri_throw_invalid_schema_exception_in_every_format()
        {
            foreach (OutputFormat? outputFormat in AllFormats.Cast<OutputFormat?>().Append(null))
            {
                Validator validator = new();
                validator.AddSchema(new Uri("https://example.com/first"), """{ "$id": "https://example.com/claimed" }""");
                validator.AddSchema(new Uri("https://example.com/second"), """{ "$id": "https://example.com/claimed" }""");

                InvalidSchemaException exception = outputFormat is OutputFormat format
                    ? Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri("https://example.com/first"), Parse("1"), format))
                    : Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri("https://example.com/first"), Parse("1")));
                Assert.Equal(new Uri("https://example.com/second"), exception.RetrievalUri);
            }
        }

        [Fact]
        public void The_exception_from_checking_schemas_does_not_depend_on_the_format_of_an_earlier_call()
        {
            // The same validator: the first call in Flag throws, and so does every later call, in every format.
            Validator validator = CreateValidator("""{ "type": "string", "properties": { "a": { "minimum": "five" } } }""");

            foreach (OutputFormat outputFormat in AllFormats)
            {
                Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1"), outputFormat));
            }

            Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
        }
    }
}
