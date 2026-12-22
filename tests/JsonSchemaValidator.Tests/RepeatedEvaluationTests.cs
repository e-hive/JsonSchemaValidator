using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// A validator that is called more than once gives on every call what the first call gave: the same result, or the same exception.
/// Two spellings of one URI name one schema, a schema that throws does so for
/// every instance, and any number of threads may call <c>Evaluate</c> after the first call. A validator keeps the schemas of
/// at most 1,024 schema URIs, so these tests also use more URIs than that.
/// </summary>
public class RepeatedEvaluationTests
{
    private const string SchemaText = """
        {
          "title": "T",
          "type": "object",
          "properties": { "a": { "type": "integer" }, "b": { "items": { "minimum": 2 } } },
          "required": [ "a" ]
        }
        """;

    private const string ValidInstance = """{ "a": 1, "b": [ 2, 3 ] }""";

    private const string NotValidInstance = """{ "a": "x", "b": [ 2, 1 ] }""";

    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    // The two-argument call is null.
    private static readonly OutputFormat?[] Calls = [null, OutputFormat.Flag, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator CreateValidator(string schemaText)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        return validator;
    }

    private static EvaluationResult Evaluate(Validator validator, Uri schemaUri, JsonElement instance, OutputFormat? call)
    {
        return call is null ? validator.Evaluate(schemaUri, instance) : validator.Evaluate(schemaUri, instance, call.Value);
    }

    /// <summary>Every public member of a result and of the units in it, as one text, so that two results can be compared whole.</summary>
    private static string Describe(EvaluationResult result)
    {
        return JsonSerializer.Serialize(result);
    }

    [Theory]
    [InlineData(ValidInstance, true)]
    [InlineData(NotValidInstance, false)]
    public void The_second_and_the_third_call_give_the_result_of_the_first(string instanceJson, bool expected)
    {
        JsonElement instance = Parse(instanceJson);
        foreach (OutputFormat? call in Calls)
        {
            Validator validator = CreateValidator(SchemaText);

            EvaluationResult first = Evaluate(validator, SchemaUri, instance, call);

            Assert.Equal(expected, first.Valid);
            Assert.Equal(Describe(first), Describe(Evaluate(validator, SchemaUri, instance, call)));
            Assert.Equal(Describe(first), Describe(Evaluate(validator, SchemaUri, instance, call)));
        }
    }

    [Fact]
    public void A_call_gives_the_same_result_after_calls_with_other_formats_and_other_instances()
    {
        Validator used = CreateValidator(SchemaText);
        for (int round = 0; round < 3; round++)
        {
            foreach (OutputFormat? call in Calls)
            {
                foreach (string instanceJson in new[] { ValidInstance, NotValidInstance })
                {
                    JsonElement instance = Parse(instanceJson);
                    EvaluationResult fromNewValidator = Evaluate(CreateValidator(SchemaText), SchemaUri, instance, call);

                    Assert.Equal(Describe(fromNewValidator), Describe(Evaluate(used, SchemaUri, instance, call)));
                }
            }
        }
    }

    [Theory]
    [InlineData("https://example.com/~schemas/a.json", "https://example.com/~schemas/a.json#")]
    [InlineData("https://example.com/~schemas/a.json", "https://EXAMPLE.COM/~schemas/a.json")]
    [InlineData("https://example.com/~schemas/a.json", "https://example.com/%7Eschemas/a.json")]
    [InlineData("https://example.com/~schemas/a.json", "https://example.com/%7eschemas/a.json")]
    public void Two_texts_of_one_uri_give_the_same_result_in_either_order(string oneText, string otherText)
    {
        JsonElement instance = Parse(NotValidInstance);
        foreach ((string firstText, string secondText) in new[] { (oneText, otherText), (otherText, oneText) })
        {
            foreach (OutputFormat? call in Calls)
            {
                Validator validator = new();
                validator.AddSchema(new Uri(oneText), SchemaText);

                EvaluationResult first = Evaluate(validator, new Uri(firstText), instance, call);
                EvaluationResult second = Evaluate(validator, new Uri(secondText), instance, call);

                Assert.False(first.Valid);
                Assert.Equal(Describe(first), Describe(second));
                Assert.Equal(Describe(first), Describe(Evaluate(validator, new Uri(firstText), instance, call)));
            }
        }
    }

    [Fact]
    public void Two_fragments_of_one_document_name_two_schemas_on_every_call()
    {
        Validator validator = CreateValidator("""{ "$defs": { "text": { "type": "string" }, "number": { "type": "number" } } }""");
        for (int round = 0; round < 3; round++)
        {
            Assert.True(validator.Evaluate(new Uri(SchemaUri, "#/$defs/text"), Parse("\"x\"")).Valid);
            Assert.False(validator.Evaluate(new Uri(SchemaUri, "#/$defs/number"), Parse("\"x\"")).Valid);
            Assert.True(validator.Evaluate(SchemaUri, Parse("\"x\"")).Valid);
        }
    }

    [Fact]
    public void A_schema_uri_that_names_nothing_throws_on_every_call()
    {
        Validator validator = CreateValidator(SchemaText);
        Uri unknown = new("https://example.com/unknown.json");
        foreach (OutputFormat? call in Calls)
        {
            for (int round = 0; round < 3; round++)
            {
                UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(() => Evaluate(validator, unknown, Parse("1"), call));

                Assert.Equal("https://example.com/unknown.json", exception.Reference);

                // A call that passes between two that throw changes nothing.
                Assert.True(Evaluate(validator, SchemaUri, Parse(ValidInstance), call).Valid);
            }
        }
    }

    [Fact]
    public void A_broken_schema_throws_on_every_call()
    {
        Validator validator = CreateValidator("""{ "type": 5 }""");
        validator.AddSchema(new Uri("https://example.com/good.json"), SchemaText);
        foreach (OutputFormat? call in Calls)
        {
            string? firstMessage = null;
            for (int round = 0; round < 3; round++)
            {
                InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(validator, SchemaUri, Parse("1"), call));

                Assert.Equal(SchemaUri, exception.RetrievalUri);
                Assert.NotEmpty(exception.Errors);
                firstMessage ??= exception.Message;
                Assert.Equal(firstMessage, exception.Message);
                Assert.True(Evaluate(validator, new Uri("https://example.com/good.json"), Parse(ValidInstance), call).Valid);
            }
        }
    }

    [Fact]
    public void No_schema_can_be_added_after_the_first_call_or_after_a_later_one()
    {
        Validator validator = CreateValidator(SchemaText);
        for (int round = 0; round < 3; round++)
        {
            validator.Evaluate(SchemaUri, Parse(ValidInstance));

            Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/late.json"), "true"));
        }
    }

    [Fact]
    public void More_than_1024_schema_uris_on_one_validator_all_give_their_own_result()
    {
        const int UriCount = 1100;
        string members = string.Join(",", Enumerable.Range(0, UriCount).Select(number => string.Create(CultureInfo.InvariantCulture, $"\"d{number}\": {{ \"const\": {number} }}")));
        Validator validator = CreateValidator($$"""{ "$defs": { {{members}} } }""");

        // The second round calls the schemas from before the limit and from after it again.
        for (int round = 0; round < 2; round++)
        {
            for (int number = 0; number < UriCount; number++)
            {
                Uri schemaUri = new(SchemaUri, string.Create(CultureInfo.InvariantCulture, $"#/$defs/d{number}"));

                Assert.True(validator.Evaluate(schemaUri, Parse(number.ToString(CultureInfo.InvariantCulture))).Valid);
                EvaluationResult notValid = validator.Evaluate(schemaUri, Parse((number + 1).ToString(CultureInfo.InvariantCulture)));
                OutputUnit unit = Assert.Single(notValid.Errors);
                Assert.Equal(schemaUri.AbsoluteUri + "/const", unit.AbsoluteKeywordLocation);
            }
        }

        // A URI that throws still throws when no more schemas are kept.
        Uri unknown = new(SchemaUri, "#/$defs/unknown");
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(unknown, Parse("1")));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(unknown, Parse("1")));
    }

    [Fact]
    public void Threads_that_call_a_new_validator_at_once_all_get_the_right_result()
    {
        const int ThreadCount = 4;
        JsonElement validInstance = Parse(ValidInstance);
        JsonElement notValidInstance = Parse(NotValidInstance);
        string[] expected = Calls
            .SelectMany(call => new[] { validInstance, notValidInstance }.Select(instance => Describe(Evaluate(CreateValidator(SchemaText), SchemaUri, instance, call))))
            .ToArray();

        for (int round = 0; round < 25; round++)
        {
            Validator validator = CreateValidator(SchemaText);
            string[][] actual = new string[ThreadCount][];
            Exception?[] exceptions = new Exception?[ThreadCount];
            using Barrier start = new(ThreadCount);
            Thread[] threads = Enumerable.Range(0, ThreadCount).Select(index => new Thread(() =>
            {
                try
                {
                    start.SignalAndWait();
                    actual[index] = Calls
                        .SelectMany(call => new[] { validInstance, notValidInstance }.Select(instance => Describe(Evaluate(validator, SchemaUri, instance, call))))
                        .ToArray();
                }
                catch (Exception exception)
                {
                    // An exception on a thread of its own would end the test process. The assertion below reports it.
                    exceptions[index] = exception;
                }
            })).ToArray();

            foreach (Thread thread in threads)
            {
                thread.Start();
            }

            foreach (Thread thread in threads)
            {
                thread.Join();
            }

            Assert.All(exceptions, Assert.Null);
            Assert.All(actual, results => Assert.Equal(expected, results));
        }
    }
}
