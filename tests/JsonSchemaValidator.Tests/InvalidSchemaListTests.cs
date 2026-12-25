using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <see cref="Validator.GetInvalidSchemas"/>: every added schema the library refuses, with the reason. Each entry stands for an
/// <see cref="InvalidSchemaException"/> that <see cref="Validator.Evaluate(Uri, JsonElement)"/> throws while it loads the schemas, so
/// most tests here compare the two. A listing changes no result and adds nothing to the validator.
/// </summary>
public class InvalidSchemaListTests
{
    private const string A = "https://example.com/a.json";

    private const string B = "https://example.com/b.json";

    private const string C = "https://example.com/c.json";

    private const string Missing = "https://example.com/missing.json";

    private const string Meta = "https://example.com/meta";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft07 = "http://json-schema.org/draft-07/schema#";

    private const string Draft06 = "http://json-schema.org/draft-06/schema#";

    private const string Draft04 = "http://json-schema.org/draft-04/schema#";

    private const string Draft03 = "http://json-schema.org/draft-03/schema#";

    /// <summary>A meta-schema that lists vocabularies and allows every value, so that only the compiler is left to refuse one.</summary>
    private const string OpenMetaSchema = $$"""
        {
          "$schema": "{{Draft202012}}",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true,
            "https://json-schema.org/draft/2020-12/vocab/validation": true,
            "https://json-schema.org/draft/2020-12/vocab/format-annotation": true
          }
        }
        """;

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(params (string RetrievalUri, string SchemaText)[] documents)
    {
        return NewValidator(new ValidatorOptions(), documents);
    }

    private static Validator NewValidator(ValidatorOptions options, params (string RetrievalUri, string SchemaText)[] documents)
    {
        Validator validator = new(options);
        foreach ((string retrievalUri, string schemaText) in documents)
        {
            validator.AddSchema(new Uri(retrievalUri), schemaText);
        }

        return validator;
    }

    /// <summary>Three values as one text, so that two equal texts mean the same document, message and errors.</summary>
    private static string Describe(Uri retrievalUri, string message, IReadOnlyList<OutputUnit> errors)
    {
        return $"{retrievalUri.AbsoluteUri}\n{message}"
            + string.Concat(errors.Select(unit => $"\n{unit.Valid} | {unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error}"));
    }

    /// <summary>The list as texts, in the order it was given.</summary>
    private static string[] List(Validator validator)
    {
        return validator.GetInvalidSchemas().Select(entry => Describe(entry.RetrievalUri, entry.Message, entry.Errors)).ToArray();
    }

    /// <summary>The retrieval URI of each entry, in the order of the list.</summary>
    private static string[] ListUris(Validator validator)
    {
        return validator.GetInvalidSchemas().Select(entry => entry.RetrievalUri.AbsoluteUri).ToArray();
    }

    /// <summary>The exception Evaluate throws for a broken schema, or null when it throws none.</summary>
    private static InvalidSchemaException? ThrownFor(Validator validator, string schemaUri)
    {
        try
        {
            validator.Evaluate(new Uri(schemaUri), Parse("1"));
            return null;
        }
        catch (InvalidSchemaException exception)
        {
            return exception;
        }
        catch (UnresolvableReferenceException)
        {
            return null;
        }
    }

    /// <summary>What Evaluate gives, as text, so that two equal texts mean two equal results.</summary>
    private static string Evaluate(Validator validator, string schemaUri, string instanceJson = "1")
    {
        try
        {
            EvaluationResult result = validator.Evaluate(new Uri(schemaUri), Parse(instanceJson));
            return $"{result.Valid}" + string.Concat(result.Errors.Select(unit => $"\n{unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error}"));
        }
        catch (InvalidSchemaException exception)
        {
            return Describe(exception.RetrievalUri, exception.Message, exception.Errors);
        }
        catch (UnresolvableReferenceException exception)
        {
            return $"{exception.AbsoluteKeywordLocation} | {exception.Message}";
        }
    }

    /// <summary>
    /// What the list should be, by Evaluate alone: each exception for a broken schema that Evaluate throws with one of the URIs while it loads the
    /// schemas, on a new validator for each, once, in the order the list promises.
    /// </summary>
    private static string[] ExpectedByEvaluate(Func<Validator> newValidator, IEnumerable<string> schemaUris)
    {
        return schemaUris
            .Select(uri => ThrownFor(newValidator(), uri))
            .OfType<InvalidSchemaException>()
            .Where(exception => !IsFromEvaluation(exception))
            .DistinctBy(exception => (exception.RetrievalUri.AbsoluteUri, exception.Message))
            .OrderBy(exception => exception.RetrievalUri.AbsoluteUri, StringComparer.Ordinal)
            .ThenBy(exception => exception.Message, StringComparer.Ordinal)
            .Select(exception => Describe(exception.RetrievalUri, exception.Message, exception.Errors))
            .ToArray();
    }

    /// <summary>
    /// Whether the exception is for a loop of references found during the evaluation of the instance, which the list does not cover. Its
    /// message names the place in the instance, and that of a loop found while the schemas are loaded does not.
    /// </summary>
    private static bool IsFromEvaluation(InvalidSchemaException exception)
    {
        return exception.Message.Contains(" at the instance location '", StringComparison.Ordinal);
    }

    // What is listed.

    [Fact]
    public void With_no_schema_added_the_list_is_empty()
    {
        IReadOnlyList<InvalidSchema> list = new Validator().GetInvalidSchemas();

        Assert.NotNull(list);
        Assert.Empty(list);
    }

    [Fact]
    public void With_nothing_broken_the_list_is_empty()
    {
        Validator validator = NewValidator(
            (A, """{ "$ref": "b.json", "properties": { "x": { "$ref": "#/$defs/x" } }, "$defs": { "x": { "pattern": "^a" } } }"""),
            (B, $$"""{ "$schema": "{{Draft07}}", "definitions": { "n": { "$id": "#name", "type": "string" } } }"""),
            (C, "false"));

        IReadOnlyList<InvalidSchema> list = validator.GetInvalidSchemas();

        Assert.NotNull(list);
        Assert.Empty(list);
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void A_schema_that_is_not_valid_against_its_meta_schema_is_listed_with_what_evaluate_throws()
    {
        Validator validator = NewValidator((A, """{ "properties": { "age": { "type": "int", "minLength": -1 } } }"""));

        InvalidSchema entry = Assert.Single(validator.GetInvalidSchemas());

        Assert.Equal(new Uri(A), entry.RetrievalUri);
        Assert.NotEmpty(entry.Errors);
        Assert.Contains(entry.Errors, unit => unit.InstanceLocation == "/properties/age/minLength");
        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(A), Parse("1")));
        Assert.Equal(exception.RetrievalUri, entry.RetrievalUri);
        Assert.Equal(exception.Message, entry.Message);
        Assert.Equal(exception.Errors.Count, entry.Errors.Count);
        Assert.Equal(Describe(exception.RetrievalUri, exception.Message, exception.Errors), Describe(entry.RetrievalUri, entry.Message, entry.Errors));
    }

    [Fact]
    public void Every_broken_document_is_listed_in_ordinal_order_whatever_the_order_the_schemas_are_added_in()
    {
        (string, string)[] documents =
        [
            ("https://example.com/b", """{ "pattern": "(" }"""),
            ("https://example.com/B", """{ "type": 42 }"""),
            ("https://example.com/a", """{ "$ref": "not a uri" }"""),
            ("https://example.com/c", """{ "type": "string" }"""),
            ("https://example.com/a%20b", """{ "$id": "#x" }"""),
        ];
        string[] expected = List(NewValidator(documents));

        Assert.Equal(["https://example.com/B", "https://example.com/a", "https://example.com/a%20b", "https://example.com/b"], ListUris(NewValidator(documents)));
        Random random = new(7);
        for (int number = 0; number < 30; number++)
        {
            random.Shuffle(documents);
            Assert.Equal(expected, List(NewValidator(documents)));
        }
    }

    [Fact]
    public void Entries_of_one_document_are_in_the_ordinal_order_of_their_messages()
    {
        // The document has a loop that evaluation can enter at two schemas with a URI of their own. The message names the loop from there.
        Validator validator = NewValidator((A, """{ "$defs": { "y": { "$id": "y", "$ref": "x" }, "x": { "$id": "x", "$ref": "y" } } }"""));

        IReadOnlyList<InvalidSchema> list = validator.GetInvalidSchemas();

        Assert.Equal(2, list.Count);
        Assert.All(list, entry => Assert.Equal(new Uri(A), entry.RetrievalUri));
        Assert.True(string.CompareOrdinal(list[0].Message, list[1].Message) < 0);
        Assert.Equal(ThrownFor(validator, "https://example.com/x")?.Message, list[0].Message);
        Assert.Equal(ThrownFor(validator, "https://example.com/y")?.Message, list[1].Message);
    }

    [Fact]
    public void A_broken_document_that_nothing_refers_to_is_listed()
    {
        Validator validator = NewValidator((A, """{ "$ref": "b.json" }"""), (B, "true"), (C, """{ "pattern": "[" }"""));

        Assert.Equal([C], ListUris(validator));
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void A_broken_document_that_a_valid_one_refers_to_is_one_entry()
    {
        (string, string)[] documents = [(A, """{ "$ref": "b.json" }"""), (B, """{ "type": 42 }"""), (C, """{ "items": { "$ref": "a.json" } }""")];

        string entry = Assert.Single(List(NewValidator(documents)));

        Assert.All(new[] { A, B, C }, uri => Assert.Equal(entry, Evaluate(NewValidator(documents), uri)));
    }

    [Fact]
    public void A_broken_embedded_resource_with_its_own_identifier_is_listed_under_the_document_that_holds_it()
    {
        Validator validator = NewValidator((A, """{ "$defs": { "x": { "$id": "https://example.org/inner", "type": 42 } } }"""));

        InvalidSchema entry = Assert.Single(validator.GetInvalidSchemas());

        // Every resource of a document is checked, so the root is refused for it too.
        Assert.Equal(new Uri(A), entry.RetrievalUri);
        Assert.All(entry.Errors, unit => Assert.StartsWith("/$defs/x", unit.InstanceLocation, StringComparison.Ordinal));
        Assert.Equal(entry.Message, ThrownFor(validator, "https://example.org/inner")?.Message);
        Assert.Equal(entry.Message, ThrownFor(validator, A)?.Message);
    }

    [Fact]
    public void What_only_an_embedded_resource_leads_to_is_listed()
    {
        // The root does not reach the embedded resource, and the value it names is a schema only because it names it.
        Validator validator = NewValidator((A, """{ "$defs": { "x": { "$id": "inner", "$ref": "a.json#/unknown" } }, "unknown": { "type": 42 } }"""));

        InvalidSchema entry = Assert.Single(validator.GetInvalidSchemas());

        Assert.Null(ThrownFor(validator, A));
        Assert.Equal(entry.Message, ThrownFor(validator, "https://example.com/inner")?.Message);
    }

    // Each kind of refusal.

    /// <summary>Documents that hold one refused schema, by what is refused. The first URI is the one to evaluate.</summary>
    private static readonly Dictionary<string, (string RetrievalUri, string SchemaText)[]> RefusedDocuments = new()
    {
        ["2020-12 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft202012}}", "prefixItems": [ { "type": "int" } ] }""")],
        ["2019-09 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft201909}}", "minItems": -1 }""")],
        ["draft-07 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft07}}", "if": 1 }""")],
        ["draft-06 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft06}}", "contains": 1 }""")],
        ["draft-04 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft04}}", "properties": { "a": true } }""")],
        ["draft-03 meta-schema"] = [(A, $$"""{ "$schema": "{{Draft03}}", "divisibleBy": 0 }""")],
        ["pattern of 2020-12"] = [(A, """{ "pattern": "(" }""")],
        ["pattern of 2019-09"] = [(A, $$"""{ "$schema": "{{Draft201909}}", "patternProperties": { "\\-": true } }""")],
        ["pattern of draft-04"] = [(A, $$"""{ "$schema": "{{Draft04}}", "pattern": "[" }""")],
        ["pattern of draft-03"] = [(A, $$"""{ "$schema": "{{Draft03}}", "pattern": "a**" }""")],
        ["identifier syntax"] = [(A, """{ "$defs": { "x": { "$id": "not a uri" } } }""")],
        ["identifier syntax of draft-07"] = [(A, $$"""{ "$schema": "{{Draft07}}", "definitions": { "x": { "$id": "b.json#/x" } } }""")],
        ["identifier syntax of draft-04"] = [(A, $$"""{ "$schema": "{{Draft04}}", "id": "%zz" }""")],
        ["reached reference syntax"] = [(A, """{ "$ref": "not a uri" }""")],
        ["reached dynamic reference syntax"] = [(A, """{ "$dynamicRef": "%zz" }""")],
        ["reached reference syntax of draft-07"] = [(A, $$"""{ "$schema": "{{Draft07}}", "$ref": "%zz" }""")],
        ["recursive reference value"] = [(A, $$"""{ "$schema": "{{Draft201909}}", "$recursiveRef": "b.json" }""")],
        ["reference syntax that is not reached"] = [(A, """{ "$defs": { "x": { "$ref": "not a uri" } } }""")],
        ["relative $schema"] = [(A, """{ "$schema": "b.json" }""")],
        ["$schema that is not a string"] = [(A, """{ "$schema": 1 }""")],
        ["$schema that is not normalized"] = [(A, """{ "$schema": "HTTPS://json-schema.org/draft/2020-12/schema" }""")],
        ["$schema in a subschema of 2020-12"] = [(A, $$"""{ "items": { "$schema": "{{Draft202012}}" } }""")],
        ["$schema in a subschema of draft-07"] = [(A, $$"""{ "$schema": "{{Draft07}}", "definitions": { "x": { "$schema": "{{Draft06}}" } } }""")],
        ["$schema that names a schema inside a resource"] = [(A, """{ "$schema": "https://example.com/b.json#/$defs/x" }"""), (B, """{ "$defs": { "x": {} } }""")],
        ["unknown required vocabulary"] = [(A, $$"""{ "$schema": "{{Meta}}" }"""), (Meta, $$"""{ "$schema": "{{Draft202012}}", "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true, "https://example.com/vocabulary": true } }""")],
        ["Core vocabulary that is not required"] = [(A, $$"""{ "$schema": "{{Meta}}" }"""), (Meta, $$"""{ "$schema": "{{Draft201909}}", "$vocabulary": { "https://json-schema.org/draft/2019-09/vocab/core": false } }""")],
        ["custom meta-schema"] = [(A, $$"""{ "$schema": "{{Meta}}", "type": "string" }"""), (Meta, $$"""{ "$schema": "{{Draft07}}", "required": [ "title" ] }""")],
        ["broken custom meta-schema"] = [(A, $$"""{ "$schema": "{{Meta}}" }"""), (Meta, $$"""{ "$schema": "{{Draft04}}", "type": 42 }""")],
        ["format that is not a string"] = [(A, $$"""{ "$schema": "{{Meta}}", "format": 1 }"""), (Meta, OpenMetaSchema)],
        ["format of draft-06 that is not a string"] = [(A, $$"""{ "$schema": "{{Draft06}}", "format": [] }""")],
        ["type name"] = [(A, $$"""{ "$schema": "{{Meta}}", "type": "int" }"""), (Meta, OpenMetaSchema)],
        ["anchor syntax"] = [(A, $$"""{ "$schema": "{{Meta}}", "$anchor": "1 2" }"""), (Meta, OpenMetaSchema)],
        ["loop of references"] = [(A, """{ "allOf": [ { "$ref": "b.json" } ] }"""), (B, """{ "not": { "$ref": "a.json" } }""")],
        ["loop of references of draft-04"] = [(A, $$"""{ "$schema": "{{Draft04}}", "$ref": "#" }""")],
        ["loop of meta-schemas across dialects"] = [(A, $$"""{ "$schema": "{{B}}" }"""), (B, $$"""{ "$schema": "{{C}}" }"""), ("https://example.com/holder", $$"""{ "$schema": "{{Draft03}}", "definitions": { "p": { "id": "{{C}}", "$schema": "{{A}}" } } }""")],
        ["value that a pointer makes a schema"] = [(A, """{ "$ref": "#/unknown", "unknown": { "minLength": -1 } }""")],
        ["value inside a built-in meta-schema that a pointer makes a schema"] = [(A, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/validation#/properties" }""")],
        ["URI claimed twice"] = [(A, """{ "$id": "https://example.com/claimed" }"""), (B, """{ "$defs": { "x": { "$id": "https://example.com/claimed" } } }""")],
        ["anchor claimed twice"] = [(A, """{ "$defs": { "x": { "$anchor": "n" }, "y": { "$anchor": "n" } } }""")],
        ["URI of a built-in meta-schema"] = [(Draft202012, "true")],
    };

    public static TheoryData<string> RefusedDocumentNames => [.. RefusedDocuments.Keys];

    [Theory]
    [MemberData(nameof(RefusedDocumentNames))]
    public void Each_kind_of_refusal_is_listed_with_what_evaluate_throws(string name)
    {
        (string RetrievalUri, string SchemaText)[] documents = RefusedDocuments[name];
        foreach (bool? assertFormat in new bool?[] { null, true, false })
        {
            ValidatorOptions options = new() { AssertFormat = assertFormat };
            Validator NewRefusingValidator() => NewValidator(options, documents);
            string[] expected = ExpectedByEvaluate(NewRefusingValidator, documents.Select(document => document.RetrievalUri));

            Assert.NotNull(ThrownFor(NewRefusingValidator(), documents[0].RetrievalUri));
            Assert.Equal(expected, List(NewRefusingValidator()));

            // A listing between two calls changes neither.
            Validator validator = NewRefusingValidator();
            Assert.Equal(expected, List(validator));
            string evaluated = Evaluate(validator, documents[0].RetrievalUri);
            Assert.Contains(evaluated, expected);
            Assert.Equal(expected, List(validator));
            Assert.Equal(evaluated, Evaluate(validator, documents[0].RetrievalUri));
        }
    }

    [Theory]
    [InlineData(Dialect.Draft07, """{ "properties": { "a": { "$id": "#/properties/a" } } }""", SchemaRuleBypassOptions.IdentifierWithPointerFragment)]
    [InlineData(Dialect.Draft04, """{ "properties": { "a": { "id": "#/properties/a" } } }""", SchemaRuleBypassOptions.IdentifierWithPointerFragment)]
    [InlineData(Dialect.Draft07, """{ "items": { "$schema": "http://json-schema.org/draft-07/schema#" } }""", SchemaRuleBypassOptions.SchemaKeywordInSubschema)]
    [InlineData(Dialect.Draft202012, """{ "items": { "$schema": "https://json-schema.org/draft/2020-12/schema" } }""", SchemaRuleBypassOptions.SchemaKeywordInSubschema)]
    [InlineData(Dialect.Draft202012, """{ "$ref": "#/$defs/Option<Path>", "$defs": { "Option<Path>": true } }""", SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters)]
    [InlineData(Dialect.Draft201909, """{ "$defs": { "x y": true, "z": { "$ref": "#/$defs/x y" } } }""", SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters)]
    [InlineData(Dialect.Draft202012, """{ "$schema": "HTTP://json-schema.org/draft-07/schema#" }""", SchemaRuleBypassOptions.SchemaUriNotNormalized)]
    [InlineData(Dialect.Draft04, """{ "$schema": "HTTP://json-schema.org/draft-04/schema#" }""", SchemaRuleBypassOptions.SchemaUriNotNormalized)]
    public void A_schema_that_a_bypass_member_lets_through_is_listed_only_without_the_member(Dialect dialect, string schemaText, SchemaRuleBypassOptions member)
    {
        ValidatorOptions NewOptions(SchemaRuleBypassOptions bypass) => new() { DefaultDialect = dialect, SchemaRuleBypassOptions = bypass };

        foreach (SchemaRuleBypassOptions refusing in new[] { SchemaRuleBypassOptions.None, SchemaRuleBypassOptions.All & ~member })
        {
            Validator validator = NewValidator(NewOptions(refusing), (A, schemaText));
            string entry = Assert.Single(List(validator));
            Assert.Contains(member.ToString(), entry, StringComparison.Ordinal);
            Assert.Equal(entry, Evaluate(validator, A));
        }

        foreach (SchemaRuleBypassOptions accepting in new[] { member, SchemaRuleBypassOptions.All })
        {
            Validator validator = NewValidator(NewOptions(accepting), (A, schemaText));
            Assert.Empty(validator.GetInvalidSchemas());
            Assert.Equal("True", Evaluate(validator, A));
        }
    }

    [Fact]
    public void The_default_dialect_of_the_options_is_used()
    {
        // An array is a value of items in draft-07 and not in 2020-12.
        const string schemaText = """{ "items": [ true ] }""";

        Assert.Single(NewValidator((A, schemaText)).GetInvalidSchemas());
        Assert.Empty(NewValidator(new ValidatorOptions { DefaultDialect = Dialect.Draft07 }, (A, schemaText)).GetInvalidSchemas());
    }

    [Fact]
    public void An_option_value_the_library_does_not_have_throws_as_evaluate_does()
    {
        foreach (ValidatorOptions options in new ValidatorOptions[] { new() { DefaultDialect = (Dialect)99 }, new() { SchemaRuleBypassOptions = (SchemaRuleBypassOptions)1024 } })
        {
            Validator validator = NewValidator(options, (A, "true"));

            Assert.Throws<ArgumentOutOfRangeException>(validator.GetInvalidSchemas);
            Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(new Uri(A), Parse("1")));
        }
    }

    [Fact]
    public void A_schema_nested_too_deep_for_the_stack_throws_as_evaluate_does_and_a_thread_with_more_stack_gives_the_list()
    {
        const int depth = 3000;
        Validator validator = NewValidator(
            (A, string.Concat(Enumerable.Repeat("""{"items":""", depth)) + "{}" + new string('}', depth)),
            (B, """{ "pattern": "(" }"""));
        List<Type?> thrown = [];
        string[] list = [];

        RunOnThread(256 * 1024, () => thrown.Add(Record.Exception(() => validator.GetInvalidSchemas())?.GetType()));
        RunOnThread(256 * 1024, () => thrown.Add(Record.Exception(() => validator.Evaluate(new Uri(A), Parse("1")))?.GetType()));
        RunOnThread(64 * 1024 * 1024, () => list = ListUris(validator));

        Assert.Equal([typeof(InsufficientExecutionStackException), typeof(InsufficientExecutionStackException)], thrown);
        Assert.Equal([B], list);

        static void RunOnThread(int stackSize, Action action)
        {
            Exception? fault = null;
            Thread thread = new(() => fault = Record.Exception(action), stackSize);
            thread.Start();
            thread.Join();
            Assert.Null(fault);
        }
    }

    // Two schemas that claim one URI.

    [Fact]
    public void Two_schemas_that_claim_one_uri_are_one_entry_and_nothing_else_is_checked()
    {
        const string claimed = "https://example.com/claimed";
        Validator validator = NewValidator(
            (B, $$"""{ "$id": "{{claimed}}" }"""),
            (A, $$"""{ "$id": "{{claimed}}" }"""),
            (C, """{ "type": 42 }"""));

        InvalidSchema entry = Assert.Single(validator.GetInvalidSchemas());

        // The document added later is named, as in the exception.
        Assert.Equal(new Uri(A), entry.RetrievalUri);
        Assert.Contains(claimed, entry.Message, StringComparison.Ordinal);
        Assert.Empty(entry.Errors);

        // It closes nothing, and Evaluate throws the same for every URI.
        validator.AddSchema(new Uri(Missing), "true");
        Assert.All(new[] { A, B, C, Missing }, uri => Assert.Equal(entry.Message, ThrownFor(validator, uri)?.Message));
        Assert.Equal(entry.Message, Assert.Single(validator.GetInvalidSchemas()).Message);

        // Without the second claim, the other problem is seen.
        Assert.Equal([C], ListUris(NewValidator((B, $$"""{ "$id": "{{claimed}}" }"""), (A, "true"), (C, """{ "type": 42 }"""))));
    }

    // Missing schemas.

    [Fact]
    public void A_missing_schema_is_not_listed()
    {
        Validator validator = NewValidator((A, """{ "$ref": "missing.json" }"""), (B, """{ "$schema": "https://example.com/missing-meta" }"""));

        Assert.Empty(validator.GetInvalidSchemas());
        Assert.Equal(2, validator.GetUnresolvableReferences().Count);
    }

    [Fact]
    public void A_broken_schema_is_listed_once_the_schema_it_misses_is_added()
    {
        Validator validator = NewValidator((A, """{ "$ref": "missing.json", "type": 42 }"""), (B, """{ "$schema": "https://example.com/meta", "pattern": "(" }"""));

        // Evaluate throws for the missing schema first.
        Assert.Empty(validator.GetInvalidSchemas());

        validator.AddSchema(new Uri(Missing), """{ "$ref": "not a uri" }""");
        validator.AddSchema(new Uri(Meta), OpenMetaSchema);

        // The reference in the added schema is met before A is checked against its meta-schema.
        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal([B, Missing], ListUris(validator));
    }

    [Fact]
    public void A_broken_document_beside_a_missing_schema_is_listed()
    {
        Validator validator = NewValidator((A, """{ "allOf": [ { "$ref": "missing.json" }, { "$ref": "b.json" } ] }"""), (B, """{ "type": 42 }"""));

        Assert.Equal([B], ListUris(validator));
    }

    // What one problem hides.

    /// <summary>
    /// Documents with a problem behind another. Each step is a document to replace, its corrected text, and the documents that are
    /// listed before the step is taken.
    /// </summary>
    public static TheoryData<string, string[], string[]> HiddenProblems()
    {
        // The second value is retrieval URI, schema text and so on. The third is listed URI, corrected document, corrected text and so on.
        return new TheoryData<string, string[], string[]>
        {
            {
                "a pattern in a document that is not valid against its meta-schema",
                [A, """{ "type": 42, "pattern": "(" }"""],
                [A, A, """{ "type": "string", "pattern": "(" }""", A, A, """{ "type": "string" }"""]
            },
            {
                "a second pattern in one document",
                [A, """{ "items": { "pattern": "[" }, "not": { "pattern": "(" } }"""],
                [A, A, """{ "not": { "pattern": "(" } }""", A, A, "{}"]
            },
            {
                "an embedded resource in a document whose root is broken",
                [A, """{ "minimum": "1", "$defs": { "x": { "$id": "x", "minimum": "1" } } }"""],
                [A, A, """{ "$defs": { "x": { "$id": "x", "minimum": "1" } } }""", A, A, "{}"]
            },
            {
                "a pattern in a document that refers to one that is not valid against its meta-schema",
                [A, """{ "$ref": "b.json", "pattern": "(" }""", B, """{ "type": 42 }"""],
                [B, B, "{}", A, A, """{ "$ref": "b.json" }"""]
            },
            {
                "a wrong value in a document that refers to one whose reference has broken syntax",
                [A, """{ "$ref": "b.json", "type": 42 }""", B, """{ "$ref": "not a uri" }"""],
                [B, B, "{}", A, A, """{ "$ref": "b.json" }"""]
            },
            {
                "a wrong value in a document whose meta-schema is broken",
                [A, $$"""{ "$schema": "{{Meta}}" }""", Meta, $$"""{ "$schema": "{{Draft202012}}", "required": [ "title" ], "type": 42 }"""],
                [Meta, Meta, $$"""{ "$schema": "{{Draft202012}}", "required": [ "title" ] }""", A, A, $$"""{ "$schema": "{{Meta}}", "title": "T" }"""]
            },
            {
                "a problem behind two schemas that claim one URI",
                [A, """{ "$id": "b.json" }""", B, """{ "type": 42 }"""],
                [B, A, "{}", B, B, "{}"]
            },
        };
    }

    [Theory]
    [MemberData(nameof(HiddenProblems))]
    public void A_hidden_problem_is_listed_once_the_one_before_it_is_corrected_until_the_list_is_empty(string name, string[] urisAndTexts, string[] steps)
    {
        Assert.NotEmpty(name);
        Dictionary<string, string> documents = urisAndTexts.Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
        Validator NewCurrentValidator() => NewValidator(documents.Select(document => (document.Key, document.Value)).ToArray());

        foreach (string[] step in steps.Chunk(3))
        {
            Assert.Equal([step[0]], ListUris(NewCurrentValidator()));
            documents[step[1]] = step[2];
        }

        Assert.Empty(NewCurrentValidator().GetInvalidSchemas());
        Assert.All(documents.Keys, uri => Assert.Null(ThrownFor(NewCurrentValidator(), uri)));
    }

    [Fact]
    public void A_broken_document_and_the_broken_document_it_refers_to_are_both_listed_when_the_check_from_each_meets_its_own_first()
    {
        // A document is checked against its meta-schema before the documents it refers to.
        Validator validator = NewValidator((A, """{ "$ref": "b.json", "type": 42 }"""), (B, """{ "type": 42 }"""));

        Assert.Equal([A, B], ListUris(validator));
    }

    // What the list does not cover.

    [Fact]
    public void A_loop_of_references_found_only_during_evaluation_is_not_listed()
    {
        // Section 9.4.1 of the Core standard. Whether evaluation goes round depends on the instance, because of "then".
        Validator validator = NewValidator((A, """{ "if": { "type": "string" }, "then": { "$ref": "#" } }"""));

        Assert.Empty(validator.GetInvalidSchemas());
        Assert.Equal("True", Evaluate(validator, A));
        Assert.True(IsFromEvaluation(Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(A), Parse("\"text\"")))));
        Assert.Empty(validator.GetInvalidSchemas());
    }

    [Fact]
    public void A_value_that_only_the_fragment_of_a_schema_uri_makes_a_schema_is_not_listed()
    {
        Validator validator = NewValidator((A, """{ "unknown": { "type": 42 } }"""));

        Assert.Empty(validator.GetInvalidSchemas());
        Assert.NotNull(ThrownFor(validator, A + "#/unknown"));
        Assert.Empty(validator.GetInvalidSchemas());
    }

    [Fact]
    public void The_base_uri_of_a_value_that_two_references_make_a_schema_comes_from_the_one_that_reaches_it_first()
    {
        // In R, "properties" has a property named "dependencies". One reference reads the object under it as a value inside the
        // schema with the id e.json, the other reads "properties" itself as a schema. The value under "foo" is a schema for both, with
        // the base URI of e.json for the first and of r.json for the second. The standard leaves a reference to such a value
        // undefined, in section 9.4.2 of the Core standard for 2020-12. Only with the first base URI is there a loop.
        const string zero = "https://example.com/0.json";
        (string, string)[] documents =
        [
            (A, $$"""{ "$schema": "{{Draft03}}", "extends": { "$ref": "https://example.com/sub/e.json#/foo" } }"""),
            (zero, $$"""{ "$schema": "{{Draft03}}", "extends": { "$ref": "https://example.com/r.json#/properties" } }"""),
            ("https://example.com/r.json", $$"""{ "$schema": "{{Draft03}}", "properties": { "dependencies": { "id": "https://example.com/sub/e.json", "foo": { "$ref": "t.json" } } } }"""),
            ("https://example.com/t.json", "{}"),
            ("https://example.com/sub/t.json", $$"""{ "$schema": "{{Draft03}}", "extends": { "$ref": "e.json#/foo" } }"""),
        ];

        // Evaluate of A alone reaches the value through e.json, and after Evaluate of the other document it does not.
        Assert.NotNull(ThrownFor(NewValidator(documents), A));
        Validator evaluated = NewValidator(documents);
        Assert.Equal("True", Evaluate(evaluated, zero));
        Assert.Equal("True", Evaluate(evaluated, A));

        // The list loads the other document first too.
        Assert.Empty(NewValidator(documents).GetInvalidSchemas());
    }

    // It changes nothing.

    [Fact]
    public void It_does_not_close_add_schema()
    {
        Validator validator = NewValidator((A, """{ "type": 42 }"""));

        Assert.Equal([A], ListUris(validator));
        Assert.Equal([A], ListUris(validator));
        validator.AddSchema(new Uri(B), """{ "pattern": "(" }""");
        Assert.Equal([A, B], ListUris(validator));
        validator.AddSchema(new Uri(C), """{ "type": "string" }""");
        Assert.Equal([A, B], ListUris(validator));

        Assert.Equal("False", Evaluate(validator, C).Split('\n')[0]);
        Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri(Missing), "true"));
        Assert.Equal([A, B], ListUris(validator));
    }

    [Fact]
    public void Between_other_calls_it_changes_none_of_them()
    {
        (string, string)[] documents =
        [
            (A, """{ "$ref": "#/unknown", "unknown": { "type": "string" } }"""),
            (B, """{ "$ref": "a.json#/unknown", "pattern": "(" }"""),
            (C, """{ "$ref": "missing.json#x" }"""),
        ];
        static string[] ListReferences(Validator validator) => validator.GetUnresolvableReferences().Select(entry => $"{entry.AbsoluteKeywordLocation} {entry.Reference}").ToArray();
        string[] expectedList = List(NewValidator(documents));
        string[] expectedReferences = ListReferences(NewValidator(documents));
        string[] uris = [A, B, C, A + "#/unknown", Missing];
        Dictionary<string, string> expectedResults = uris.ToDictionary(uri => uri, uri => Evaluate(NewValidator(documents), uri));
        Assert.Single(expectedList);
        Assert.Single(expectedReferences);

        Validator validator = NewValidator(documents);
        Assert.Equal(expectedReferences, ListReferences(validator));
        Assert.Equal(expectedList, List(validator));
        Assert.Equal(expectedReferences, ListReferences(validator));
        foreach (string uri in uris.Concat(uris))
        {
            Assert.Equal(expectedResults[uri], Evaluate(validator, uri));
            Assert.Equal(expectedList, List(validator));
            Assert.Equal(expectedResults[uri], Evaluate(validator, uri));
            Assert.Equal(expectedReferences, ListReferences(validator));
        }
    }

    [Fact]
    public void It_keeps_nothing_in_the_validator()
    {
        Validator validator = NewValidator((A, """{ "type": 42 }"""), (B, "true"));

        validator.GetInvalidSchemas();

        Assert.Null(ReadField(validator, "loader"));
        Assert.Null(ReadField(validator, "loaderFault"));
        Assert.Equal(false, ReadField(validator, "evaluateWasCalled"));
        Assert.Empty((IEnumerable)ReadField(validator, "schemasByUri")!);

        Evaluate(validator, B);
        object? loader = ReadField(validator, "loader");
        validator.GetInvalidSchemas();

        Assert.NotNull(loader);
        Assert.Same(loader, ReadField(validator, "loader"));
        Assert.Single((IEnumerable)ReadField(validator, "schemasByUri")!);

        static object? ReadField(Validator validator, string name)
        {
            FieldInfo? field = typeof(Validator).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            return field.GetValue(validator);
        }
    }

    [Fact]
    public void A_reference_to_a_value_inside_a_built_in_meta_schema_changes_nothing_for_other_validators()
    {
        // These values are not at a schema location. Reading them as schemas needs an index of the meta-schemas that is not shared.
        (string, string)[] documents =
        [
            (A, $$"""{ "$ref": "{{Draft202012}}#/$vocabulary" }"""),
            (B, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/validation#/properties" }"""),
            (C, """{ "type": 42 }"""),
        ];
        Validator other = NewValidator((B, $$"""{ "$ref": "{{Draft202012}}" }"""));
        Assert.StartsWith("False", Evaluate(other, B, """{ "type": 42 }"""), StringComparison.Ordinal);
        int[] locationsBefore = CountSharedLocations();
        string[] expected = ExpectedByEvaluate(() => NewValidator(documents), [A, B, C]);

        Validator validator = NewValidator(documents);
        Assert.Equal(2, expected.Length);
        Assert.Equal(expected, List(validator));
        Assert.Equal(expected, List(validator));

        Assert.Equal(locationsBefore, CountSharedLocations());
        foreach (Validator plain in new[] { other, NewValidator((B, $$"""{ "$ref": "{{Draft202012}}" }""")) })
        {
            Assert.Empty(plain.GetInvalidSchemas());
            Assert.Equal("True", Evaluate(plain, B, """{ "type": "string" }"""));
            Assert.StartsWith("False", Evaluate(plain, B, """{ "type": 42 }"""), StringComparison.Ordinal);
        }

        // The number of schemas in each document of the index that every validator of the process shares.
        static int[] CountSharedLocations()
        {
            object? documents = typeof(Validator).Assembly.GetType("JsonSchemaValidator.SchemaRegistry")?.GetProperty("SharedMetaSchemaDocuments")?.GetValue(null);
            Assert.NotNull(documents);
            int[] counts = ((IEnumerable)documents).Cast<object>()
                .Select(document => ((IDictionary)document.GetType().GetProperty("Locations")!.GetValue(document)!).Count)
                .ToArray();
            Assert.NotEmpty(counts);
            return counts;
        }
    }

    [Fact]
    public void Calls_from_sixteen_threads_give_one_list_and_change_no_result()
    {
        const int threadCount = 16;
        (string, string)[] documents =
        [
            (A, """{ "$ref": "b.json", "$defs": { "node": { "$dynamicAnchor": "node", "pattern": "(" } } }"""),
            (B, """{ "$dynamicAnchor": "node", "properties": { "child": { "$dynamicRef": "#node" } } }"""),
            (C, """{ "$ref": "#/unknown", "unknown": { "type": "string" } }"""),
            (Missing + "/x", """{ "$ref": "missing.json", "type": 42 }"""),
            (Meta, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/validation#/properties" }"""),
        ];
        string[] uris = documents.Select(document => document.Item1).ToArray();
        string[] expectedList = List(NewValidator(documents));
        int expectedReferences = NewValidator(documents).GetUnresolvableReferences().Count;
        string[] expectedResults = uris.Select(uri => Evaluate(NewValidator(documents), uri, """{ "child": 1 }""")).ToArray();
        Assert.Equal(2, expectedList.Length);
        Validator validator = NewValidator(documents);
        using Barrier barrier = new(threadCount);
        List<string>[] failures = new List<string>[threadCount];

        Thread[] threads = Enumerable.Range(0, threadCount).Select(number => new Thread(() =>
        {
            List<string> found = failures[number] = [];
            try
            {
                barrier.SignalAndWait();
                for (int round = 0; round < 20; round++)
                {
                    if (!List(validator).SequenceEqual(expectedList))
                    {
                        found.Add("another list");
                    }

                    // The other threads evaluate too, or list the missing schemas, on the same validator.
                    int document = (number + round) % uris.Length;
                    if (number % 3 == 0 && Evaluate(validator, uris[document], """{ "child": 1 }""") != expectedResults[document])
                    {
                        found.Add("another result");
                    }

                    if (number % 3 == 1 && validator.GetUnresolvableReferences().Count != expectedReferences)
                    {
                        found.Add("another list of missing schemas");
                    }
                }
            }
            catch (Exception exception)
            {
                found.Add(exception.ToString());
            }
        })).ToArray();
        Array.ForEach(threads, thread => thread.Start());
        Array.ForEach(threads, thread => thread.Join());

        Assert.All(failures, Assert.Empty);
        Assert.Equal(expectedList, List(validator));
        Assert.Equal(expectedResults, uris.Select(uri => Evaluate(validator, uri, """{ "child": 1 }""")));
    }

    [Fact]
    public void A_call_while_another_thread_adds_schemas_gives_the_list_of_the_documents_added_so_far()
    {
        const int documentCount = 300;
        Validator validator = new();
        Exception? fault = null;
        Thread adding = new(() =>
        {
            try
            {
                for (int number = 0; number < documentCount; number++)
                {
                    validator.AddSchema(new Uri($"https://example.com/{number:D4}"), """{ "type": 42 }""");
                }
            }
            catch (Exception exception)
            {
                fault = exception;
            }
        });

        adding.Start();
        do
        {
            // The documents are added in the order of their URIs, so the list is always the first ones, with no gap.
            string[] list = ListUris(validator);
            Assert.Equal(Enumerable.Range(0, list.Length).Select(number => $"https://example.com/{number:D4}"), list);
        }
        while (adding.IsAlive);
        adding.Join();

        Assert.Null(fault);
        Assert.Equal(documentCount, validator.GetInvalidSchemas().Count);
    }

    // Agreement with Evaluate.

    /// <summary>
    /// For generated documents with broken schemas among them, the list is what Evaluate throws with the URI of each document and of
    /// each schema with a URI of its own, on a new validator each time. So every such exception is in the list, and nothing else is.
    /// </summary>
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void For_generated_documents_the_list_is_exactly_what_evaluate_throws(Dialect dialect)
    {
        Random random = new(40 + (int)dialect);
        int emptyLists = 0;
        int listsWithSeveral = 0;
        HashSet<string> kinds = new(StringComparer.Ordinal);
        for (int set = 0; set < 200; set++)
        {
            int documentCount = random.Next(1, 6);
            List<string> starts = [];
            (string RetrievalUri, string SchemaText)[] documents = Enumerable.Range(0, documentCount)
                .Select(number => $"https://example.com/{number}")
                .Select(uri => (uri, NewDocument(random, dialect, uri, documentCount, starts).ToJsonString()))
                .ToArray();
            ValidatorOptions options = new() { DefaultDialect = dialect, AssertFormat = random.Next(3) switch { 0 => null, 1 => true, _ => false } };
            Validator NewGeneratedValidator() => NewValidator(options, documents);

            string text = string.Join("\n", documents);
            string[] expected = ExpectedByEvaluate(NewGeneratedValidator, starts);
            Validator listing = NewGeneratedValidator();
            string[] actual = List(listing);
            Assert.True(expected.SequenceEqual(actual), $"Evaluate:\n{string.Join("\n", expected)}\nList:\n{string.Join("\n", actual)}\nDocuments:\n{text}");

            // One validator that lists and evaluates in turn gives what a new validator gives.
            foreach (string uri in starts)
            {
                Assert.Equal(Evaluate(NewGeneratedValidator(), uri), Evaluate(listing, uri));
            }

            Assert.Equal(actual, List(listing));
            random.Shuffle(documents);
            Assert.Equal(actual, List(NewGeneratedValidator()));

            emptyLists += actual.Length == 0 ? 1 : 0;
            listsWithSeveral += actual.Length > 1 ? 1 : 0;
            kinds.UnionWith(actual.Select(Kind));
        }

        // The sets are of every kind, so the comparison is not of empty lists only.
        Assert.InRange(emptyLists, 5, 195);
        Assert.InRange(listsWithSeveral, 20, 200);
        Assert.Superset(new HashSet<string>(["meta-schema", "pattern", "reference", "loop"], StringComparer.Ordinal), kinds);

        static string Kind(string entry)
        {
            return entry.Contains("is not valid against its meta-schema", StringComparison.Ordinal) ? "meta-schema"
                : entry.Contains("evaluation would never end", StringComparison.Ordinal) ? "loop"
                : entry.Contains("not a URI-reference", StringComparison.Ordinal) ? "reference"
                : entry.Contains("/pattern'", StringComparison.Ordinal) ? "pattern"
                : "other";
        }
    }

    private static string DefinitionsKeyword(Dialect dialect)
    {
        return dialect is Dialect.Draft202012 or Dialect.Draft201909 ? "$defs" : "definitions";
    }

    /// <summary>
    /// A document with two definitions, some of which have a URI of their own, and references to other documents. The URIs evaluation
    /// can start from are added to <paramref name="starts"/>.
    /// </summary>
    private static JsonObject NewDocument(Random random, Dialect dialect, string uri, int documentCount, List<string> starts)
    {
        starts.Add(uri);
        JsonObject document = NewSchema(random, dialect, documentCount);

        // The value under this name is a schema only when a reached reference names it.
        document["unknown"] = NewSchema(random, dialect, documentCount);

        // The keywords beside $ref are ignored before 2019-09, so an identifier under one of them gives no URI there. Section 8.3 of the
        // draft-07 Core standard. In draft-03 definitions is not a keyword, so its schemas are under properties here.
        bool definitionsAreRead = dialect is Dialect.Draft202012 or Dialect.Draft201909 || !document.ContainsKey("$ref");
        JsonObject definitions = [];
        foreach (string name in new[] { "p", "q" })
        {
            JsonObject definition = NewSchema(random, dialect, documentCount);
            if (definitionsAreRead && random.Next(3) == 0 && !definition.ContainsKey("$ref"))
            {
                definition[dialect is Dialect.Draft04 or Dialect.Draft03 ? "id" : "$id"] = $"{uri}{name}";
                starts.Add($"{uri}{name}");
            }
            else if (dialect == Dialect.Draft202012 && random.Next(2) == 0)
            {
                definition["$dynamicAnchor"] = name == "p" ? "node" : "leaf";
            }

            definitions[name] = definition;
        }

        document[dialect == Dialect.Draft03 ? "properties" : DefinitionsKeyword(dialect)] = definitions;
        if (dialect == Dialect.Draft201909 && random.Next(2) == 0)
        {
            document["$recursiveAnchor"] = true;
        }

        return document;
    }

    private static JsonObject NewSchema(Random random, Dialect dialect, int documentCount)
    {
        JsonObject schema = [];
        foreach (string keyword in new[] { dialect == Dialect.Draft03 ? "extends" : "not", "additionalProperties" })
        {
            if (random.Next(4) == 0)
            {
                schema[keyword] = new JsonObject { ["$ref"] = NewReference(random, dialect, documentCount) };
            }
        }

        if (random.Next(4) == 0)
        {
            schema["$ref"] = NewReference(random, dialect, documentCount);
        }

        if (dialect == Dialect.Draft202012 && random.Next(4) == 0)
        {
            schema["$dynamicRef"] = random.Next(2) == 0 ? "#node" : $"https://example.com/{random.Next(documentCount)}#leaf";
        }

        if (dialect == Dialect.Draft201909 && random.Next(4) == 0)
        {
            schema["$recursiveRef"] = "#";
        }

        switch (random.Next(14))
        {
            case 0:
                schema["minLength"] = "1";
                break;
            case 1:
                schema["pattern"] = "(";
                break;
            case 2:
                schema["items"] = new JsonObject { ["$ref"] = "not a uri" };
                break;
        }

        return schema;
    }

    private static string NewReference(Random random, Dialect dialect, int documentCount)
    {
        string document = $"https://example.com/{random.Next(documentCount)}";
        string definitions = dialect == Dialect.Draft03 ? "properties" : DefinitionsKeyword(dialect);
        return random.Next(16) switch
        {
            0 => "https://example.com/missing",
            1 or 2 => $"{document}#/unknown",
            3 or 4 or 5 => $"{document}#/{definitions}/p",
            6 or 7 or 8 => $"{document}#/{definitions}/q",
            _ => document,
        };
    }

    // The work of a call.

    /// <summary>Documents that each refer to one other, all of them valid but the ones whose numbers are given.</summary>
    private static (string, string)[] ConnectedDocuments(string shape, int count, params int[] broken)
    {
        return Enumerable.Range(0, count).Select(number =>
        {
            int next = shape switch
            {
                "ring" => (number + 1) % count,
                "chain" => Math.Min(number + 1, count - 1),
                "chain from the last" => Math.Max(number - 1, 0),
                _ => 0,
            };
            string type = broken.Contains(number) ? "42" : "\"string\"";
            return ($"https://example.com/{number:D5}", $$"""{ "properties": { "a": { "$ref": "{{next:D5}}" }, "b": { "type": {{type}} } } }""");
        }).ToArray();
    }

    /// <summary>The bytes the current thread allocates in a call. Memory is counted and not time, so that other work on the machine changes nothing.</summary>
    private static long AllocatedBytes(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [InlineData("ring")]
    [InlineData("chain")]
    [InlineData("chain from the last")]
    [InlineData("all refer to one")]
    public void The_work_for_connected_valid_documents_grows_with_their_number(string shape)
    {
        // The first call of the process also indexes and compiles the built-in meta-schemas.
        Assert.Empty(NewValidator(ConnectedDocuments(shape, 10)).GetInvalidSchemas());

        long[] allocated = new[] { 500, 2000 }.Select(count =>
        {
            Validator validator = NewValidator(ConnectedDocuments(shape, count));
            return AllocatedBytes(() => Assert.Empty(validator.GetInvalidSchemas()));
        }).ToArray();

        // Four times the documents. Work that grows with the square would be 16 times as much.
        Assert.InRange(allocated[1], 1, 6 * allocated[0]);
    }

    [Theory]
    [InlineData("ring")]
    [InlineData("chain")]
    [InlineData("chain from the last")]
    [InlineData("all refer to one")]
    public void With_a_broken_document_the_work_is_not_more_than_that_of_evaluate_for_each_document(string shape)
    {
        // The load from each document that leads to the broken one stops there and keeps nothing, for Evaluate as for the list.
        (string RetrievalUri, string)[] documents = ConnectedDocuments(shape, 150, shape is "chain" ? 149 : 0);
        Assert.Single(NewValidator(documents).GetInvalidSchemas());
        Validator listing = NewValidator(documents);
        Validator evaluating = NewValidator(documents);

        long listed = AllocatedBytes(() => Assert.Single(listing.GetInvalidSchemas()));
        long evaluated = AllocatedBytes(() => Assert.All(documents, document => Assert.NotNull(ThrownFor(evaluating, document.RetrievalUri))));

        Assert.InRange(listed, 1, evaluated + (evaluated / 5));
    }

    // The public members.

    [Fact]
    public void The_public_members_have_the_expected_types_and_a_program_cannot_make_an_entry()
    {
        Assert.Equal(typeof(IReadOnlyList<InvalidSchema>), typeof(Validator).GetMethod("GetInvalidSchemas", Type.EmptyTypes)?.ReturnType);

        Type type = typeof(InvalidSchema);
        Assert.True(type.IsPublic);
        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors());
        Assert.Equal(["Errors", "Message", "RetrievalUri"], type.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(type.GetProperties(), property =>
        {
            Assert.Equal(typeof(InvalidSchemaException).GetProperty(property.Name)?.PropertyType, property.PropertyType);
            Assert.False(property.CanWrite);
        });
    }
}
