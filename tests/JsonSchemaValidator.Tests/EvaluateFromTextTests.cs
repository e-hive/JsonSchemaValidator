using System.Text;
using System.Text.Json;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The forms of Evaluate that take the instance as JSON text, as UTF-8 bytes or as a stream. Each gives what
/// <see cref="Validator.Evaluate(Uri, JsonElement)"/> or <see cref="Validator.Evaluate(Uri, JsonElement, OutputFormat)"/> gives for
/// the same JSON, so most tests here compare the two. An instance that is not JSON gives <see cref="JsonException"/>.
/// The tests on the official test data are not official tests, so they carry no <c>OfficialTests</c> trait.
/// </summary>
public class EvaluateFromTextTests
{
    private const string Text = "text";

    private const string Bytes = "bytes";

    private const string StreamForm = "stream";

    private const string AsyncStream = "async stream";

    private const OutputFormat NotAFormat = (OutputFormat)5;

    // Longer than any of these tests needs. A test that waits this long has failed.
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private static readonly Uri OtherUri = new("https://example.com/other.json");

    private static readonly Uri RelativeUri = new("schema.json", UriKind.Relative);

    // null stands for the forms without an output format.
    private static readonly OutputFormat?[] OutputFormats = [null, OutputFormat.Flag, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    private readonly ITestOutputHelper output;

    public EvaluateFromTextTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    public static TheoryData<string> Forms => new() { Text, Bytes, StreamForm, AsyncStream };

    public static TheoryData<string> StreamForms => new() { StreamForm, AsyncStream };

    private static readonly (Dialect Dialect, string Schema, string Instance)[] Pairs =
    [
        (Dialect.Draft202012, "true", "null"),
        (Dialect.Draft202012, "false", """{ "a": 1 }"""),
        (Dialect.Draft202012, """{ "title": "Name", "type": "string", "examples": [ "Ada", "Bo" ] }""", "\"Ada\""),
        (Dialect.Draft202012, """{ "title": "Name", "type": "string", "examples": [ "Ada", "Bo" ] }""", " 12 "),
        (Dialect.Draft202012, """{ "properties": { "a": { "default": 5, "examples": [ 1, [ 2 ] ] } }, "patternProperties": { "^b": { "readOnly": true } }, "additionalProperties": { "title": "rest" } }""", """{ "a": 1, "b1": 2, "c\u0064": [], "e/f": {} }"""),
        (Dialect.Draft202012, """{ "properties": { "a": { "type": "string", "minLength": 3 } }, "required": [ "a", "z" ], "unevaluatedProperties": false }""", """{ "a": 1, "b": 2, "c": 3 }"""),
        (Dialect.Draft202012, """{ "prefixItems": [ { "title": "first" } ], "contains": { "type": "integer" }, "unevaluatedItems": { "description": "other" } }""", """[ "x", 1, "y", 2 ]"""),
        (Dialect.Draft202012, """{ "anyOf": [ { "type": "integer", "title": "whole" }, { "type": "string", "title": "text" } ], "not": { "const": 7 } }""", "7"),
        (Dialect.Draft202012, """{ "$ref": "#/$defs/node", "$defs": { "node": { "properties": { "next": { "$ref": "#/$defs/node" }, "value": { "type": "number" } }, "required": [ "value" ] } } }""", """{ "value": 1, "next": { "value": "x", "next": {} } }"""),
        (Dialect.Draft201909, """{ "items": [ { "title": "first" } ], "additionalItems": { "title": "rest" }, "x-note": { "k": [ 1 ] } }""", "[ 1, 2, 3 ]"),
        (Dialect.Draft201909, """{ "properties": { "a": true }, "unevaluatedProperties": false }""", """{ "a": 1, "b": 2 }"""),
        (Dialect.Draft07, """{ "if": { "type": "integer" }, "then": { "minimum": 10, "title": "large" }, "else": { "title": "other" } }""", "\"x\""),
        (Dialect.Draft07, """{ "if": { "type": "integer" }, "then": { "minimum": 10, "title": "large" }, "else": { "title": "other" } }""", "3"),
        (Dialect.Draft06, """{ "propertyNames": { "maxLength": 1 }, "examples": [ {} ] }""", """{ "a": 1 }"""),
        (Dialect.Draft06, """{ "propertyNames": { "maxLength": 1 }, "examples": [ {} ] }""", """{ "ab": 1, "cd": 2 }"""),
        (Dialect.Draft04, """{ "minimum": 5, "exclusiveMinimum": true, "title": "above five" }""", "6"),
        (Dialect.Draft04, """{ "minimum": 5, "exclusiveMinimum": true, "title": "above five" }""", "5"),
        (Dialect.Draft03, """{ "properties": { "a": { "required": true, "type": "string", "title": "A" } } }""", """{ "a": "x" }"""),
        (Dialect.Draft03, """{ "properties": { "a": { "required": true, "disallow": [ "string" ] } }, "divisibleBy": 2 }""", """{ "a": "x" }"""),
    ];

    /// <summary>Each pair of a schema and an instance, with each form.</summary>
    public static TheoryData<string, Dialect, string, string> PairsInEachForm()
    {
        TheoryData<string, Dialect, string, string> data = new();
        foreach (string form in new[] { Text, Bytes, StreamForm, AsyncStream })
        {
            foreach ((Dialect dialect, string schema, string instance) in Pairs)
            {
                data.Add(form, dialect, schema, instance);
            }
        }

        return data;
    }

    public static TheoryData<Dialect> Dialects => new()
    {
        Dialect.Draft202012, Dialect.Draft201909, Dialect.Draft07, Dialect.Draft06, Dialect.Draft04, Dialect.Draft03,
    };

    /// <summary>Text that is not JSON, with each form.</summary>
    public static TheoryData<string, string> TextThatIsNotJson()
    {
        string[] texts =
        [
            "",
            " \n",
            "nope",
            "{",
            "{ \"a\": 1",
            "{ 'a': 1 }",
            "// comment\n1",
            "{ \"a\": 1 /* comment */ }",
            "[ 1, 2, ]",
            "{ \"a\": 1, }",
            "1 2",
            "{} {}",
            "01",
            "NaN",
        ];

        TheoryData<string, string> data = new();
        foreach (string form in new[] { Text, Bytes, StreamForm, AsyncStream })
        {
            foreach (string text in texts)
            {
                data.Add(form, text);
            }
        }

        return data;
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = int.MaxValue });
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(string schemaText, Dialect dialect = Dialect.Draft202012)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = dialect });
        validator.AddSchema(SchemaUri, schemaText);
        return validator;
    }

    /// <summary>Calls one of the eight overloads: the one of the form, without an output format when that is null.</summary>
    private static Task<EvaluationResult> EvaluateIn(string form, Validator validator, Uri schemaUri, string instanceText, OutputFormat? outputFormat)
    {
        return EvaluateIn(form, validator, schemaUri, instanceText, Encoding.UTF8.GetBytes(instanceText), outputFormat);
    }

    private static async Task<EvaluationResult> EvaluateIn(string form, Validator validator, Uri schemaUri, string? instanceText, byte[]? instanceUtf8, OutputFormat? outputFormat)
    {
        Stream? stream = instanceUtf8 is null ? null : new MemoryStream(instanceUtf8);
        return (form, outputFormat) switch
        {
            (Text, null) => validator.Evaluate(schemaUri, instanceText!),
            (Text, OutputFormat format) => validator.Evaluate(schemaUri, instanceText!, format),
            (Bytes, null) => validator.Evaluate(schemaUri, new ReadOnlyMemory<byte>(instanceUtf8)),
            (Bytes, OutputFormat format) => validator.Evaluate(schemaUri, new ReadOnlyMemory<byte>(instanceUtf8), format),
            (StreamForm, null) => validator.Evaluate(schemaUri, stream!),
            (StreamForm, OutputFormat format) => validator.Evaluate(schemaUri, stream!, format),
            (AsyncStream, null) => await validator.EvaluateAsync(schemaUri, stream!),
            (AsyncStream, OutputFormat format) => await validator.EvaluateAsync(schemaUri, stream!, format),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "The tests have no such form."),
        };
    }

    private static Task<EvaluationResult> EvaluateStream(string form, Validator validator, Stream stream, CancellationToken cancellationToken = default)
    {
        return form == AsyncStream ? validator.EvaluateAsync(SchemaUri, stream, cancellationToken) : Task.FromResult(validator.Evaluate(SchemaUri, stream));
    }

    private static EvaluationResult EvaluateElement(Validator validator, Uri schemaUri, JsonElement instance, OutputFormat? outputFormat)
    {
        return outputFormat is OutputFormat format ? validator.Evaluate(schemaUri, instance, format) : validator.Evaluate(schemaUri, instance);
    }

    /// <summary>
    /// Everything a program can read from a result, as text, with the units in their order: the members of the result, every unit
    /// at every depth, and what GetExamples gives at every place a unit names. Two equal texts mean two equal results.
    /// </summary>
    private static string Describe(EvaluationResult result)
    {
        StringBuilder text = new();
        text.Append($"{result.OutputFormat}, valid {result.Valid}, annotations collected {result.AnnotationsCollected}\n");
        SortedSet<string> instanceLocations = new(StringComparer.Ordinal) { "" };
        Append("errors", result.Errors, 1);
        Append("annotations", result.Annotations, 1);
        foreach (string instanceLocation in instanceLocations)
        {
            text.Append($"examples at '{instanceLocation}': {result.GetExamples(instanceLocation)?.GetRawText() ?? "none"}\n");
        }

        return text.ToString();

        void Append(string list, IReadOnlyList<OutputUnit> units, int depth)
        {
            foreach (OutputUnit unit in units)
            {
                instanceLocations.Add(unit.InstanceLocation);
                text.Append(' ', depth).Append($"{list}: {unit.Valid} | {unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error} | {unit.Annotation?.GetRawText() ?? "none"}\n");
                Append("errors", unit.Errors, depth + 1);
                Append("annotations", unit.Annotations, depth + 1);
            }
        }
    }

    /// <summary>The validator still takes a schema, so no call has counted as the first call to Evaluate.</summary>
    private static void AssertSchemasCanStillBeAdded(Validator validator)
    {
        validator.AddSchema(OtherUri, """{ "type": "string" }""");
        Assert.True(validator.Evaluate(OtherUri, Parse("\"x\"")).Valid);
    }

    private static void AssertSchemasCanNoLongerBeAdded(Validator validator)
    {
        Assert.Throws<InvalidOperationException>(() => validator.AddSchema(OtherUri, "{}"));
    }

    // The same result as the JsonElement form.

    [Theory]
    [MemberData(nameof(PairsInEachForm))]
    public async Task Each_form_gives_the_result_of_the_JsonElement_form_in_every_output_format(string form, Dialect dialect, string schemaText, string instanceText)
    {
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            string expected = Describe(EvaluateElement(NewValidator(schemaText, dialect), SchemaUri, Parse(instanceText), outputFormat));

            EvaluationResult result = await EvaluateIn(form, NewValidator(schemaText, dialect), SchemaUri, instanceText, outputFormat);

            Assert.Equal(expected, Describe(result));
        }
    }

    [Fact]
    public void The_pairs_have_valid_and_not_valid_instances_and_annotations_in_every_dialect()
    {
        foreach (IGrouping<Dialect, (Dialect Dialect, string Schema, string Instance)> pairs in Pairs.GroupBy(pair => pair.Dialect))
        {
            EvaluationResult[] results = pairs.Select(pair => NewValidator(pair.Schema, pair.Dialect).Evaluate(SchemaUri, Parse(pair.Instance), OutputFormat.Basic)).ToArray();

            Assert.Contains(results, result => result.Valid && result.Annotations.Count > 0);
            Assert.Contains(results, result => !result.Valid && result.Errors.Count > 0);
        }

        Assert.Equal(6, Pairs.Select(pair => pair.Dialect).Distinct().Count());
    }

    /// <summary>
    /// Every instance of every official validation test, required and optional. Each goes through each form without an output
    /// format and with Verbose, which holds every unit and every annotation, and through one form with each other output format.
    /// </summary>
    [Theory]
    [MemberData(nameof(Dialects))]
    public async Task Each_form_gives_the_result_of_the_JsonElement_form_on_every_official_validation_test_instance(Dialect dialect)
    {
        string[] forms = [Text, Bytes, StreamForm, AsyncStream];
        int instances = 0;
        foreach (string folder in new[] { OfficialTestSuite.RequiredFolder, OfficialTestSuite.OptionalFolder })
        {
            foreach (string file in OfficialTestSuite.GetFiles(folder))
            {
                foreach ((int testCaseIndex, JsonElement testCase) in OfficialTestSuite.GetTestCases(folder, file, OfficialTestSuite.VersionOf(dialect)))
                {
                    Validator validator = OfficialTestRunner.CreateValidator(testCase, dialect);
                    foreach (JsonElement test in testCase.GetProperty("tests").EnumerateArray())
                    {
                        JsonElement instance = test.GetProperty("data");
                        foreach (OutputFormat? outputFormat in OutputFormats)
                        {
                            string expected = Describe(EvaluateElement(validator, OfficialTestRunner.TestCaseSchemaRetrievalUri, instance, outputFormat));
                            string[] formsToCompare = outputFormat is null or OutputFormat.Verbose ? forms : [forms[instances % forms.Length]];
                            foreach (string form in formsToCompare)
                            {
                                string actual = Describe(await EvaluateIn(form, validator, OfficialTestRunner.TestCaseSchemaRetrievalUri, instance.GetRawText(), outputFormat));
                                Assert.True(expected == actual, $"{folder}/{file}, test case {testCaseIndex}, {test.GetProperty("description")}, {form}, {outputFormat}:\n{expected}\n{actual}");
                            }
                        }

                        instances++;
                    }
                }
            }
        }

        output.WriteLine($"{dialect}: {instances} instances.");
        Assert.True(instances > 1000, $"Only {instances} instances were compared.");
    }

    [Theory]
    [InlineData("""{ "type": 5 }""")]
    [InlineData("""{ "$ref": "#" }""")]
    [InlineData("""{ "$ref": "missing.json" }""")]
    [InlineData("""{ "pattern": "(" }""")]
    public async Task Each_form_throws_the_exception_of_the_JsonElement_form_for_a_schema(string schemaText)
    {
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            Exception expected = Assert.ThrowsAny<Exception>(() => EvaluateElement(NewValidator(schemaText), SchemaUri, Parse("1"), outputFormat));
            Assert.True(expected is InvalidSchemaException or UnresolvableReferenceException, expected.ToString());
            foreach (string form in new[] { Text, Bytes, StreamForm, AsyncStream })
            {
                Validator validator = NewValidator(schemaText);

                Exception actual = await Assert.ThrowsAsync(expected.GetType(), () => EvaluateIn(form, validator, SchemaUri, "1", outputFormat));

                Assert.Equal(expected.Message, actual.Message);
                AssertSchemasCanNoLongerBeAdded(validator);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_schema_uri_that_names_no_schema_gives_UnresolvableReferenceException(string form)
    {
        UnresolvableReferenceException exception = await Assert.ThrowsAsync<UnresolvableReferenceException>(() => EvaluateIn(form, NewValidator("{}"), OtherUri, "1", null));

        Assert.Equal(OtherUri.AbsoluteUri, exception.Reference);
        Assert.Null(exception.AbsoluteKeywordLocation);
    }

    // The result after the call.

    /// <summary>
    /// The annotations of patternProperties, additionalProperties and unevaluatedProperties hold names from the instance, and that
    /// of contains holds its indexes. A <see cref="JsonElement"/> of a disposed <see cref="JsonDocument"/> throws when it is read, so
    /// a value in the result that belonged to the document of the call could not be read here.
    /// </summary>
    [Theory]
    [MemberData(nameof(Forms))]
    public async Task The_result_does_not_depend_on_the_JsonDocument_or_the_bytes_of_the_call(string form)
    {
        const string schemaText = """
            {
              "examples": [ { "k": [ 1, 2 ] }, "x" ],
              "default": { "d": "value" },
              "patternProperties": { "^a": { "contains": { "type": "integer" }, "examples": [ [ 3 ] ] } },
              "additionalProperties": { "title": "rest" },
              "x-unknown": [ "kept" ]
            }
            """;
        const string failingSchemaText = """{ "additionalProperties": { "type": "integer" }, "maxProperties": 1 }""";
        const string instanceText = """{ "array": [ "s", 1, 2 ], "caf\u00e9 \ud83d\ude00": "a long value from the instance", "other": {} }""";

        JsonElement disposedElement;
        using (JsonDocument document = JsonDocument.Parse(Encoding.UTF8.GetBytes(instanceText)))
        {
            disposedElement = document.RootElement;
        }

        Assert.Throws<ObjectDisposedException>(() => disposedElement.GetRawText());

        foreach (string schema in new[] { schemaText, failingSchemaText })
        {
            foreach (OutputFormat? outputFormat in OutputFormats)
            {
                string expected = Describe(EvaluateElement(NewValidator(schema), SchemaUri, Parse(instanceText), outputFormat));
                byte[] instanceUtf8 = Encoding.UTF8.GetBytes(instanceText);
                EvaluationResult result = await EvaluateIn(form, NewValidator(schema), SchemaUri, instanceText, instanceUtf8, outputFormat);

                // The caller's bytes change after the call, other documents use the pooled arrays again, and the garbage is collected.
                Array.Fill(instanceUtf8, (byte)'#');
                for (int index = 0; index < 50; index++)
                {
                    using JsonDocument other = JsonDocument.Parse("[" + string.Join(",", Enumerable.Repeat("\"##########\"", 20)) + "]");
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                Assert.Equal(expected, Describe(result));
            }
        }

        EvaluationResult collected = await EvaluateIn(form, NewValidator(schemaText), SchemaUri, instanceText, OutputFormat.Basic);
        Assert.Equal("""[{"k":[1,2]},"x"]""", collected.GetExamples("")!.Value.GetRawText());
        Assert.Equal("[[3]]", collected.GetExamples("/array")!.Value.GetRawText());
        Assert.Contains(collected.Annotations, unit => unit.KeywordLocation == "/additionalProperties" && unit.Annotation!.Value.EnumerateArray().Any(name => name.GetString() == "café 😀"));
    }

    // Text that is not JSON.

    [Theory]
    [MemberData(nameof(TextThatIsNotJson))]
    public async Task Text_that_is_not_json_gives_JsonException_and_schemas_can_still_be_added(string form, string instanceText)
    {
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            Validator validator = NewValidator("{}");

            // JsonDocument throws a type of its own that inherits JsonException.
            await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateIn(form, validator, SchemaUri, instanceText, outputFormat));

            AssertSchemasCanStillBeAdded(validator);
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task The_JsonException_is_the_one_JsonDocument_throws(string form)
    {
        const string instanceText = "{ \"a\": 1,\n  nope }";
        JsonException expected = Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(instanceText));

        JsonException actual = await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateIn(form, NewValidator("{}"), SchemaUri, instanceText, null));

        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal((1L, 2L), (actual.LineNumber, actual.BytePositionInLine));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Text_that_is_not_json_is_refused_before_any_schema_is_loaded(string form)
    {
        // Loading the schema would throw InvalidSchemaException, and looking up the other URI UnresolvableReferenceException.
        Validator validator = NewValidator("""{ "type": 5 }""");

        await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateIn(form, validator, SchemaUri, "nope", null));
        await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateIn(form, validator, OtherUri, "nope", null));

        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public void Empty_bytes_give_JsonException()
    {
        Validator validator = NewValidator("{}");

        Assert.ThrowsAny<JsonException>(() => validator.Evaluate(SchemaUri, ReadOnlyMemory<byte>.Empty));
        Assert.ThrowsAny<JsonException>(() => validator.Evaluate(SchemaUri, default(ReadOnlyMemory<byte>), OutputFormat.Basic));

        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public void Text_with_half_of_a_surrogate_pair_gives_ArgumentException_and_schemas_can_still_be_added()
    {
        Validator validator = NewValidator("{}");
        string instanceText = "\"" + '\uD800' + "\"";

        Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, instanceText));
        Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, instanceText, OutputFormat.Basic));

        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task A_call_with_an_instance_that_is_json_is_the_first_call_to_Evaluate(string form)
    {
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            Validator validator = NewValidator("false");

            Assert.False((await EvaluateIn(form, validator, SchemaUri, "1", outputFormat)).Valid);

            AssertSchemasCanNoLongerBeAdded(validator);
        }
    }

    // Arguments.

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Arguments_are_checked_in_order_and_schemas_can_still_be_added(string form)
    {
        string instanceParameter = form == Text ? "instanceText" : "instanceUtf8";
        Validator validator = NewValidator("{}");
        string relativeMessage = Assert.Throws<ArgumentException>(() => validator.Evaluate(RelativeUri, Parse("1"))).Message;
        string formatMessage = Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(SchemaUri, Parse("1"), NotAFormat)).Message;

        foreach (OutputFormat? outputFormat in new OutputFormat?[] { null, OutputFormat.Basic, NotAFormat })
        {
            Assert.Equal("schemaUri", (await Assert.ThrowsAsync<ArgumentNullException>(() => EvaluateIn(form, validator, null!, null, null, outputFormat))).ParamName);

            ArgumentException relative = await Assert.ThrowsAsync<ArgumentException>(() => EvaluateIn(form, validator, RelativeUri, null, null, outputFormat));
            Assert.Equal(relativeMessage, relative.Message);

            // Bytes cannot be null.
            if (form != Bytes)
            {
                Assert.Equal(instanceParameter, (await Assert.ThrowsAsync<ArgumentNullException>(() => EvaluateIn(form, validator, SchemaUri, null, null, outputFormat))).ParamName);
            }
        }

        // The format is checked before the instance is parsed.
        foreach (OutputFormat outputFormat in new[] { default, NotAFormat, (OutputFormat)(-1) })
        {
            Assert.Equal("outputFormat", (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => EvaluateIn(form, validator, SchemaUri, "nope", outputFormat))).ParamName);
        }

        Assert.Equal(formatMessage, (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => EvaluateIn(form, validator, SchemaUri, "1", NotAFormat))).Message);

        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public void EvaluateAsync_throws_for_its_arguments_from_the_call_and_not_from_the_task()
    {
        Validator validator = NewValidator("{}");
        using MemoryStream stream = new("1"u8.ToArray());

        Assert.Throws<ArgumentNullException>(() => { _ = validator.EvaluateAsync(null!, stream); });
        Assert.Throws<ArgumentException>(() => { _ = validator.EvaluateAsync(RelativeUri, stream, OutputFormat.Basic); });
        Assert.Throws<ArgumentNullException>(() => { _ = validator.EvaluateAsync(SchemaUri, null!); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = validator.EvaluateAsync(SchemaUri, stream, NotAFormat); });

        Assert.Equal(0, stream.Position);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public void A_call_with_default_or_new_as_the_instance_chooses_the_JsonElement_form()
    {
        Validator validator = NewValidator("{}");
        ArgumentException expected = Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default(JsonElement)));
        Assert.Equal("instance", expected.ParamName);

        ArgumentException[] actual =
        [
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default)),
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default, OutputFormat.Basic)),
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, new())),
            Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, new(), OutputFormat.Basic)),
        ];

        Assert.All(actual, exception => Assert.Equal((expected.ParamName, expected.Message), (exception.ParamName, exception.Message)));
        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public void A_byte_array_chooses_the_form_for_bytes()
    {
        byte[] instanceUtf8 = "\"x\""u8.ToArray();
        Validator validator = NewValidator("""{ "type": "string" }""");

        Assert.True(validator.Evaluate(SchemaUri, instanceUtf8).Valid);
        Assert.True(validator.Evaluate(SchemaUri, instanceUtf8, OutputFormat.Flag).Valid);
    }

    [Fact]
    public void The_form_for_bytes_reads_only_the_part_of_the_array_it_is_given()
    {
        byte[] buffer = "##[ 1, 2 ]##"u8.ToArray();

        Assert.True(NewValidator("""{ "type": "array" }""").Evaluate(SchemaUri, buffer.AsMemory(2, buffer.Length - 4)).Valid);
    }

    // What the instance holds.

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task An_instance_nested_200_levels_deep_is_accepted(string form)
    {
        const int levels = 200;
        string instanceText = new string('[', levels) + new string(']', levels);
        const string schemaText = """{ "type": "array", "items": { "$ref": "#" } }""";
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            EvaluationResult result = await EvaluateIn(form, NewValidator(schemaText), SchemaUri, instanceText, outputFormat);

            Assert.True(result.Valid);
            Assert.Equal(Describe(EvaluateElement(NewValidator(schemaText), SchemaUri, Parse(instanceText), outputFormat)), Describe(result));
        }
    }

    [Theory]
    [MemberData(nameof(StreamForms))]
    public async Task A_byte_order_mark_at_the_start_of_a_stream_is_skipped(string form)
    {
        byte[] instanceUtf8 = [0xEF, 0xBB, 0xBF, .. "\"x\""u8];

        Assert.True((await EvaluateIn(form, NewValidator("""{ "const": "x" }"""), SchemaUri, null, instanceUtf8, null)).Valid);
        Assert.True((await EvaluateIn(form, NewValidator("""{ "const": "x" }"""), SchemaUri, null, instanceUtf8, OutputFormat.Verbose)).Valid);
        Assert.True((await EvaluateIn(form, NewValidator("""{ "const": "x" }"""), SchemaUri, null, instanceUtf8[3..], null)).Valid);
    }

    [Theory]
    [MemberData(nameof(StreamForms))]
    public async Task A_stream_with_only_a_byte_order_mark_gives_JsonException(string form)
    {
        await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateIn(form, NewValidator("{}"), SchemaUri, null, [0xEF, 0xBB, 0xBF], null));
    }

    [Fact]
    public void Bytes_and_text_that_start_with_a_byte_order_mark_give_JsonException()
    {
        Validator validator = NewValidator("""{ "const": "x" }""");
        byte[] instanceUtf8 = [0xEF, 0xBB, 0xBF, .. "\"x\""u8];

        Assert.ThrowsAny<JsonException>(() => validator.Evaluate(SchemaUri, instanceUtf8));
        Assert.ThrowsAny<JsonException>(() => validator.Evaluate(SchemaUri, "\uFEFF\"x\""));

        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Characters_outside_the_Basic_Multilingual_Plane_are_read_as_one_character(string form)
    {
        const string schemaText = """{ "maxLength": 1, "const": "\ud83d\ude00" }""";

        Assert.True((await EvaluateIn(form, NewValidator(schemaText), SchemaUri, "\"😀\"", null)).Valid);
        Assert.True((await EvaluateIn(form, NewValidator(schemaText), SchemaUri, "\"\\ud83d\\ude00\"", null)).Valid);

        OutputUnit unit = Assert.Single((await EvaluateIn(form, NewValidator("""{ "additionalProperties": false }"""), SchemaUri, "{ \"😀\": 1 }", null)).Errors, error => error.InstanceLocation.Length > 0);
        Assert.Equal("/😀", unit.InstanceLocation);
    }

    [Theory]
    [InlineData("""{ "type": "integer", "minimum": 1e399 }""", "1e400")]
    [InlineData("""{ "type": "integer", "maximum": 1e399 }""", "1e400")]
    [InlineData("""{ "exclusiveMinimum": 0, "maximum": 1e-399 }""", "1E-400")]
    [InlineData("""{ "const": 100 }""", "1.00e+2")]
    [InlineData("""{ "properties": { "a": { "type": "string" } }, "maxProperties": 1 }""", """{ "a": 1, "a": "x" }""")]
    [InlineData("""{ "properties": { "a": { "type": "string" } }, "maxProperties": 1 }""", """{ "a": "x", "a": 1 }""")]
    [InlineData("""{ "additionalProperties": { "title": "t" } }""", """{ "a": 1, "\u0061": 2, "b": 3 }""")]
    public async Task Large_exponents_and_duplicate_member_names_give_the_result_of_the_JsonElement_form(string schemaText, string instanceText)
    {
        foreach (OutputFormat? outputFormat in OutputFormats)
        {
            string expected = Describe(EvaluateElement(NewValidator(schemaText), SchemaUri, Parse(instanceText), outputFormat));
            foreach (string form in new[] { Text, Bytes, StreamForm, AsyncStream })
            {
                Assert.Equal(expected, Describe(await EvaluateIn(form, NewValidator(schemaText), SchemaUri, instanceText, outputFormat)));
            }
        }
    }

    // Streams.

    [Theory]
    [MemberData(nameof(StreamForms))]
    public async Task A_stream_is_read_from_its_position_to_its_end_without_a_seek_and_is_left_open(string form)
    {
        foreach (bool canSeek in new[] { true, false })
        {
            using WatchedStream stream = new("not JSON [ 1, 2, 3 ] "u8.ToArray(), canSeek, synchronous: form == StreamForm);
            for (int index = 0; index < "not JSON ".Length; index++)
            {
                stream.SkipByte();
            }

            EvaluationResult result = await EvaluateStream(form, NewValidator("""{ "type": "array", "minItems": 3, "maxItems": 3 }"""), stream);

            Assert.True(result.Valid);
            Assert.True(stream.IsAtEnd);
            Assert.False(stream.IsDisposed);
        }
    }

    [Theory]
    [MemberData(nameof(StreamForms))]
    public async Task A_stream_that_does_not_hold_json_is_left_open(string form)
    {
        using WatchedStream stream = new("{ nope"u8.ToArray(), canSeek: true, synchronous: form == StreamForm);
        Validator validator = NewValidator("{}");

        await Assert.ThrowsAnyAsync<JsonException>(() => EvaluateStream(form, validator, stream));

        Assert.False(stream.IsDisposed);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [MemberData(nameof(StreamForms))]
    public async Task An_exception_from_the_stream_comes_out_unchanged_and_schemas_can_still_be_added(string form)
    {
        IOException thrown = new("The disk is gone.");
        using WatchedStream stream = new("[ 1, 2 ]"u8.ToArray(), canSeek: false, synchronous: form == StreamForm) { ThrowAfterFirstByte = thrown };
        Validator validator = NewValidator("{}");

        Assert.Same(thrown, await Assert.ThrowsAsync<IOException>(() => EvaluateStream(form, validator, stream)));

        Assert.False(stream.IsDisposed);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_token_cancelled_before_the_call_gives_OperationCanceledException_and_nothing_is_read(bool streamIgnoresToken)
    {
        using WatchedStream stream = new("1"u8.ToArray(), canSeek: true, synchronous: false) { IgnoreToken = streamIgnoresToken };
        Validator validator = NewValidator("{}");
        CancellationToken cancelled = new(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => validator.EvaluateAsync(SchemaUri, stream, cancelled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => validator.EvaluateAsync(SchemaUri, stream, OutputFormat.Basic, cancelled));

        Assert.Equal(0, stream.Position);
        Assert.False(stream.IsDisposed);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OutputFormat.Basic)]
    public async Task A_token_cancelled_during_a_slow_read_gives_OperationCanceledException(OutputFormat? outputFormat)
    {
        using WatchedStream stream = new("[ 1, 2 ]"u8.ToArray(), canSeek: false, synchronous: false) { WaitAfterFirstByte = true };
        using CancellationTokenSource cancellation = new();
        Validator validator = NewValidator("{}");

        Task<EvaluationResult> evaluation = outputFormat is OutputFormat format
            ? validator.EvaluateAsync(SchemaUri, stream, format, cancellation.Token)
            : validator.EvaluateAsync(SchemaUri, stream, cancellation.Token);
        await stream.Waiting.WaitAsync(LongestWait);
        Assert.False(evaluation.IsCompleted);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => evaluation.WaitAsync(LongestWait));
        Assert.True(evaluation.IsCanceled);
        Assert.False(stream.IsDisposed);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(OutputFormat.Basic)]
    public async Task A_token_cancelled_during_the_read_of_a_stream_that_ignores_it_gives_OperationCanceledException(OutputFormat? outputFormat)
    {
        using WatchedStream stream = new("[ 1, 2 ]"u8.ToArray(), canSeek: false, synchronous: false) { WaitAfterFirstByte = true, IgnoreToken = true };
        using CancellationTokenSource cancellation = new();
        Validator validator = NewValidator("{}");

        Task<EvaluationResult> evaluation = outputFormat is OutputFormat format
            ? validator.EvaluateAsync(SchemaUri, stream, format, cancellation.Token)
            : validator.EvaluateAsync(SchemaUri, stream, cancellation.Token);
        await stream.Waiting.WaitAsync(LongestWait);
        cancellation.Cancel();

        // The stream goes on to its end, because it does not look at the token.
        stream.Continue();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => evaluation.WaitAsync(LongestWait));
        Assert.True(stream.IsAtEnd);
        Assert.False(stream.IsDisposed);
        AssertSchemasCanStillBeAdded(validator);
    }

    [Fact]
    public async Task Schemas_can_be_added_while_EvaluateAsync_reads()
    {
        using WatchedStream stream = new("\"x\""u8.ToArray(), canSeek: false, synchronous: false) { WaitAfterFirstByte = true };
        Validator validator = NewValidator("""{ "$ref": "other.json" }""");

        Task<EvaluationResult> evaluation = validator.EvaluateAsync(SchemaUri, stream);
        await stream.Waiting.WaitAsync(LongestWait);
        validator.AddSchema(OtherUri, """{ "type": "string" }""");
        stream.Continue();

        Assert.True((await evaluation.WaitAsync(LongestWait)).Valid);
        Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/third.json"), "{}"));
    }

    // Threads.

    [Fact]
    public async Task Many_threads_that_call_every_form_on_one_validator_at_once_get_the_same_results()
    {
        const int threadCount = 12;
        const int rounds = 25;
        const string schemaText = """{ "properties": { "a": { "type": "string", "title": "A" } }, "additionalProperties": { "examples": [ 1 ] } }""";
        string[] forms = [Text, Bytes, StreamForm, AsyncStream];
        string[] instances = ["""{ "a": "x", "b": [ 1 ] }""", """{ "a": 1, "c": {} }""", "[]"];
        Dictionary<(string, OutputFormat), string> expected = [];
        foreach (string instance in instances)
        {
            foreach (OutputFormat outputFormat in Enum.GetValues<OutputFormat>())
            {
                expected[(instance, outputFormat)] = Describe(NewValidator(schemaText).Evaluate(SchemaUri, Parse(instance), outputFormat));
            }
        }

        // The first call on the validator is one of these too.
        Validator validator = NewValidator(schemaText);
        using Barrier start = new(threadCount);
        Task<int>[] threads = Enumerable.Range(0, threadCount).Select(thread => Task.Factory.StartNew(
            () =>
            {
                Assert.True(start.SignalAndWait(LongestWait));
                int compared = 0;
                for (int round = 0; round < rounds; round++)
                {
                    foreach (((string instance, OutputFormat outputFormat), string description) in expected)
                    {
                        string form = forms[(thread + compared) % forms.Length];
                        Assert.Equal(description, Describe(EvaluateIn(form, validator, SchemaUri, instance, outputFormat).GetAwaiter().GetResult()));
                        compared++;
                    }
                }

                return compared;
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();

        int[] counts = await Task.WhenAll(threads);

        Assert.All(counts, count => Assert.Equal(rounds * expected.Count, count));
    }

    /// <summary>
    /// A stream that gives one byte for each read and refuses what a form must not do: a seek, a new position, a read of the wrong
    /// kind for the form, and any read after it is disposed. When it cannot seek, its length and position are refused too.
    /// </summary>
    private sealed class WatchedStream(byte[] content, bool canSeek, bool synchronous) : Stream
    {
        private readonly TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int position;

        public bool IsDisposed { get; private set; }

        public bool IsAtEnd { get; private set; }

        public Exception? ThrowAfterFirstByte { get; init; }

        public bool IgnoreToken { get; init; }

        /// <summary>Whether the read after the first byte waits until <see cref="Continue"/> is called or the token is cancelled.</summary>
        public bool WaitAfterFirstByte { get; init; }

        /// <summary>Completes when a read waits.</summary>
        public Task Waiting => waiting.Task;

        public override bool CanRead => true;

        public override bool CanSeek => canSeek;

        public override bool CanWrite => false;

        public override long Length => canSeek ? content.Length : throw new NotSupportedException("This stream has no length.");

        public override long Position
        {
            get => canSeek ? position : throw new NotSupportedException("This stream has no position.");
            set => throw new InvalidOperationException("The position was set.");
        }

        public void Continue() => released.SetResult();

        public void SkipByte() => position++;

        public override long Seek(long offset, SeekOrigin origin) => throw new InvalidOperationException("The stream was seeked.");

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            Assert.True(synchronous, "The asynchronous form blocked a thread with a synchronous read.");
            return ReadByteInto(buffer);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Assert.False(synchronous, "The synchronous form started an asynchronous read.");
            if (!IgnoreToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (WaitAfterFirstByte && position == 1)
            {
                waiting.TrySetResult();
                await (IgnoreToken ? released.Task : released.Task.WaitAsync(cancellationToken));
            }

            await Task.Yield();
            return ReadByteInto(buffer.Span);
        }

        private int ReadByteInto(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            if (ThrowAfterFirstByte is not null && position == 1)
            {
                throw ThrowAfterFirstByte;
            }

            if (position == content.Length)
            {
                IsAtEnd = true;
                return 0;
            }

            if (buffer.IsEmpty)
            {
                return 0;
            }

            buffer[0] = content[position++];
            return 1;
        }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
