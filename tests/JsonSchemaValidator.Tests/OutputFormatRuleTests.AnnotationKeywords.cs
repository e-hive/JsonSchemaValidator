using System.Text.Json;

namespace JsonSchemaValidator.Tests;

public static partial class OutputFormatRuleTests
{
    /// <summary>
    /// Which keyword produces which annotation, when, and with which value, and the strict form of every annotation value. Each
    /// value is compared as raw text, because the strict form fixes it: the tokens in order, with no comments, trailing commas
    /// or whitespace, and every string and number as written.
    /// <para>
    /// The produced annotation is read from Verbose, which shows every produced annotation. Where the result is
    /// valid it is also read from Basic, which shows the retained ones.
    /// </para>
    /// </summary>
    public class AnnotationKeywords
    {
        /// <summary>
        /// The annotation of the keyword node of the root schema at <paramref name="keywordLocation"/> in Verbose, or
        /// <see langword="null"/> when it has none. The keyword node must exist, as it does for every keyword used here.
        /// </summary>
        private static string? ProducedAnnotation(EvaluationResult verbose, string keywordLocation)
        {
            OutputUnit unit = Assert.Single(TopLevelUnits(verbose), candidate => candidate.KeywordLocation == keywordLocation);
            Assert.Equal(string.Empty, unit.InstanceLocation);
            return unit.Annotation?.GetRawText();
        }

        private static void AssertProduced(string schemaText, string instanceJson, string keywordLocation, string? expected)
        {
            EvaluationResult verbose = Evaluate(schemaText, instanceJson, OutputFormat.Verbose);
            Assert.Equal(expected, ProducedAnnotation(verbose, keywordLocation));

            EvaluationResult basic = Evaluate(schemaText, instanceJson, OutputFormat.Basic);
            if (basic.Valid)
            {
                List<OutputUnit> retained = basic.Annotations.Where(unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation.Length == 0).ToList();
                if (expected is null)
                {
                    Assert.Empty(retained);
                }
                else
                {
                    Assert.Equal(expected, AnnotationText(Assert.Single(retained)));
                }
            }
        }

        // prefixItems.

        [Theory]
        [InlineData("[ 1, 2, 3 ]", "1")]
        [InlineData("[ 1, 2 ]", "1")]
        [InlineData("[ 1 ]", "0")]
        [InlineData("[]", null)]
        [InlineData("\"text\"", null)]
        public void Prefix_items_produces_the_largest_index_it_applied_a_subschema_to(string instanceJson, string? expected)
        {
            AssertProduced("""{ "prefixItems": [ true, true ] }""", instanceJson, "/prefixItems", expected);
        }

        // items.

        [Theory]
        [InlineData("""{ "items": true }""", "[ 1 ]", "true")]
        [InlineData("""{ "items": true }""", "[]", null)]
        [InlineData("""{ "items": true }""", "{}", null)]
        [InlineData("""{ "prefixItems": [ true ], "items": true }""", "[ 1 ]", null)]
        [InlineData("""{ "prefixItems": [ true ], "items": true }""", "[ 1, 2 ]", "true")]
        public void Items_produces_true_when_it_applied_its_subschema_to_at_least_one_item(string schemaText, string instanceJson, string? expected)
        {
            AssertProduced(schemaText, instanceJson, "/items", expected);
        }

        // contains.

        [Theory]
        [InlineData("""[ 1, "a", 2 ]""", "[0,2]")]
        [InlineData("[ 1, 2 ]", "[0,1]")]
        [InlineData("[]", "[]")]
        [InlineData("""[ "a" ]""", "[]")]
        [InlineData("1", null)]
        public void Contains_produces_the_ascending_indexes_where_its_subschema_passed_for_any_array(string instanceJson, string? expected)
        {
            AssertProduced("""{ "contains": { "type": "integer" } }""", instanceJson, "/contains", expected);
        }

        // properties, patternProperties, additionalProperties.

        [Theory]
        [InlineData("""{ "a": 1, "c": 3, "b": 2 }""", "[\"a\",\"b\"]")]
        [InlineData("""{ "b": 2, "a": 1 }""", "[\"b\",\"a\"]")]
        [InlineData("""{ "c": 3 }""", "[]")]
        [InlineData("{}", "[]")]
        [InlineData("42", null)]
        public void Properties_produces_the_instance_names_that_are_names_in_its_value_in_the_instance_order(string instanceJson, string? expected)
        {
            AssertProduced("""{ "properties": { "b": true, "a": true, "z": true } }""", instanceJson, "/properties", expected);
        }

        [Fact]
        public void Properties_names_a_property_whose_subschema_failed_too()
        {
            AssertProduced("""{ "properties": { "a": { "type": "string" }, "b": true } }""", """{ "a": 1, "b": 2 }""", "/properties", "[\"a\",\"b\"]");
        }

        [Theory]
        [InlineData("""{ "xy": 1, "q": 2, "ay": 3 }""", "[\"xy\",\"ay\"]")]
        [InlineData("""{ "q": 2 }""", "[]")]
        [InlineData("[ 1 ]", null)]
        public void Pattern_properties_produces_the_instance_names_that_match_at_least_one_pattern(string instanceJson, string? expected)
        {
            AssertProduced("""{ "patternProperties": { "^x": true, "y$": true } }""", instanceJson, "/patternProperties", expected);
        }

        [Theory]
        [InlineData("""{ "a": 1, "bb": 2, "c": 3, "d": 4 }""", "[\"c\",\"d\"]")]
        [InlineData("""{ "a": 1, "bb": 2 }""", "[]")]
        [InlineData("\"a\"", null)]
        public void Additional_properties_produces_the_names_it_applied_its_subschema_to(string instanceJson, string? expected)
        {
            AssertProduced("""{ "properties": { "a": true }, "patternProperties": { "^b": true }, "additionalProperties": true }""", instanceJson, "/additionalProperties", expected);
        }

        // unevaluatedItems and unevaluatedProperties.

        [Theory]
        [InlineData("[ 1, 2 ]", "true")]
        [InlineData("[ 1 ]", null)]
        [InlineData("[]", null)]
        [InlineData("{}", null)]
        public void Unevaluated_items_produces_true_when_it_applied_its_subschema_to_at_least_one_item(string instanceJson, string? expected)
        {
            AssertProduced("""{ "prefixItems": [ true ], "unevaluatedItems": true }""", instanceJson, "/unevaluatedItems", expected);
        }

        [Theory]
        [InlineData("""{ "a": 1, "c": 3, "b": 2 }""", "[\"c\",\"b\"]")]
        [InlineData("""{ "a": 1 }""", "[]")]
        [InlineData("{}", "[]")]
        [InlineData("[ 1 ]", null)]
        public void Unevaluated_properties_produces_the_names_it_applied_its_subschema_to(string instanceJson, string? expected)
        {
            AssertProduced("""{ "properties": { "a": true }, "unevaluatedProperties": true }""", instanceJson, "/unevaluatedProperties", expected);
        }

        // format.

        [Theory]
        [InlineData("\"127.0.0.1\"")]
        [InlineData("\"not an address\"")]
        [InlineData("5")]
        [InlineData("null")]
        public void Format_produces_its_value_always_when_it_does_not_assert(string instanceJson)
        {
            AssertProduced("""{ "format": "ipv4" }""", instanceJson, "/format", "\"ipv4\"");
        }

        [Fact]
        public void Format_produces_an_unknown_format_value_too()
        {
            AssertProduced("""{ "format": "x-not-a-format" }""", "\"anything\"", "/format", "\"x-not-a-format\"");
        }

        [Theory]
        [InlineData("\"127.0.0.1\"", true)]
        [InlineData("\"not an address\"", false)]
        [InlineData("5", true)]
        public void Format_produces_its_value_whether_or_not_it_asserts_and_whether_or_not_the_value_matches(string instanceJson, bool expectedValid)
        {
            ValidatorOptions options = new() { AssertFormat = true };

            EvaluationResult verbose = Evaluate("""{ "format": "ipv4" }""", instanceJson, OutputFormat.Verbose, options);

            Assert.Equal(expectedValid, verbose.Valid);
            OutputUnit format = Assert.Single(TopLevelUnits(verbose));
            Assert.Equal(expectedValid, format.Valid);
            Assert.Equal("\"ipv4\"", AnnotationText(format));
        }

        // contentEncoding, contentMediaType, contentSchema.

        [Theory]
        [InlineData("\"eyJhIjoxfQ==\"", "\"base64\"", "\"application/json\"")]
        [InlineData("\"not base64 and not JSON\"", "\"base64\"", "\"application/json\"")]
        [InlineData("1", null, null)]
        [InlineData("{}", null, null)]
        public void Content_encoding_and_content_media_type_produce_their_value_for_a_string_only(string instanceJson, string? expectedEncoding, string? expectedMediaType)
        {
            const string Schema = """{ "contentEncoding": "base64", "contentMediaType": "application/json" }""";

            AssertProduced(Schema, instanceJson, "/contentEncoding", expectedEncoding);
            AssertProduced(Schema, instanceJson, "/contentMediaType", expectedMediaType);
        }

        [Theory]
        [InlineData("""{ "contentMediaType": "application/json", "contentSchema": { "type" : "object", "required": [ "a" ] } }""", "\"[]\"", "{\"type\":\"object\",\"required\":[\"a\"]}")]
        [InlineData("""{ "contentMediaType": "application/json", "contentSchema": { "type" : "object" } }""", "[]", null)]
        [InlineData("""{ "contentSchema": { "type": "object" } }""", "\"{}\"", null)]
        public void Content_schema_produces_its_value_as_json_for_a_string_when_the_schema_object_has_content_media_type(string schemaText, string instanceJson, string? expected)
        {
            AssertProduced(schemaText, instanceJson, "/contentSchema", expected);
        }

        [Fact]
        public void Content_schema_is_never_applied()
        {
            // The content is the JSON text [], which its contentSchema would reject. The instance is still valid, and contentSchema has no nested results.
            EvaluationResult verbose = Evaluate("""{ "contentMediaType": "application/json", "contentSchema": { "type": "object" } }""", "\"[]\"", OutputFormat.Verbose);

            Assert.True(verbose.Valid);
            OutputUnit contentSchema = Assert.Single(verbose.Annotations, unit => unit.KeywordLocation == "/contentSchema");
            Assert.Empty(contentSchema.Annotations);
            Assert.Empty(contentSchema.Errors);
        }

        // The meta-data keywords: their value, always.

        [Theory]
        [InlineData("title", "\"T\"")]
        [InlineData("description", "\"D\"")]
        [InlineData("default", "{\"a\":[1,null]}")]
        [InlineData("deprecated", "true")]
        [InlineData("readOnly", "false")]
        [InlineData("writeOnly", "true")]
        [InlineData("examples", "[1,\"two\",{}]")]
        public void Each_meta_data_keyword_produces_its_value_for_every_instance(string keyword, string expected)
        {
            string schemaText = $$"""{ "{{keyword}}": {{expected}} }""";

            foreach (string instanceJson in new[] { "1", "\"s\"", "null", "true", "[ 1 ]", """{ "a": 1 }""" })
            {
                AssertProduced(schemaText, instanceJson, "/" + keyword, expected);
            }
        }

        // Unknown keywords and $comment.

        [Theory]
        [InlineData("1")]
        [InlineData("[]")]
        [InlineData("{}")]
        public void An_unknown_keyword_produces_its_value_always(string instanceJson)
        {
            AssertProduced("""{ "x-unknown": { "a": [ 1, 2 ], "b": "c" } }""", instanceJson, "/x-unknown", "{\"a\":[1,2],\"b\":\"c\"}");
        }

        [Theory]
        [InlineData("""{ "additionalItems": false }""", "/additionalItems", "false")]
        public void A_keyword_of_an_earlier_dialect_is_an_unknown_keyword_under_2020_12(string schemaText, string keywordLocation, string expected)
        {
            AssertProduced(schemaText, """{ "a": 1 }""", keywordLocation, expected);
            AssertProduced(schemaText, "[ 1, 2 ]", keywordLocation, expected);
        }

        [Fact]
        public void Comment_produces_no_annotation_and_has_no_node()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate("""{ "$comment": "a comment", "allOf": [ { "$comment": "another" } ] }""", "1", outputFormat);

                Assert.DoesNotContain(AllUnits(result), unit => unit.KeywordLocation.EndsWith("/$comment", StringComparison.Ordinal));
            }
        }

        // A keyword that neither the standard nor the library gives an annotation produces none.

        [Theory]
        [InlineData("""{ "type": "integer" }""", "/type")]
        [InlineData("""{ "enum": [ 1 ] }""", "/enum")]
        [InlineData("""{ "const": 1 }""", "/const")]
        [InlineData("""{ "minimum": 0 }""", "/minimum")]
        [InlineData("""{ "allOf": [ true ] }""", "/allOf")]
        [InlineData("""{ "anyOf": [ true ] }""", "/anyOf")]
        [InlineData("""{ "oneOf": [ true ] }""", "/oneOf")]
        [InlineData("""{ "not": false }""", "/not")]
        [InlineData("""{ "if": true }""", "/if")]
        [InlineData("""{ "if": true, "then": true }""", "/then")]
        [InlineData("""{ "if": false, "else": true }""", "/else")]
        [InlineData("""{ "$ref": "#/$defs/a", "$defs": { "a": true } }""", "/$ref")]
        [InlineData("""{ "$dynamicRef": "#d", "$defs": { "a": { "$dynamicAnchor": "d" } } }""", "/$dynamicRef")]
        [InlineData("""{ "uniqueItems": false }""", "/uniqueItems")]
        [InlineData("""{ "maxContains": 2, "contains": true }""", "/maxContains")]
        public void A_keyword_that_is_not_in_the_table_produces_no_annotation(string schemaText, string keywordLocation)
        {
            AssertProduced(schemaText, "1", keywordLocation, null);
        }

        [Theory]
        [InlineData("""{ "required": [ "a" ] }""", "/required")]
        [InlineData("""{ "dependentRequired": { "a": [ "a" ] } }""", "/dependentRequired")]
        [InlineData("""{ "dependentSchemas": { "a": true } }""", "/dependentSchemas")]
        [InlineData("""{ "propertyNames": true }""", "/propertyNames")]
        [InlineData("""{ "maxProperties": 3 }""", "/maxProperties")]
        public void An_object_keyword_that_is_not_in_the_table_produces_no_annotation(string schemaText, string keywordLocation)
        {
            AssertProduced(schemaText, """{ "a": 1 }""", keywordLocation, null);
        }

        // How the value is built: names copied as raw text, still escaped.

        [Fact]
        public void A_property_name_in_an_annotation_keeps_its_escapes_as_written_in_the_instance()
        {
            const string Instance = """{ "\u0061": 1, "b\n": 2, "\u00e9": 3 }""";

            AssertProduced("""{ "properties": { "a": true } }""", Instance, "/properties", "[\"\\u0061\"]");
            AssertProduced("""{ "properties": { "a": true }, "additionalProperties": true }""", Instance, "/additionalProperties", "[\"b\\n\",\"\\u00e9\"]");
        }

        [Fact]
        public void Two_names_that_differ_only_in_half_of_a_surrogate_pair_stay_two_names()
        {
            const string Instance = """{ "\uD800": 1, "\uDC00": 2, "\uFFFD": 3 }""";

            AssertProduced("""{ "patternProperties": { "": true } }""", Instance, "/patternProperties", "[\"\\uD800\",\"\\uDC00\",\"\\uFFFD\"]");
            AssertProduced("""{ "unevaluatedProperties": true }""", Instance, "/unevaluatedProperties", "[\"\\uD800\",\"\\uDC00\",\"\\uFFFD\"]");
        }

        [Fact]
        public void An_annotation_does_not_depend_on_the_instance_json_document()
        {
            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Validator validator = CreateValidator("""{ "properties": { "a": true }, "contains": true, "items": true, "title": "T" }""");
                EvaluationResult objectResult;
                EvaluationResult arrayResult;
                using (JsonDocument objectDocument = JsonDocument.Parse("""{ "a": 1 }"""))
                using (JsonDocument arrayDocument = JsonDocument.Parse("[ 1, 2 ]"))
                {
                    objectResult = validator.Evaluate(SchemaUri, objectDocument.RootElement, outputFormat);
                    arrayResult = validator.Evaluate(SchemaUri, arrayDocument.RootElement, outputFormat);
                }

                // Both documents are disposed. Reading the annotations must still work.
                Assert.Equal("[\"a\"]", AnnotationText(Assert.Single(AllUnits(objectResult), unit => unit.KeywordLocation == "/properties" && unit.Annotation.HasValue)));
                Assert.Equal("[0,1]", AnnotationText(Assert.Single(AllUnits(arrayResult), unit => unit.KeywordLocation == "/contains" && unit.Annotation.HasValue)));
                Assert.Equal("true", AnnotationText(Assert.Single(AllUnits(arrayResult), unit => unit.KeywordLocation == "/items" && unit.Annotation.HasValue)));
                Assert.Equal("\"T\"", AnnotationText(Assert.Single(AllUnits(arrayResult), unit => unit.KeywordLocation == "/title" && unit.Annotation.HasValue)));
            }
        }

        // The strict form of an annotation value.

        [Fact]
        public void A_value_that_is_already_strict_json_keeps_its_tokens_and_loses_only_its_whitespace()
        {
            const string Schema = """
                {
                  "default" : {
                    "b" : [ 1 , 2.50 , 1E3 , -0 , true , false , null ] ,
                    "a" : "with  two spaces"
                  },
                  "title" :  "T"
                }
                """;

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate(Schema, "1", outputFormat);

                Assert.Equal("{\"b\":[1,2.50,1E3,-0,true,false,null],\"a\":\"with  two spaces\"}", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/default")));
                Assert.Equal("\"T\"", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/title")));
            }
        }

        [Fact]
        public void Every_string_and_property_name_keeps_its_bytes_as_written_escapes_included()
        {
            const string Schema = """{ "default": { "\u0041\"": "\u00e9\/\uD800", "é": "é" } }""";

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate(Schema, "1", outputFormat);

                Assert.Equal(
                    """{"\u0041\"":"\u00e9\/\uD800","é":"é"}""",
                    AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/default")));
            }
        }

        [Fact]
        public void A_schema_parsed_with_comments_and_trailing_commas_gives_annotation_values_in_their_strict_form()
        {
            JsonElement schema = ParseLenient("""
                {
                  // a comment before the first member
                  "title": "T", /* a comment after a member */
                  "default": { "b" : [ 1 , 2 , ] , /* inside */ "a" : /* after the colon */ "x", },
                  "examples": [ [ 3, ], { "k": [ ], }, ],
                  "x-unknown": [ /* only a comment */ ],
                }
                """);

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                Validator lenient = new();
                lenient.AddSchema(SchemaUri, schema);
                EvaluationResult result = lenient.Evaluate(SchemaUri, Parse("1"), outputFormat);

                Assert.True(result.Valid);
                Assert.Equal("\"T\"", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/title")));
                Assert.Equal("{\"b\":[1,2],\"a\":\"x\"}", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/default")));
                Assert.Equal("[[3],{\"k\":[]}]", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/examples")));
                Assert.Equal("[]", AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/x-unknown")));
                Assert.Equal("[[3],{\"k\":[]}]", result.GetExamples("")?.GetRawText());

                // Strict JSON parses with the default options, which allow no comment and no trailing comma.
                foreach (OutputUnit unit in AllUnits(result).Where(unit => unit.Annotation.HasValue))
                {
                    using JsonDocument strict = JsonDocument.Parse(AnnotationText(unit));
                }
            }
        }

        [Fact]
        public void A_value_nested_deeper_than_the_default_reader_depth_keeps_every_level()
        {
            const int Depth = 200;
            string nested = string.Concat(Enumerable.Repeat("[ ", Depth)) + "1" + string.Concat(Enumerable.Repeat(" ]", Depth));
            string expected = new string('[', Depth) + "1" + new string(']', Depth);

            foreach (OutputFormat outputFormat in CollectingFormats)
            {
                EvaluationResult result = Evaluate($$"""{ "default": {{nested}} }""", "1", outputFormat);

                Assert.Equal(expected, AnnotationText(Assert.Single(AllUnits(result), unit => unit.KeywordLocation == "/default")));
            }
        }

        [Fact]
        public void The_strict_form_is_the_value_of_the_last_of_repeated_members()
        {
            EvaluationResult result = Evaluate("""{ "default": [ 1 ], "default": [ 2 , 3 ] }""", "1", OutputFormat.Basic);

            Assert.Equal("[2,3]", AnnotationText(Assert.Single(result.Annotations)));
        }

        [Fact]
        public void Every_annotation_value_is_strict_json_with_no_whitespace_outside_strings()
        {
            const string Schema = """
                {
                  "properties": { "a" : { "default" : [ 1 , { "x" : null } ] } },
                  "contains": true,
                  "prefixItems": [ true ],
                  "x-unknown": { "y" : [ ] }
                }
                """;

            foreach (string instanceJson in new[] { """{ "a" : 1, "b" : 2 }""", "[ 1 , 2 ]" })
            {
                foreach (OutputFormat outputFormat in CollectingFormats)
                {
                    foreach (OutputUnit unit in AllUnits(Evaluate(Schema, instanceJson, outputFormat)).Where(unit => unit.Annotation.HasValue))
                    {
                        string text = AnnotationText(unit);
                        using JsonDocument reparsed = JsonDocument.Parse(text);
                        Assert.DoesNotContain(' ', text);
                        Assert.DoesNotContain('\n', text);
                    }
                }
            }
        }
    }
}
