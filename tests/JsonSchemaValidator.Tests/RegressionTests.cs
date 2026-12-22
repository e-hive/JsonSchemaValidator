using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Regression tests for how schemas are loaded, checked against their meta-schemas, resolved and evaluated. Each group
/// of tests covers a case that is easy to get wrong, and the comment above the group says the rule. The expected
/// results follow the JSON Schema Core and Validation standards for 2020-12 and the public contract of the library.
/// The order of units is not promised, so no test depends on it, and no test reads exception message text.
/// </summary>
public class RegressionTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private static readonly string[] Instances = [ "null", "1", "\"text\"", """{ "a": { "b": 1 } }""", "[ 1, 2 ]" ];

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

    private static void AssertValidForEveryInstance((string RetrievalUri, string SchemaText)[] documents, string schemaUri)
    {
        foreach (string instanceJson in Instances)
        {
            EvaluationResult result = NewValidator(documents).Evaluate(new Uri(schemaUri), Parse(instanceJson));
            Assert.True(result.Valid, "Not valid for the instance " + instanceJson);
            Assert.Empty(result.Errors);
        }
    }

    private static InvalidSchemaException AssertInvalidSchemaForEveryInstance((string RetrievalUri, string SchemaText)[] documents, string schemaUri)
    {
        InvalidSchemaException? last = null;
        foreach (string instanceJson in Instances)
        {
            Validator validator = NewValidator(documents);
            last = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(schemaUri), Parse(instanceJson)));
            Assert.NotNull(last.Errors);
            Assert.False(string.IsNullOrEmpty(last.Message));
        }

        return last!;
    }

    private static void AssertUnresolvableForEveryInstance((string RetrievalUri, string SchemaText)[] documents, string schemaUri)
    {
        foreach (string instanceJson in Instances)
        {
            Validator validator = NewValidator(documents);
            UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(schemaUri), Parse(instanceJson)));
            Assert.False(string.IsNullOrEmpty(exception.Message));
        }
    }

    // A schema that is its own meta-schema and fails it must throw the same exception on every call and
    // on every thread. The check of the schema needs the schema itself, so a failed check must not leave a half-checked
    // schema that a later call or another thread accepts.

    private const string SelfMetaSchemaUri = "https://e/s";

    private const string SelfMetaSchema = """{ "$id": "https://e/s", "$schema": "https://e/s", "type": "null" }""";

    [Fact]
    public void A_schema_that_fails_its_own_meta_schema_throws_on_the_first_second_and_third_call()
    {
        Validator validator = NewValidator((SelfMetaSchemaUri, SelfMetaSchema));

        for (int call = 1; call <= 3; call++)
        {
            Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(SelfMetaSchemaUri), Parse("null")));
        }
    }

    [Fact]
    public void A_schema_that_fails_its_own_meta_schema_throws_on_every_one_of_sixteen_threads_started_together()
    {
        const int threadCount = 16;
        const int validatorCount = 20;
        TimeSpan joinTimeLimit = TimeSpan.FromSeconds(60);

        for (int validatorNumber = 0; validatorNumber < validatorCount; validatorNumber++)
        {
            Validator validator = NewValidator((SelfMetaSchemaUri, SelfMetaSchema));
            JsonElement instance = Parse("null");
            string[] outcomes = new string[threadCount];
            using Barrier barrier = new(threadCount);
            Thread[] threads = new Thread[threadCount];

            for (int index = 0; index < threadCount; index++)
            {
                int threadIndex = index;
                threads[index] = new Thread(() =>
                {
                    // The barrier releases every thread at once, so the first calls overlap.
                    barrier.SignalAndWait();
                    try
                    {
                        EvaluationResult result = validator.Evaluate(new Uri(SelfMetaSchemaUri), instance);
                        outcomes[threadIndex] = result.Valid ? "Valid" : "NotValid";
                    }
                    catch (Exception exception)
                    {
                        outcomes[threadIndex] = exception.GetType().Name;
                    }
                })
                {
                    IsBackground = true,
                };
            }

            foreach (Thread thread in threads)
            {
                thread.Start();
            }

            foreach (Thread thread in threads)
            {
                Assert.True(thread.Join(joinTimeLimit), "A thread did not finish within the time limit.");
            }

            Assert.All(outcomes, outcome => Assert.Equal(nameof(InvalidSchemaException), outcome));
        }
    }

    // A chain of documents, each naming the next as its $schema, must not end the process.

    private static (string RetrievalUri, string SchemaText)[] MetaSchemaChain(int length)
    {
        (string, string)[] documents = new (string, string)[length];
        for (int index = 0; index < length - 1; index++)
        {
            documents[index] = ("https://e/" + index, "{ \"$schema\": \"https://e/" + (index + 1) + "\" }");
        }

        documents[length - 1] = ("https://e/" + (length - 1), "{}");
        return documents;
    }

    [Fact]
    public void A_chain_of_fifty_meta_schemas_evaluates()
    {
        Validator validator = NewValidator(MetaSchemaChain(50));

        EvaluationResult result = validator.Evaluate(new Uri("https://e/0"), Parse("null"));

        Assert.True(result.Valid);
    }

    [Fact]
    public void A_chain_of_one_hundred_thousand_meta_schemas_ends_with_a_result_or_an_exception_and_the_process_survives()
    {
        // This runs in a separate process, because a library that recursed once for each meta-schema could end the
        // process with a stack overflow. IsolatedEvaluation fails the test when the child process crashes or runs
        // past its time limit.
        IsolatedOutcome outcome = IsolatedEvaluation.Run(MetaSchemaChain(100_000), "https://e/0", "null");

        bool accepted = outcome.Kind == IsolatedOutcomeKind.Valid
            || outcome.Kind == IsolatedOutcomeKind.InvalidSchemaException
            || (outcome.Kind == IsolatedOutcomeKind.OtherException && outcome.ExceptionType == typeof(InsufficientExecutionStackException).FullName);
        Assert.True(accepted, $"The outcome was {outcome.Kind} {outcome.ExceptionType}.");
    }

    // The order of AddSchema calls must not change a result. "properties" is not in effect under the core-only
    // dialect of https://e/core, so the "$id" and "$vocabulary" inside it are plain data, although the "$id" is the
    // URI of another document. https://e/m is "{}", which uses every vocabulary, so "type" applies and null is not
    // valid.

    private static readonly Dictionary<string, (string RetrievalUri, string SchemaText)> VocabularyOrderDocuments = new()
    {
        ["core"] = ("https://e/core", """{ "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true } }"""),
        ["data"] = ("https://e/data", """
            {
              "$schema": "https://e/core",
              "properties": {
                "x": {
                  "$id": "https://e/m",
                  "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true }
                }
              }
            }
            """),
        ["m"] = ("https://e/m", "{}"),
        ["s"] = ("https://e/s", """{ "$schema": "https://e/m", "type": "string" }"""),
    };

    public static IEnumerable<object[]> EveryOrderOfTheFourDocuments()
    {
        string[] names = [ "core", "data", "m", "s" ];
        foreach (string first in names)
        {
            foreach (string second in names.Where(name => name != first))
            {
                foreach (string third in names.Where(name => name != first && name != second))
                {
                    string fourth = names.Single(name => name != first && name != second && name != third);
                    yield return [ string.Join(",", first, second, third, fourth) ];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(EveryOrderOfTheFourDocuments))]
    public void A_vocabulary_inside_a_keyword_that_is_not_in_effect_changes_no_result_in_any_order(string order)
    {
        (string, string)[] documents = order.Split(',').Select(name => VocabularyOrderDocuments[name]).ToArray();

        EvaluationResult result = NewValidator(documents).Evaluate(new Uri("https://e/s"), Parse("null"));

        Assert.False(result.Valid);
    }

    // The loop check during evaluation must not stop a $dynamicRef path whose dynamic scope changed.

    [Fact]
    public void A_reference_path_that_comes_back_with_a_different_dynamic_scope_is_valid()
    {
        // The first visit to "a" resolves "#x" to "base", which accepts, so "then" goes into "b". The second visit
        // to "a" has "b" in the dynamic scope, its anchor "x" is "not {}", so "if" fails and "then" is skipped.
        const string schemaText = """
            {
              "$ref": "a",
              "$defs": {
                "a": { "$id": "a", "if": { "$dynamicRef": "base#x" }, "then": { "$ref": "b" } },
                "base": { "$id": "base", "$dynamicAnchor": "x" },
                "b": { "$id": "b", "$ref": "a", "$defs": { "stop": { "$dynamicAnchor": "x", "not": {} } } }
              }
            }
            """;

        // This runs in a separate process because a library that missed the end of the path would recurse.
        foreach (string instanceJson in Instances)
        {
            IsolatedOutcome outcome = IsolatedEvaluation.Run([ ("https://e/s", schemaText) ], "https://e/s", instanceJson);
            Assert.Equal(IsolatedOutcomeKind.Valid, outcome.Kind);
        }
    }

    [Fact]
    public void A_true_loop_through_dynamic_ref_throws()
    {
        // The root resource and resource "a" both have the dynamic anchor "x". "a" is entered through allOf and
        // $ref, and its $dynamicRef goes back to the outermost "x", which is the root, at the same place in the
        // instance. The dynamic scope holds the same two resources on every turn, so the loop never ends.
        const string schemaText = """
            {
              "$dynamicAnchor": "x",
              "allOf": [ { "$ref": "a" } ],
              "$defs": { "a": { "$id": "a", "$dynamicAnchor": "x", "$dynamicRef": "#x" } }
            }
            """;

        IsolatedOutcome outcome = IsolatedEvaluation.Run([ ("https://e/s", schemaText) ], "https://e/s", "1");

        Assert.Equal(IsolatedOutcomeKind.InvalidSchemaException, outcome.Kind);
        Assert.Equal(0, outcome.ErrorCount);
    }

    // Each schema resource is checked against its own meta-schema (Core section 9.3.3), and the check of
    // one resource does not look into an embedded resource.

    private const string CoreOnlyMetaSchema = """{ "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true } }""";

    private const string CoreAndApplicatorMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/meta",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true
          },
          "$dynamicAnchor": "meta",
          "allOf": [
            { "$ref": "https://json-schema.org/draft/2020-12/meta/core" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/applicator" }
          ]
        }
        """;

    [Fact]
    public void An_embedded_resource_with_a_core_only_dialect_is_not_checked_against_the_outer_meta_schema()
    {
        (string, string)[] documents =
        [
            ("https://e/core", CoreOnlyMetaSchema),
            ("https://e/s", """
                {
                  "$defs": { "child": { "$id": "https://e/child", "$schema": "https://e/core", "type": 42 } },
                  "$ref": "https://e/child"
                }
                """),
        ];

        AssertValidForEveryInstance(documents, "https://e/s");
    }

    [Fact]
    public void An_embedded_resource_with_a_dialect_that_has_no_validation_vocabulary_is_not_checked_for_min_length()
    {
        (string, string)[] documents =
        [
            ("https://example.com/meta", CoreAndApplicatorMetaSchema),
            (Base, """
                {
                  "$defs": { "inner": { "$id": "inner", "$schema": "https://example.com/meta", "minLength": "not a number" } },
                  "$ref": "inner"
                }
                """),
        ];

        AssertValidForEveryInstance(documents, Base);
    }

    [Fact]
    public void An_embedded_resource_that_inherits_a_custom_meta_schema_is_checked_against_it_on_its_own()
    {
        (string, string)[] documents =
        [
            ("https://e/m", """{ "required": [ "title" ] }"""),
            ("https://e/s", """
                {
                  "$schema": "https://e/m",
                  "title": "present",
                  "$defs": { "child": { "$id": "child" } },
                  "$ref": "child"
                }
                """),
        ];

        InvalidSchemaException exception = AssertInvalidSchemaForEveryInstance(documents, "https://e/s");

        Assert.Equal(new Uri("https://e/s"), exception.RetrievalUri);
        Assert.NotEmpty(exception.Errors);
        // The instance location is the JSON Pointer from the root of the document, not from the embedded resource.
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$defs/child");
        Assert.DoesNotContain(exception.Errors, unit => unit.InstanceLocation == "");
    }

    [Fact]
    public void An_embedded_standard_resource_inside_a_core_only_document_is_checked_against_the_standard_meta_schema()
    {
        (string, string)[] documents =
        [
            ("https://e/core", CoreOnlyMetaSchema),
            ("https://e/s", """
                {
                  "$schema": "https://e/core",
                  "$defs": { "child": { "$id": "https://e/child", "$schema": "https://json-schema.org/draft/2020-12/schema", "type": 42 } },
                  "$ref": "https://e/child"
                }
                """),
        ];

        InvalidSchemaException exception = AssertInvalidSchemaForEveryInstance(documents, "https://e/s");

        Assert.Equal(new Uri("https://e/s"), exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$defs/child/type");
    }

    // "then" and "else" without "if" are never applied, so a reference inside them is not reached. Their
    // values are still checked as schemas by the meta-schema check.

    [Theory]
    [InlineData("""{ "then": { "$ref": "missing" } }""")]
    [InlineData("""{ "else": { "$ref": "missing" } }""")]
    [InlineData("""{ "then": { "$ref": "missing" }, "else": { "$dynamicRef": "#nothing" } }""")]
    // contentSchema is an annotation and is never applied (Validation section 8.5), so the same holds for it.
    [InlineData("""{ "contentSchema": { "$ref": "missing" } }""")]
    public void A_reference_in_a_subschema_that_is_never_applied_does_not_throw(string schemaText)
    {
        AssertValidForEveryInstance([ (Base, schemaText) ], Base);
    }

    [Theory]
    [InlineData("""{ "if": true, "then": { "$ref": "missing" } }""")]
    [InlineData("""{ "if": true, "else": { "$ref": "missing" } }""")]
    public void A_reference_that_names_nothing_in_then_or_else_with_if_throws(string schemaText)
    {
        AssertUnresolvableForEveryInstance([ (Base, schemaText) ], Base);
    }

    [Theory]
    [InlineData("""{ "then": { "type": 5 } }""")]
    [InlineData("""{ "else": { "type": 5 } }""")]
    public void A_broken_value_in_then_or_else_without_if_throws(string schemaText)
    {
        InvalidSchemaException exception = AssertInvalidSchemaForEveryInstance([ (Base, schemaText) ], Base);

        Assert.NotEmpty(exception.Errors);
    }

    // The library uses one idempotent URI normalisation everywhere, and reads the public Uri arguments through
    // Uri.AbsoluteUri.

    [Theory]
    [InlineData("""{ "$id": "https://%45xample.org/s", "$defs": { "x": true }, "$ref": "#/$defs/x" }""")]
    [InlineData("""{ "$id": "https://e/a/%2E/b", "$defs": { "x": true }, "$ref": "#/$defs/x" }""")]
    public void A_schema_whose_id_has_percent_encoding_can_reference_itself(string schemaText)
    {
        AssertValidForEveryInstance([ (Base, schemaText) ], Base);
    }

    [Theory]
    [InlineData(@"C:\schemas\a.json", @"C:\schemas\b.json", "file:///C:/schemas/")]
    [InlineData(@"\\server\share\a.json", @"\\server\share\b.json", "file://server/share/")]
    public void Windows_and_unc_paths_given_as_uri_work_with_a_relative_reference(string firstPath, string secondPath, string expectedPrefix)
    {
        Validator validator = new();
        validator.AddSchema(new Uri(firstPath), """{ "$ref": "b.json" }""");
        validator.AddSchema(new Uri(secondPath), """{ "type": "string" }""");

        EvaluationResult notValid = validator.Evaluate(new Uri(firstPath), Parse("1"));
        Assert.False(notValid.Valid);
        Assert.NotEmpty(notValid.Errors);
        Assert.All(notValid.Errors, unit => Assert.StartsWith(expectedPrefix, unit.AbsoluteKeywordLocation, StringComparison.Ordinal));

        Assert.True(validator.Evaluate(new Uri(firstPath), Parse("\"x\"")).Valid);
    }

    [Theory]
    [InlineData("https://e:443/s", "https://e/s")]
    [InlineData("https://e/s", "https://e:443/s")]
    public void Adding_and_evaluating_agree_on_whether_a_default_port_names_the_same_schema(string firstUri, string secondUri)
    {
        // By RFC 3986 section 6.2.3 the two URIs are equivalent, and by the simple string comparison of section 6.2.1
        // they are not. This test accepts either answer. It checks only that the two operations agree.
        Validator validator = new();
        validator.AddSchema(new Uri(firstUri), """{ "type": "string" }""");

        bool refused;
        try
        {
            validator.AddSchema(new Uri(secondUri), """{ "type": "integer" }""");
            refused = false;
        }
        catch (ArgumentException)
        {
            refused = true;
        }

        if (refused)
        {
            // One schema with two names: the second URI finds the first schema.
            Assert.True(validator.Evaluate(new Uri(secondUri), Parse("\"x\"")).Valid);
            Assert.False(validator.Evaluate(new Uri(secondUri), Parse("1")).Valid);
        }
        else
        {
            // Two schemas: each URI finds its own.
            Assert.True(validator.Evaluate(new Uri(firstUri), Parse("\"x\"")).Valid);
            Assert.False(validator.Evaluate(new Uri(firstUri), Parse("1")).Valid);
            Assert.True(validator.Evaluate(new Uri(secondUri), Parse("1")).Valid);
            Assert.False(validator.Evaluate(new Uri(secondUri), Parse("\"x\"")).Valid);
        }
    }

    private static IEnumerable<string> GeneratedIdentifiers()
    {
        // The lengths of these lists have no common factor, so the index walks through many combinations.
        string[] schemes = [ "https", "HTTPS", "Http" ];
        string[] hosts = [ "example.com", "EXAMPLE.com", "%65xample.com", "ex%41mple.COM", "[::1]", "[2001:DB8::A]", "e%2Dx.org" ];
        string[] ports = [ "", ":443", ":80", ":8080" ];
        string[] paths =
        [
            "", "/", "/a/b", "/a/./b", "/a/../b", "/a/%2E/b", "/a/%2e%2E/b", "/%61/b", "/a%2Fb",
            "/A/B", "/a/b/..", "/./a", "/../a", "/a/%7Euser/b.json", "/a/b/%2E%2E/c", "/a//b/./",
        ];
        string[] queries = [ "", "?q=1", "?Q=%41&r=/./x", "?" ];

        const int count = 400;
        for (int index = 0; index < count; index++)
        {
            yield return schemes[index % schemes.Length]
                + "://" + hosts[index % hosts.Length]
                + ports[(index / 3) % ports.Length]
                + paths[index % paths.Length]
                + queries[(index / 7) % queries.Length];
        }
    }

    [Fact]
    public void A_schema_can_always_reference_itself_whatever_the_form_of_its_id()
    {
        // A self-reference resolves "#/$defs/x" against the normalised $id and looks the result up. If the
        // normalisation were not idempotent, the second form would differ from the registered one.
        List<string> failures = [];
        foreach (string identifier in GeneratedIdentifiers())
        {
            string schemaText = "{ \"$id\": " + JsonSerializer.Serialize(identifier) + ", \"$defs\": { \"x\": true }, \"$ref\": \"#/$defs/x\" }";
            try
            {
                EvaluationResult result = NewValidator(("https://retrieval.example/document.json", schemaText))
                    .Evaluate(new Uri("https://retrieval.example/document.json"), Parse("null"));
                if (!result.Valid)
                {
                    failures.Add(identifier + " : not valid");
                }
            }
            catch (Exception exception) when (exception is UnresolvableReferenceException or InvalidSchemaException)
            {
                failures.Add(identifier + " : " + exception.GetType().Name);
            }
        }

        Assert.True(failures.Count == 0, "These identifiers failed:\n" + string.Join("\n", failures));
    }

    // Identifier and reference keywords are checked for the syntax of Core sections 8.1.1 and 8.2.1 to
    // 8.2.3.

    [Theory]
    [InlineData("""{ "$id": "bad id" }""")]
    [InlineData("""{ "$ref": "#/$defs/abc def", "$defs": { "abc def": true } }""")]
    [InlineData("""{ "$dynamicRef": "#/$defs/abc def", "$defs": { "abc def": true } }""")]
    [InlineData("""{ "$schema": "missing" }""")]
    [InlineData("""{ "$anchor": "a\n" }""")]
    [InlineData("""{ "$anchor": "foo\n" }""")]
    [InlineData("""{ "$dynamicAnchor": "foo\n" }""")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "foo\n" } } }""")]
    public void An_identifier_or_reference_with_broken_syntax_throws_invalid_schema(string schemaText)
    {
        InvalidSchemaException exception = AssertInvalidSchemaForEveryInstance([ (Base, schemaText) ], Base);

        Assert.Equal(SchemaUri, exception.RetrievalUri);
    }

    [Fact]
    public void A_json_pointer_fragment_whose_percent_encoding_is_not_utf8_does_not_resolve()
    {
        // %FF is not valid UTF-8, so it must not be decoded to U+FFFD and select the schema under that name.
        AssertUnresolvableForEveryInstance([ (Base, """{ "$defs": { "\uFFFD": true }, "$ref": "#/$defs/%FF" }""") ], Base);
    }

    // A property name that holds half of a surrogate pair must not break the lookup of another name.
    // The instance text has the escape \uD800 written out, and JsonDocument.Parse reads it.

    [Theory]
    [InlineData("""{ "required": [ "a" ] }""", """{ "a": 1, "\uD800": 2 }""", true)]
    [InlineData("""{ "required": [ "b" ] }""", """{ "a": 1, "\uD800": 2 }""", false)]
    [InlineData("""{ "dependentRequired": { "a": [ "b" ] } }""", """{ "a": 1, "b": 2, "\uD800": 3 }""", true)]
    [InlineData("""{ "dependentRequired": { "a": [ "b" ] } }""", """{ "a": 1, "\uD800": 3 }""", false)]
    [InlineData("""{ "properties": { "a": { "type": "integer" } } }""", """{ "a": 1, "\uD800": 2 }""", true)]
    [InlineData("""{ "properties": { "a": { "type": "integer" } } }""", """{ "a": "x", "\uD800": 2 }""", false)]
    [InlineData("""{ "dependentSchemas": { "a": { "required": [ "b" ] } } }""", """{ "a": 1, "b": 2, "\uD800": 3 }""", true)]
    [InlineData("""{ "dependentSchemas": { "a": { "required": [ "b" ] } } }""", """{ "a": 1, "\uD800": 3 }""", false)]
    [InlineData("""{ "enum": [ { "a": 1, "\uD800": 2 } ] }""", """{ "a": 1, "\uD800": 2 }""", true)]
    [InlineData("""{ "enum": [ { "a": 1, "\uD800": 2 } ] }""", """{ "a": 1, "\uD800": 3 }""", false)]
    [InlineData("""{ "const": { "a": 1, "\uD800": 2 } }""", """{ "\uD800": 2, "a": 1 }""", true)]
    [InlineData("""{ "const": { "a": 1, "\uD800": 2 } }""", """{ "a": 2, "\uD800": 2 }""", false)]
    [InlineData("""{ "uniqueItems": true }""", """[ { "a": 1, "\uD800": 2 }, { "a": 1, "\uD800": 3 } ]""", true)]
    [InlineData("""{ "uniqueItems": true }""", """[ { "a": 1, "\uD800": 2 }, { "\uD800": 2, "a": 1 } ]""", false)]
    // The same rule in schema documents: another name in the schema object holds half of a surrogate pair.
    [InlineData("""{ "properties": { "a": { "type": "string" }, "\uD800": true } }""", """{ "a": 1 }""", false)]
    [InlineData("""{ "properties": { "a": { "type": "string" }, "\uD800": true } }""", """{ "a": "x" }""", true)]
    [InlineData("""{ "$defs": { "\uD800": true, "a": { "type": "string" } }, "$ref": "#/$defs/a" }""", "1", false)]
    [InlineData("""{ "$defs": { "\uD800": true, "a": { "type": "string" } }, "$ref": "#/$defs/a" }""", "\"x\"", true)]
    public void Half_of_a_surrogate_pair_in_another_name_does_not_break_a_lookup(string schemaText, string instanceJson, bool expectedValid)
    {
        using JsonDocument instance = JsonDocument.Parse(instanceJson);

        EvaluationResult result = NewValidator((Base, schemaText)).Evaluate(SchemaUri, instance.RootElement);

        Assert.Equal(expectedValid, result.Valid);
    }

    // Dot-segment removal must allocate in linear, not quadratic, proportion to the path.

    [Fact]
    public void A_long_id_path_evaluates_with_less_than_twenty_megabytes_of_allocation()
    {
        // Measured: a removal whose allocation is quadratic took about 130 MB for this identifier.
        string identifier = string.Concat(Enumerable.Repeat("a/", 4000)) + "x.json";
        string schemaText = "{ \"$id\": \"" + identifier + "\", \"type\": \"string\" }";

        // A first validator with a short identifier loads anything that is shared between validators, so that the
        // measurement below counts only the work for this schema.
        Assert.True(NewValidator((Base, """{ "$id": "a/x.json", "type": "string" }""")).Evaluate(SchemaUri, Parse("\"x\"")).Valid);

        Validator validator = NewValidator((Base, schemaText));
        JsonElement instance = Parse("\"x\"");
        long before = GC.GetAllocatedBytesForCurrentThread();
        EvaluationResult result = validator.Evaluate(SchemaUri, instance);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(result.Valid);
        Assert.True(allocated < 20L * 1024 * 1024, $"The first Evaluate allocated {allocated} bytes.");
    }

    // A value that is not at a schema location becomes a schema only when a reached reference, or the
    // schemaUri argument, points at it.

    [Fact]
    public void A_reference_that_is_not_reached_does_not_turn_data_into_a_schema()
    {
        AssertValidForEveryInstance([ (Base, """{ "$defs": { "unused": { "$ref": "#/x" } }, "x": { "type": 42 } }""") ], Base);
    }

    [Fact]
    public void A_schema_uri_with_a_pointer_to_data_reads_the_data_as_a_schema()
    {
        Validator validator = NewValidator(("https://example.com/s", """{ "foo": { "type": "string" } }"""));

        Assert.False(validator.Evaluate(new Uri("https://example.com/s#/foo"), Parse("1")).Valid);
        Assert.True(validator.Evaluate(new Uri("https://example.com/s#/foo"), Parse("\"x\"")).Valid);
    }

    [Fact]
    public void An_unrelated_document_does_not_change_what_a_pointer_resolves_to()
    {
        // With or without the other document, https://e/s#/x is the boolean schema false.
        Validator alone = NewValidator(("https://e/s", """{ "x": false }"""));
        Validator withOther = NewValidator(("https://e/s", """{ "x": false }"""), ("https://e/other", """{ "$ref": "s#/x" }"""));

        Assert.False(alone.Evaluate(new Uri("https://e/s#/x"), Parse("1")).Valid);
        Assert.False(withOther.Evaluate(new Uri("https://e/s#/x"), Parse("1")).Valid);
    }

    // Two $vocabulary rules of Core section 8.1.2 for a document used as a meta-schema.

    private const string MetaSchemaWithRelativeVocabulary = """
        {
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "relative": false
          }
        }
        """;

    private const string MetaSchemaWithVocabularyInSubschema = """
        {
          "allOf": [
            { "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true } }
          ]
        }
        """;

    [Theory]
    [InlineData(MetaSchemaWithRelativeVocabulary)]
    [InlineData(MetaSchemaWithVocabularyInSubschema)]
    public void A_meta_schema_that_breaks_a_vocabulary_rule_is_refused(string metaSchemaText)
    {
        (string, string)[] documents = [ ("https://e/m", metaSchemaText), ("https://e/s", """{ "$schema": "https://e/m" }""") ];

        AssertInvalidSchemaForEveryInstance(documents, "https://e/s");
    }

    [Theory]
    [InlineData(MetaSchemaWithRelativeVocabulary)]
    [InlineData(MetaSchemaWithVocabularyInSubschema)]
    public void A_vocabulary_that_breaks_a_rule_is_ignored_in_a_schema_not_used_as_a_meta_schema(string schemaText)
    {
        // Core section 8.1.2: "$vocabulary" MUST be ignored in schema documents that are not processed as a
        // meta-schema.
        AssertValidForEveryInstance([ ("https://e/s", schemaText) ], "https://e/s");
    }

    // InvalidSchemaException.InnerException is null unless the schema text is not JSON.

    [Theory]
    [InlineData("""{ "pattern": "[" }""")]
    [InlineData("""{ "patternProperties": { "[": true } }""")]
    public void A_refused_regular_expression_throws_with_no_inner_exception(string schemaText)
    {
        InvalidSchemaException exception = AssertInvalidSchemaForEveryInstance([ (Base, schemaText) ], Base);

        Assert.Null(exception.InnerException);
        Assert.False(string.IsNullOrEmpty(exception.Message));
        Assert.Empty(exception.Errors);
    }

    // InsufficientExecutionStackException depends on the stack of the caller, so it must not be
    // cached. These run in a separate process, so that a stack overflow on a small thread cannot end the test run.

    [Fact]
    public void A_first_call_on_a_small_stack_that_throws_does_not_stop_a_later_call_on_a_large_stack()
    {
        // The first call is on a fresh validator, so it builds the index of schemas.
        string[] outcomes = SmallStackEvaluation.Run("first-call", 2000);

        Assert.Equal([ typeof(InsufficientExecutionStackException).FullName!, "Valid" ], outcomes);
    }

    [Fact]
    public void A_call_on_a_small_stack_after_the_index_was_built_does_not_stop_a_later_call_on_a_large_stack()
    {
        // A first call on a shallow schema builds the index of schemas, so that the deep call reaches the loader.
        string[] outcomes = SmallStackEvaluation.Run("after-index", 2000);

        Assert.Equal([ "Valid", typeof(InsufficientExecutionStackException).FullName!, "Valid" ], outcomes);
    }

    // Validation Appendix A says implementations SHOULD treat "definitions" like "$defs" when the default meta-schema
    // is used. For "dependencies" the appendix only says what it was replaced by. The library applies "dependencies"
    // under the dialect's own meta-schema, and DependenciesKeywordTests has the tests.

    [Fact]
    public void Definitions_is_a_schema_location_whose_id_sets_the_base_uri()
    {
        const string schemaText = """
            {
              "definitions": { "a": { "$id": "dir/d", "$ref": "v" } },
              "$defs": {
                "n": { "$id": "v", "type": "number" },
                "s": { "$id": "dir/v", "type": "string" }
              },
              "$ref": "#/definitions/a"
            }
            """;

        Assert.False(NewValidator(("https://e/s", schemaText)).Evaluate(new Uri("https://e/s"), Parse("1")).Valid);
    }
}

/// <summary>
/// Runs evaluations on threads with a small and a large stack, in a separate process with a time limit. A stack
/// overflow ends a .NET process and cannot be caught, so in the test process it would end the whole test run. The
/// child program is built once per test run, from source written to a new folder under the temporary folder. It
/// references the library assembly the tests loaded and uses only the public API. It follows the same safety rules
/// as <see cref="IsolatedEvaluation"/>: a time limit, the process tree killed on timeout, and the folder deleted when
/// the test process ends.
/// </summary>
internal static class SmallStackEvaluation
{
    private static readonly TimeSpan BuildTimeLimit = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RunTimeLimit = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan StreamTimeLimit = TimeSpan.FromSeconds(30);

    private static readonly string WorkingFolder = Path.Combine(Path.GetTempPath(), "JsonSchemaValidator.SmallStackEvaluation." + Guid.NewGuid().ToString("N"));

    private static readonly Lazy<string> ProgramAssemblyPath = new(BuildProgram, LazyThreadSafetyMode.ExecutionAndPublication);

    private const string ProgramSource = """
        using System.Globalization;
        using System.Runtime.CompilerServices;
        using System.Text.Json;
        using JsonSchemaValidator;

        // args[0] is the mode, "first-call", "after-index" or "no-stack-left". args[1] is how deep the schema is nested.
        string mode = args[0];
        int depth = int.Parse(args[1], CultureInfo.InvariantCulture);
        const int smallStack = 256 * 1024;
        const int largeStack = 64 * 1024 * 1024;

        string deepSchema = string.Concat(Enumerable.Repeat("{\"items\":", depth)) + "{}" + new string('}', depth);
        Uri deepUri = new("https://example.com/deep.json");
        Uri shallowUri = new("https://example.com/shallow.json");

        Validator validator = new();
        validator.AddSchema(deepUri, deepSchema);
        validator.AddSchema(shallowUri, "{\"type\":\"null\"}");

        using JsonDocument instanceDocument = JsonDocument.Parse("null");
        JsonElement instance = instanceDocument.RootElement;

        // Uses the stack until .NET says there is not enough left, and then evaluates.
        string EvaluateWithNoStackLeft(Uri schemaUri)
        {
            if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                string outcome = EvaluateWithNoStackLeft(schemaUri);
                return outcome;
            }

            return validator.Evaluate(schemaUri, instance).Valid ? "Valid" : "NotValid";
        }

        string EvaluateOnThread(Uri schemaUri, int stackSize)
        {
            string outcome = "";
            Thread thread = new(() =>
            {
                try
                {
                    outcome = mode == "no-stack-left" && stackSize == smallStack
                        ? EvaluateWithNoStackLeft(schemaUri)
                        : validator.Evaluate(schemaUri, instance).Valid ? "Valid" : "NotValid";
                }
                catch (Exception exception)
                {
                    outcome = exception.GetType().FullName!;
                }
            }, stackSize);
            thread.Start();
            thread.Join();
            return outcome;
        }

        List<string> outcomes = [];
        if (mode == "after-index")
        {
            outcomes.Add(EvaluateOnThread(shallowUri, largeStack));
        }

        outcomes.Add(EvaluateOnThread(deepUri, smallStack));
        outcomes.Add(EvaluateOnThread(deepUri, largeStack));
        Console.WriteLine("Outcome " + string.Join(' ', outcomes));
        """;

    static SmallStackEvaluation()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteWorkingFolder();
    }

    /// <summary>Runs the child program in the given mode and returns the outcome of each call, in call order.</summary>
    public static string[] Run(string mode, int depth)
    {
        string programAssemblyPath = ProgramAssemblyPath.Value;

        (int exitCode, string output, string errorOutput) = RunProcess(
            [ "exec", programAssemblyPath, mode, depth.ToString(System.Globalization.CultureInfo.InvariantCulture) ],
            RunTimeLimit);

        string? outcomeLine = output.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.StartsWith("Outcome ", StringComparison.Ordinal));
        if (exitCode != 0 || outcomeLine is null)
        {
            Assert.Fail($"The child process ended with exit code {exitCode} and no outcome. A crash here can be a stack overflow.\nOutput:\n{output}\nError output:\n{errorOutput}");
        }

        return outcomeLine!["Outcome ".Length..].Split(' ');
    }

    private static string BuildProgram()
    {
        Directory.CreateDirectory(WorkingFolder);
        string projectFolder = Path.Combine(WorkingFolder, "program");
        string outputFolder = Path.Combine(WorkingFolder, "output");
        Directory.CreateDirectory(projectFolder);

        string libraryPath = typeof(Validator).Assembly.Location;
        string targetFramework = TargetFrameworkMoniker();

        // Empty files here stop MSBuild from importing any Directory.Build or Directory.Packages file from a folder above.
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Build.props"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Build.targets"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Packages.props"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Program.cs"), ProgramSource);
        File.WriteAllText(Path.Combine(projectFolder, "SmallStackEvaluationProgram.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>{targetFramework}</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <UseAppHost>false</UseAppHost>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="JsonSchemaValidator">
                  <HintPath>{System.Security.SecurityElement.Escape(libraryPath)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);

        (int exitCode, string output, string errorOutput) = RunProcess(
            [ "build", Path.Combine(projectFolder, "SmallStackEvaluationProgram.csproj"), "--configuration", "Release", "--output", outputFolder, "-nodeReuse:false", "-p:UseSharedCompilation=false" ],
            BuildTimeLimit);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"The child program did not build. Exit code {exitCode}.\nOutput:\n{output}\nError output:\n{errorOutput}");
        }

        return Path.Combine(outputFolder, "SmallStackEvaluationProgram.dll");
    }

    private static string TargetFrameworkMoniker()
    {
        // The attribute holds a name such as ".NETCoreApp,Version=v10.0". The child program uses the same version.
        string frameworkName = typeof(SmallStackEvaluation).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new InvalidOperationException("The test assembly has no TargetFrameworkAttribute.");
        string version = frameworkName[(frameworkName.IndexOf("Version=v", StringComparison.Ordinal) + "Version=v".Length)..];
        return "net" + version;
    }

    private static (int ExitCode, string Output, string ErrorOutput) RunProcess(string[] arguments, TimeSpan timeLimit)
    {
        string? hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        ProcessStartInfo startInfo = new(string.IsNullOrEmpty(hostPath) ? "dotnet" : hostPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The test host can inherit MSBuild settings from the build that started it. They are removed so that the
        // child build finds its own SDK. Node reuse and the build server are off, so no process outlives the build.
        foreach (string name in startInfo.Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            startInfo.Environment.Remove(name);
        }

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("The child process did not start.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(timeLimit))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"The child process ran for more than {timeLimit.TotalSeconds} seconds and was stopped. Arguments: {string.Join(' ', arguments)}");
        }

        // A process the child started can keep the output streams open after the child ends, so the wait is limited.
        bool streamsEnded = Task.WaitAll([ outputTask, errorTask ], StreamTimeLimit);
        string output = streamsEnded ? outputTask.Result : "(the output stream did not end)";
        string errorOutput = streamsEnded ? errorTask.Result : "(the error stream did not end)";
        return (process.ExitCode, output, errorOutput);
    }

    private static void DeleteWorkingFolder()
    {
        if (!Directory.Exists(WorkingFolder))
        {
            return;
        }

        try
        {
            Directory.Delete(WorkingFolder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The folder is in the temporary folder, so a failed delete loses nothing. The failure is still reported.
            Console.Error.WriteLine($"Could not delete {WorkingFolder}: {exception.Message}");
        }
    }
}
