using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Regression tests for the time the first evaluation takes with many meta-schemas or many definitions, for one
/// meta-schema that two URIs name, and for the comparison of objects that have a name twice. The expected results
/// follow the JSON Schema Core and Validation standards for 2020-12 and the public contract of the library. No test
/// depends on the order of units or reads exception message text.
/// </summary>
public class EvaluationTimeAndDuplicateNameTests
{
    // Each timed evaluation runs on a thread of its own with a large stack, so that a deep chain cannot end the test
    // process with a stack overflow, and the wait for that thread is limited, so that a slow library cannot hang the
    // test run.
    private const int TimedThreadStackSize = 64 * 1024 * 1024;

    private static readonly TimeSpan TimedThreadJoinLimit = TimeSpan.FromSeconds(180);

    private readonly ITestOutputHelper output;

    public EvaluationTimeAndDuplicateNameTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(params (string RetrievalUri, string SchemaText)[] documents)
    {
        Validator validator = new();
        foreach ((string retrievalUri, string schemaText) in documents)
        {
            validator.AddSchema(new Uri(retrievalUri), schemaText);
        }

        return validator;
    }

    /// <summary>
    /// Builds a new validator from the documents three times, and times only the first call to Evaluate on each one.
    /// Returns the shortest of the three times. The validator is built before the clock starts.
    /// </summary>
    private static TimeSpan BestOfThreeFirstEvaluations(Func<Validator> buildValidator, Uri schemaUri, string instanceJson)
    {
        TimeSpan best = TimeSpan.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            Validator validator = buildValidator();
            JsonElement instance = Parse(instanceJson);
            TimeSpan elapsed = TimeOnLargeStack(() => validator.Evaluate(schemaUri, instance));
            if (elapsed < best)
            {
                best = elapsed;
            }
        }

        return best;
    }

    private static TimeSpan TimeOnLargeStack(Func<EvaluationResult> evaluate)
    {
        TimeSpan elapsed = TimeSpan.Zero;
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                EvaluationResult result = evaluate();
                stopwatch.Stop();
                elapsed = stopwatch.Elapsed;
                if (!result.Valid)
                {
                    failure = new InvalidOperationException("The timed evaluation was not valid.");
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, TimedThreadStackSize)
        {
            IsBackground = true,
        };

        thread.Start();
        Assert.True(thread.Join(TimedThreadJoinLimit), $"The timed evaluation ran for more than {TimedThreadJoinLimit.TotalSeconds} seconds.");
        if (failure is not null)
        {
            Assert.Fail("The timed evaluation failed: " + failure);
        }

        return elapsed;
    }

    // Building the registry must be near-linear in the number of chained meta-schemas. The first document, d0,
    // is { "$defs": { "m": { "$id": "https://e/m0" } } }, and each later d_i is
    // { "$schema": "https://e/m{i-1}", "$defs": { "m": { "$id": "https://e/m{i}" } } }.
    //
    // The bounds. Measured: a registry whose work grows faster than linear took 4.4 seconds for 1,000 documents, and
    // 0.68 seconds for 250. The 1,000 documents are about 70 KB of text, so a near-linear registry should take well
    // under a tenth of a second. The absolute bound is 1.5 seconds: more than ten times what a linear build needs on
    // a slow machine, and about a third of the time measured for that registry. Four times the documents takes four
    // times the work when the work is linear, and sixteen times when it is quadratic. The time of an empty validator
    // is taken off both sizes first, so that the fixed cost of the built-in meta-schemas does not hide the growth.
    // The ratio bound is 8: twice the linear ratio, and half the quadratic one.

    private const double ChainAbsoluteBoundSeconds = 1.5;

    private const double ChainRatioBound = 8.0;

    private static (string RetrievalUri, string SchemaText)[] MetaSchemaChainOfEmbeddedResources(int length)
    {
        (string, string)[] documents = new (string, string)[length];
        documents[0] = ("https://e/d0", """{ "$defs": { "m": { "$id": "https://e/m0" } } }""");
        for (int index = 1; index < length; index++)
        {
            string text = "{ \"$schema\": \"https://e/m" + (index - 1).ToString(CultureInfo.InvariantCulture)
                + "\", \"$defs\": { \"m\": { \"$id\": \"https://e/m" + index.ToString(CultureInfo.InvariantCulture) + "\" } } }";
            documents[index] = ("https://e/d" + index.ToString(CultureInfo.InvariantCulture), text);
        }

        return documents;
    }

    [Fact]
    public void The_first_evaluate_with_a_chain_of_meta_schemas_grows_near_linearly()
    {
        Uri firstDocument = new("https://e/d0");

        // A warm-up on a separate validator, so that the times below do not include loading and compiling code.
        Assert.True(NewValidator(MetaSchemaChainOfEmbeddedResources(20)).Evaluate(firstDocument, Parse("null")).Valid);

        TimeSpan empty = BestOfThreeFirstEvaluations(() => NewValidator(MetaSchemaChainOfEmbeddedResources(1)), firstDocument, "null");
        TimeSpan small = BestOfThreeFirstEvaluations(() => NewValidator(MetaSchemaChainOfEmbeddedResources(250)), firstDocument, "null");
        TimeSpan large = BestOfThreeFirstEvaluations(() => NewValidator(MetaSchemaChainOfEmbeddedResources(1000)), firstDocument, "null");

        double ratio = Ratio(small - empty, large - empty);
        output.WriteLine($"Chain of meta-schemas: 1 document {empty.TotalMilliseconds:F1} ms, 250 documents {small.TotalMilliseconds:F1} ms, 1,000 documents {large.TotalMilliseconds:F1} ms, ratio after the fixed cost {ratio:F2}.");

        Assert.True(large.TotalSeconds < ChainAbsoluteBoundSeconds, $"The first Evaluate with 1,000 documents took {large.TotalMilliseconds:F0} ms.");
        Assert.True(ratio < ChainRatioBound, $"1,000 documents took {ratio:F2} times as long as 250 documents, after the fixed cost.");
    }

    [Fact]
    public void The_result_with_a_chain_of_meta_schemas_does_not_depend_on_the_order_of_adding()
    {
        // The last document is evaluated, so the whole chain is reached through $schema. Each meta-schema in the
        // chain has no $vocabulary, so it uses every vocabulary of 2020-12, and "type" applies at the end of the
        // chain.
        (string RetrievalUri, string SchemaText)[] chain = MetaSchemaChainOfEmbeddedResources(30);
        chain[^1] = (chain[^1].RetrievalUri, chain[^1].SchemaText.Replace("{ \"$schema\"", "{ \"type\": \"string\", \"$schema\"", StringComparison.Ordinal));
        Uri last = new(chain[^1].RetrievalUri);

        Validator forwards = NewValidator(chain);
        Validator backwards = NewValidator(chain.Reverse().ToArray());

        Assert.True(forwards.Evaluate(last, Parse("\"x\"")).Valid);
        Assert.True(backwards.Evaluate(last, Parse("\"x\"")).Valid);
        Assert.False(NewValidator(chain).Evaluate(last, Parse("1")).Valid);
        Assert.False(NewValidator(chain.Reverse().ToArray()).Evaluate(last, Parse("1")).Valid);
    }

    // One meta-schema named by two URIs must give one answer. https://e/inner and https://e/m#/$defs/inner name the
    // same schema resource, so its vocabularies decide in both cases. The library refuses a $schema that names a value
    // that is not the root of a schema resource, so that case is not among these tests.

    private const string InnerIsCoreOnly = """
        {
          "$defs": {
            "inner": {
              "$id": "https://e/inner",
              "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true }
            }
          }
        }
        """;

    private const string OuterIsCoreOnly = """
        {
          "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true },
          "$defs": {
            "inner": { "$id": "https://e/inner" }
          }
        }
        """;

    [Theory]
    [InlineData("https://e/inner")]
    [InlineData("https://e/m#/$defs/inner")]
    public void A_core_only_inner_resource_turns_type_off_under_either_spelling_of_the_meta_schema_uri(string metaSchemaUri)
    {
        // "type" is in the Validation vocabulary, which the inner resource does not list, so "type" is not a keyword.
        Validator validator = NewValidator(("https://e/m", InnerIsCoreOnly), ("https://e/s", "{ \"$schema\": \"" + metaSchemaUri + "\", \"type\": \"string\" }"));

        EvaluationResult result = validator.Evaluate(new Uri("https://e/s"), Parse("1"));

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("https://e/inner")]
    [InlineData("https://e/m#/$defs/inner")]
    public void An_inner_resource_with_no_vocabulary_keeps_type_on_under_either_spelling_of_the_meta_schema_uri_when_the_outer_is_core_only(string metaSchemaUri)
    {
        // The inner resource has no $vocabulary, so it uses every vocabulary of its dialect, whatever the outer
        // resource lists. "type" applies, and 1 is not a string.
        Validator validator = NewValidator(("https://e/m", OuterIsCoreOnly), ("https://e/s", "{ \"$schema\": \"" + metaSchemaUri + "\", \"type\": \"string\" }"));

        EvaluationResult result = validator.Evaluate(new Uri("https://e/s"), Parse("1"));

        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == "/type" && unit.InstanceLocation == "");
    }

    [Fact]
    public void Both_spellings_of_a_meta_schema_uri_give_the_same_answer_for_a_string_in_both_documents()
    {
        // A control: a string is valid whether "type" applies or not.
        foreach (string metaSchemaDocument in new[] { InnerIsCoreOnly, OuterIsCoreOnly })
        {
            foreach (string metaSchemaUri in new[] { "https://e/inner", "https://e/m#/$defs/inner" })
            {
                Validator validator = NewValidator(("https://e/m", metaSchemaDocument), ("https://e/s", "{ \"$schema\": \"" + metaSchemaUri + "\", \"type\": \"string\" }"));
                Assert.True(validator.Evaluate(new Uri("https://e/s"), Parse("\"x\"")).Valid);
            }
        }
    }

    // One document with many $defs entries that each have an $id must be checked in near-linear time.
    //
    // The bounds. Measured: a check whose work grows faster than linear took 2.8 seconds for 40,000 entries, and 8.8
    // seconds for 80,000. The 40,000 entries are about 1.4 MB of text. The absolute bound is 2 seconds for 40,000
    // entries: a linear check of 1.4 MB, which parses and walks each entry a few times, should take a few hundred
    // milliseconds at most on a slow machine. The ratio bound for four times the entries is 8, as for the chain of
    // meta-schemas, after the time of an empty validator is taken off both sizes.

    private const double DefinitionsAbsoluteBoundSeconds = 2.0;

    private const double DefinitionsRatioBound = 8.0;

    private static string DocumentWithIdentifiedDefinitions(int count)
    {
        StringBuilder text = new("{ \"$defs\": {");
        for (int index = 0; index < count; index++)
        {
            if (index > 0)
            {
                text.Append(',');
            }

            string number = index.ToString(CultureInfo.InvariantCulture);
            text.Append("\"d").Append(number).Append("\": { \"$id\": \"https://e/r").Append(number).Append("\" }");
        }

        text.Append("} }");
        return text.ToString();
    }

    [Fact]
    public void The_first_evaluate_of_a_document_with_many_identified_definitions_grows_near_linearly()
    {
        Uri schemaUri = new("https://e/s");

        // A warm-up on a separate validator, so that the times below do not include loading and compiling code.
        Assert.True(NewValidator(("https://e/s", DocumentWithIdentifiedDefinitions(100))).Evaluate(schemaUri, Parse("null")).Valid);

        string emptyText = DocumentWithIdentifiedDefinitions(0);
        string smallText = DocumentWithIdentifiedDefinitions(10_000);
        string largeText = DocumentWithIdentifiedDefinitions(40_000);

        TimeSpan empty = BestOfThreeFirstEvaluations(() => NewValidator(("https://e/s", emptyText)), schemaUri, "null");
        TimeSpan small = BestOfThreeFirstEvaluations(() => NewValidator(("https://e/s", smallText)), schemaUri, "null");
        TimeSpan large = BestOfThreeFirstEvaluations(() => NewValidator(("https://e/s", largeText)), schemaUri, "null");

        double ratio = Ratio(small - empty, large - empty);
        output.WriteLine($"Definitions with an $id: 0 entries {empty.TotalMilliseconds:F1} ms, 10,000 entries {small.TotalMilliseconds:F1} ms, 40,000 entries {large.TotalMilliseconds:F1} ms, ratio after the fixed cost {ratio:F2}.");

        Assert.True(large.TotalSeconds < DefinitionsAbsoluteBoundSeconds, $"The first Evaluate with 40,000 entries took {large.TotalMilliseconds:F0} ms.");
        Assert.True(ratio < DefinitionsRatioBound, $"40,000 entries took {ratio:F2} times as long as 10,000 entries, after the fixed cost.");
    }

    private static double Ratio(TimeSpan smaller, TimeSpan larger)
    {
        // A size whose time is below the resolution that matters is counted as one millisecond, so that the ratio is
        // never a division by zero or by a negative number.
        double smallerMilliseconds = Math.Max(smaller.TotalMilliseconds, 1.0);
        double largerMilliseconds = Math.Max(larger.TotalMilliseconds, 1.0);
        return largerMilliseconds / smallerMilliseconds;
    }

    // When a name appears twice in an object, the last value of the name wins, as
    // System.Text.Json lookup does, in both directions of a comparison. An object text with a duplicated name equals
    // the object its last values make, and nothing else.

    [Fact]
    public void Const_with_two_names_is_not_valid_for_an_instance_that_has_one_name_twice()
    {
        Validator validator = NewValidator(("https://e/s", """{ "const": { "a": 2, "b": 3 } }"""));

        EvaluationResult result = validator.Evaluate(new Uri("https://e/s"), Parse("""{ "a": 2, "a": 2 }"""));

        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == "/const" && unit.InstanceLocation == "");
    }

    // Each row is two object texts and whether they are equal by the last-value rule.
    public static TheoryData<string, string, bool> DuplicateNameRows => new()
    {
        { """{ "a": 2, "a": 2 }""", """{ "a": 2, "b": 3 }""", false },
        { """{ "a": 2, "a": 3 }""", """{ "a": 2, "b": 3 }""", false },
        { """{ "a": 1, "a": 2 }""", """{ "a": 2 }""", true },
        { """{ "a": 1, "a": 2 }""", """{ "a": 1 }""", false },
        { """{ "a": 2, "a": 1 }""", """{ "a": 1 }""", true },
        { """{ "a": 1, "a": 1 }""", """{ "a": 1 }""", true },
        { """{ "a": 1, "b": 2, "a": 3 }""", """{ "b": 2, "a": 3 }""", true },
        { """{ "a": 1, "b": 2, "a": 3 }""", """{ "a": 1, "b": 2 }""", false },
        { """{ "a": 1, "a": 2 }""", """{ "a": 2, "a": 1 }""", false },
        { """{ "a": 1, "a": 2 }""", """{ "a": 3, "a": 2 }""", true },
        { """{ "a": { "x": 1, "x": 2 } }""", """{ "a": { "x": 2 } }""", true },
        { """{ "a": { "x": 1, "x": 2 } }""", """{ "a": { "x": 1 } }""", false },
    };

    [Theory]
    [MemberData(nameof(DuplicateNameRows))]
    public void Const_gives_the_last_value_answer_in_both_directions(string first, string second, bool equal)
    {
        Assert.Equal(equal, NewValidator(("https://e/s", "{ \"const\": " + first + " }")).Evaluate(new Uri("https://e/s"), Parse(second)).Valid);
        Assert.Equal(equal, NewValidator(("https://e/s", "{ \"const\": " + second + " }")).Evaluate(new Uri("https://e/s"), Parse(first)).Valid);
    }

    [Theory]
    [MemberData(nameof(DuplicateNameRows))]
    public void Enum_gives_the_last_value_answer_in_both_directions(string first, string second, bool equal)
    {
        Assert.Equal(equal, NewValidator(("https://e/s", "{ \"enum\": [ " + first + " ] }")).Evaluate(new Uri("https://e/s"), Parse(second)).Valid);
        Assert.Equal(equal, NewValidator(("https://e/s", "{ \"enum\": [ " + second + " ] }")).Evaluate(new Uri("https://e/s"), Parse(first)).Valid);
    }

    [Theory]
    [MemberData(nameof(DuplicateNameRows))]
    public void Unique_items_gives_the_last_value_answer_in_both_orders(string first, string second, bool equal)
    {
        // Two items that are equal make the array not valid against "uniqueItems": true.
        Validator validator = NewValidator(("https://e/s", """{ "uniqueItems": true }"""));

        Assert.Equal(!equal, validator.Evaluate(new Uri("https://e/s"), Parse("[ " + first + ", " + second + " ]")).Valid);
        Assert.Equal(!equal, validator.Evaluate(new Uri("https://e/s"), Parse("[ " + second + ", " + first + " ]")).Valid);
    }
}
