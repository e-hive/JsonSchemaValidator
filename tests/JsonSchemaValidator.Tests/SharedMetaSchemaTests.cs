using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Validators in one process share the index and the compiled form of the built-in meta-schemas.
/// Sharing changes no result. So each validator here must give the result its own documents
/// and options ask for, whatever other validators were made before it, after it or at the same time.
/// </summary>
public class SharedMetaSchemaTests
{
    private const string Valid = "valid";

    private const string NotValid = "not valid";

    private const string Main = "https://example.com/main.json";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    /// <summary>The URIs of the meta-schemas, by dialect.</summary>
    private static readonly Dictionary<Dialect, string> MetaSchemaUris = new()
    {
        [Dialect.Draft202012] = Draft202012,
        [Dialect.Draft201909] = Draft201909,
        [Dialect.Draft07] = "http://json-schema.org/draft-07/schema#",
        [Dialect.Draft06] = "http://json-schema.org/draft-06/schema#",
        [Dialect.Draft04] = "http://json-schema.org/draft-04/schema#",
        [Dialect.Draft03] = "http://json-schema.org/draft-03/schema#",
    };

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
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

    /// <summary>What a call gives, with every error or the message of the exception, so that two equal texts mean two equal results.</summary>
    private static string Evaluate(Validator validator, string schemaUri, string instanceJson)
    {
        try
        {
            EvaluationResult result = validator.Evaluate(new Uri(schemaUri), Parse(instanceJson));
            return result.Valid
                ? Valid
                : NotValid + string.Concat(result.Errors.Select(unit => $"\n{unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error}"));
        }
        catch (Exception exception) when (exception is InvalidSchemaException or UnresolvableReferenceException)
        {
            return $"{exception.GetType().Name}\n{exception.Message}";
        }
    }

    /// <summary>The first line of what <see cref="Evaluate"/> gives: valid, not valid, or the type of the exception.</summary>
    private static string Kind(string outcome)
    {
        return outcome.Split('\n')[0];
    }

    /// <summary>Runs the actions at the same time, each on a thread of its own, and throws what any of them throws.</summary>
    private static void RunTogether(params Action[] actions)
    {
        using Barrier barrier = new(actions.Length);
        Exception?[] exceptions = new Exception?[actions.Length];
        Thread[] threads = actions.Select((action, index) => new Thread(() =>
        {
            // The barrier releases every thread at once, so the calls overlap.
            barrier.SignalAndWait();
            try
            {
                action();
            }
            catch (Exception exception)
            {
                exceptions[index] = exception;
            }
        })
        {
            IsBackground = true,
        }).ToArray();
        foreach (Thread thread in threads)
        {
            thread.Start();
        }

        foreach (Thread thread in threads)
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "A thread did not finish within the time limit.");
        }

        Assert.All(exceptions, Assert.Null);
    }

    // Many validators of one dialect.

    /// <summary>The three outcomes a dialect must give for a valid instance, an instance that is not valid, and a schema that is refused.</summary>
    private static string[] DialectOutcomes(Dialect dialect)
    {
        string schema = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "type": "object", "properties": { "a": { "type": "string" } } }""";

        // "properties" must be an object in every dialect, and each meta-schema says so.
        string refused = $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "properties": 12 } } }""";
        Validator validator = NewValidator(new ValidatorOptions(), (Main, schema));
        return
        [
            Evaluate(validator, Main, """{ "a": "text" }"""),
            Evaluate(validator, Main, """{ "a": 1 }"""),
            Evaluate(NewValidator(new ValidatorOptions(), (Main, refused)), Main, "{}"),

            // The same dialect, by the option and not by "$schema".
            Evaluate(NewValidator(new ValidatorOptions { DefaultDialect = dialect }, (Main, """{ "type": "string" }""")), Main, "1"),
        ];
    }

    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    [InlineData(Dialect.Draft04)]
    [InlineData(Dialect.Draft03)]
    public void Many_validators_give_the_results_of_a_single_one(Dialect dialect)
    {
        string[] single = DialectOutcomes(dialect);
        Assert.Equal([ Valid, NotValid, nameof(InvalidSchemaException), NotValid ], single.Select(Kind));

        for (int number = 0; number < 30; number++)
        {
            Assert.Equal(single, DialectOutcomes(dialect));
        }

        void Repeat()
        {
            for (int number = 0; number < 30; number++)
            {
                Assert.Equal(single, DialectOutcomes(dialect));
            }
        }

        RunTogether(Repeat, Repeat);
    }

    [Fact]
    public void Validators_of_every_dialect_at_the_same_time_give_the_results_of_a_single_one()
    {
        Dialect[] dialects = Enum.GetValues<Dialect>();
        Assert.Equal(6, dialects.Length);
        Dictionary<Dialect, string[]> single = dialects.ToDictionary(dialect => dialect, DialectOutcomes);

        void Repeat(IEnumerable<Dialect> order)
        {
            for (int number = 0; number < 10; number++)
            {
                foreach (Dialect dialect in order)
                {
                    Assert.Equal(single[dialect], DialectOutcomes(dialect));
                }
            }
        }

        RunTogether(() => Repeat(dialects), () => Repeat(dialects.Reverse()));
    }

    // Validators whose own documents touch a built-in meta-schema.

    private const string StrictMetaSchema = "https://example.com/meta/strict";

    /// <summary>Documents that touch a built-in meta-schema, the call to make, and the outcome it must give.</summary>
    /// <param name="Documents">The documents of the validator.</param>
    /// <param name="SchemaUri">The schema to evaluate against.</param>
    /// <param name="Calls">Each instance with the kind of outcome it must give.</param>
    private sealed record TouchingCase((string RetrievalUri, string SchemaText)[] Documents, string SchemaUri, (string Instance, string ExpectedKind)[] Calls);

    private static readonly Dictionary<string, TouchingCase> TouchingCases = new()
    {
        // A JSON Pointer that lands on an object or a boolean that is not at a schema location is read as a schema.
        // "properties" of meta/unevaluated holds "unevaluatedItems" and "unevaluatedProperties", each a reference to the meta-schema.
        // Read as a schema, it says every item and every member must itself be a schema: an object or a boolean.
        ["the evaluated URI is a value that is no schema"] = new(
            [],
            "https://json-schema.org/draft/2020-12/meta/unevaluated#/properties",
            [ ("[ true ]", Valid), ("[ 1 ]", NotValid), ("""{ "a": {} }""", Valid), ("""{ "a": 1 }""", NotValid) ]),
        ["a reference to a value that is no schema"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/unevaluated#/properties", "maxItems": 1 }""") ],
            Main,
            [ ("[ true ]", Valid), ("[ 1 ]", NotValid), ("[ true, true ]", NotValid) ]),
        ["a reference to $vocabulary of 2020-12"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/schema#/$vocabulary", "type": "string" }""") ],
            Main,
            [ ("\"text\"", Valid), ("1", NotValid) ]),
        ["a reference to $vocabulary of 2019-09"] = new(
            [ (Main, """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "$ref": "https://json-schema.org/draft/2019-09/schema#/$vocabulary", "type": "string" }""") ],
            Main,
            [ ("\"text\"", Valid), ("1", NotValid) ]),
        ["a reference to a boolean of draft-07 that is no schema"] = new(
            [ (Main, """{ "$schema": "http://json-schema.org/draft-07/schema#", "properties": { "a": { "$ref": "http://json-schema.org/draft-07/schema#/default" } }, "type": "object" }""") ],
            Main,
            [ ("""{ "a": 1 }""", Valid), ("1", NotValid) ]),

        // "properties" of meta/validation holds a member "type" whose value is an object, and "type" must be a name or an array.
        ["a reference to a value that is a broken schema"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/validation#/properties" }""") ],
            Main,
            [ ("1", nameof(InvalidSchemaException)), ("1", nameof(InvalidSchemaException)) ]),
        ["a reference to a value that is not an object or a boolean"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/schema#/$id" }""") ],
            Main,
            [ ("1", nameof(UnresolvableReferenceException)) ]),
        ["a $schema that names a value that is no schema"] = new(
            [ (Main, """{ "$schema": "https://json-schema.org/draft/2020-12/schema#/$vocabulary" }""") ],
            Main,
            [ ("1", nameof(InvalidSchemaException)) ]),

        // A document that claims the URI of a built-in meta-schema throws, reached or not.
        ["the retrieval URI of a built-in meta-schema"] = new(
            [ (Draft202012, "true"), (Main, "true") ],
            Main,
            [ ("1", nameof(InvalidSchemaException)), ("1", nameof(InvalidSchemaException)) ]),
        ["the $id of a built-in meta-schema"] = new(
            [ ("https://example.com/other.json", """{ "$id": "https://json-schema.org/draft/2020-12/meta/core", "type": "string" }"""), (Main, "true") ],
            Main,
            [ ("1", nameof(InvalidSchemaException)) ]),
        ["the $id of a built-in meta-schema on an embedded resource"] = new(
            [ (Main, """{ "$defs": { "a": { "$id": "https://json-schema.org/draft/2020-12/meta/content", "type": "string" } } }""") ],
            Main,
            [ ("1", nameof(InvalidSchemaException)) ]),

        // A URI next to the built-in ones, which no built-in meta-schema has.
        ["a retrieval URI under a built-in meta-schema"] = new(
            [ ("https://json-schema.org/draft/2020-12/meta/extra", """{ "type": "string" }"""), (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/extra" }""") ],
            Main,
            [ ("\"text\"", Valid), ("1", NotValid) ]),
        ["no document under a built-in meta-schema"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/extra" }""") ],
            Main,
            [ ("\"text\"", nameof(UnresolvableReferenceException)) ]),

        // A custom meta-schema extends the built-in one through the dynamic scope, so each subschema must have a "title" too.
        // Its "unevaluatedProperties" refuses every keyword the built-in one does not evaluate.
        ["a custom meta-schema of 2020-12 that refuses a subschema"] = new(
            [ StrictMetaSchema202012, (Main, """{ "$schema": "https://example.com/meta/strict", "title": "t", "items": { "type": "string" } }""") ],
            Main,
            [ ("[]", nameof(InvalidSchemaException)) ]),
        ["a custom meta-schema of 2020-12 that refuses an unknown keyword"] = new(
            [ StrictMetaSchema202012, (Main, """{ "$schema": "https://example.com/meta/strict", "title": "t", "unknownKeyword": 1 }""") ],
            Main,
            [ ("[]", nameof(InvalidSchemaException)) ]),
        ["a custom meta-schema of 2020-12 that accepts"] = new(
            [ StrictMetaSchema202012, (Main, """{ "$schema": "https://example.com/meta/strict", "title": "t", "items": { "title": "u", "type": "string" } }""") ],
            Main,
            [ ("[ \"text\" ]", Valid), ("[ 1 ]", NotValid) ]),
        ["a custom meta-schema of 2019-09 that refuses a subschema"] = new(
            [ StrictMetaSchema201909, (Main, """{ "$schema": "https://example.com/meta/strict", "title": "t", "items": { "type": "string" } }""") ],
            Main,
            [ ("[]", nameof(InvalidSchemaException)) ]),

        // A user schema that applies a built-in meta-schema and has an unevaluated keyword of its own.
        ["unevaluatedProperties beside a reference to a built-in meta-schema"] = new(
            [ (Main, """{ "$ref": "https://json-schema.org/draft/2020-12/schema", "unevaluatedProperties": false }""") ],
            Main,
            [ ("""{ "type": "string" }""", Valid), ("""{ "unknownKeyword": 1 }""", NotValid), ("""{ "type": 1 }""", NotValid) ]),
    };

    private static (string RetrievalUri, string SchemaText) StrictMetaSchema202012 => (StrictMetaSchema, """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/meta/strict",
          "$dynamicAnchor": "meta",
          "$ref": "https://json-schema.org/draft/2020-12/schema",
          "required": [ "title" ],
          "unevaluatedProperties": false
        }
        """);

    private static (string RetrievalUri, string SchemaText) StrictMetaSchema201909 => (StrictMetaSchema, """
        {
          "$schema": "https://json-schema.org/draft/2019-09/schema",
          "$id": "https://example.com/meta/strict",
          "$recursiveAnchor": true,
          "$ref": "https://json-schema.org/draft/2019-09/schema",
          "required": [ "title" ],
          "unevaluatedProperties": false
        }
        """);

    public static TheoryData<string> TouchingCaseNames => [.. TouchingCases.Keys];

    /// <summary>
    /// Validators that touch nothing built in, and whose results a change to the built-in meta-schemas would show: a plain schema and
    /// a refused one of each dialect, a schema with keywords no meta-schema evaluates, and the built-in meta-schemas themselves.
    /// </summary>
    private static List<(Validator Validator, string SchemaUri, string Instance, string ExpectedKind)> NewPlainValidators()
    {
        List<(Validator, string, string, string)> plain = [];
        foreach ((Dialect dialect, string metaSchemaUri) in MetaSchemaUris)
        {
            Validator accepted = NewValidator(new ValidatorOptions(), (Main, $$"""{ "$schema": "{{metaSchemaUri}}", "items": { "type": "string" }, "unknownKeyword": 1 }"""));
            plain.Add((accepted, Main, "[ \"text\" ]", Valid));
            plain.Add((accepted, Main, "[ 1 ]", NotValid));
            plain.Add((NewValidator(new ValidatorOptions(), (Main, $$"""{ "$schema": "{{metaSchemaUri}}", "items": 12 }""")), Main, "[]", nameof(InvalidSchemaException)));

            Validator noDocuments = NewValidator(new ValidatorOptions { DefaultDialect = dialect });
            string withoutFragment = metaSchemaUri.TrimEnd('#');
            plain.Add((noDocuments, withoutFragment, """{ "items": { "type": "string" }, "unknownKeyword": 1 }""", Valid));
            plain.Add((noDocuments, withoutFragment, """{ "items": 12 }""", NotValid));
        }

        // No schema was added at this URI, so it names nothing here.
        plain.Add((NewValidator(new ValidatorOptions()), "https://json-schema.org/draft/2020-12/meta/extra", "1", nameof(UnresolvableReferenceException)));

        // The check that a $schema names the root of a schema resource, on a schema inside a built-in meta-schema.
        plain.Add((
            NewValidator(new ValidatorOptions(), (Main, """{ "$schema": "https://json-schema.org/draft/2020-12/meta/validation#/$defs/simpleTypes" }""")),
            Main,
            "1",
            nameof(InvalidSchemaException)));
        return plain;
    }

    private static string[] EvaluateAll(List<(Validator Validator, string SchemaUri, string Instance, string ExpectedKind)> plain)
    {
        string[] outcomes = plain.Select(call => Evaluate(call.Validator, call.SchemaUri, call.Instance)).ToArray();
        Assert.Equal(plain.Select(call => call.ExpectedKind), outcomes.Select(Kind));
        return outcomes;
    }

    private static string[] EvaluateTouchingCase(Validator validator, TouchingCase touching)
    {
        string[] outcomes = touching.Calls.Select(call => Evaluate(validator, touching.SchemaUri, call.Instance)).ToArray();
        Assert.Equal(touching.Calls.Select(call => call.ExpectedKind), outcomes.Select(Kind));
        return outcomes;
    }

    [Theory]
    [MemberData(nameof(TouchingCaseNames))]
    public void A_validator_that_touches_a_built_in_meta_schema_changes_no_other_validator(string name)
    {
        TouchingCase touching = TouchingCases[name];

        // Two sets of validators are made before the touching one. One is evaluated before it and again after it, the other only after it.
        var evaluatedBefore = NewPlainValidators();
        var evaluatedLater = NewPlainValidators();
        string[] plainOutcomes = EvaluateAll(evaluatedBefore);

        Validator first = NewValidator(new ValidatorOptions(), touching.Documents);
        string[] touchingOutcomes = EvaluateTouchingCase(first, touching);

        Assert.Equal(plainOutcomes, EvaluateAll(evaluatedBefore));
        Assert.Equal(plainOutcomes, EvaluateAll(evaluatedLater));
        Assert.Equal(plainOutcomes, EvaluateAll(NewPlainValidators()));

        // The other direction: the plain validators change neither the touching one nor one like it made after them.
        Assert.Equal(touchingOutcomes, EvaluateTouchingCase(first, touching));
        Assert.Equal(touchingOutcomes, EvaluateTouchingCase(NewValidator(new ValidatorOptions(), touching.Documents), touching));
    }

    [Fact]
    public void Validators_that_touch_built_in_meta_schemas_do_not_change_each_other_in_any_order()
    {
        Dictionary<string, string[]> single = TouchingCases.ToDictionary(
            entry => entry.Key,
            entry => EvaluateTouchingCase(NewValidator(new ValidatorOptions(), entry.Value.Documents), entry.Value));

        void EvaluateInOrder(IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                Assert.Equal(single[name], EvaluateTouchingCase(NewValidator(new ValidatorOptions(), TouchingCases[name].Documents), TouchingCases[name]));
            }
        }

        string[] names = [.. TouchingCases.Keys];
        EvaluateInOrder(names.Reverse());
        EvaluateInOrder(names);
        RunTogether(
            () => EvaluateInOrder(names.Concat(names).Concat(names)),
            () => EvaluateInOrder(names.Concat(names).Concat(names).Reverse()));
    }

    [Fact]
    public void Plain_validators_beside_touching_ones_at_the_same_time_give_the_results_they_give_alone()
    {
        string[] plainOutcomes = EvaluateAll(NewPlainValidators());

        RunTogether(
            () =>
            {
                for (int number = 0; number < 10; number++)
                {
                    Assert.Equal(plainOutcomes, EvaluateAll(NewPlainValidators()));
                }
            },
            () =>
            {
                for (int number = 0; number < 10; number++)
                {
                    foreach (TouchingCase touching in TouchingCases.Values)
                    {
                        EvaluateTouchingCase(NewValidator(new ValidatorOptions(), touching.Documents), touching);
                    }
                }
            });
    }

    [Fact]
    public void One_validator_gives_the_same_results_before_and_after_it_reads_a_value_of_a_built_in_meta_schema()
    {
        const string touchingUri = "https://example.com/touching.json";
        const string refusedUri = "https://example.com/refused.json";
        for (int number = 0; number < 20; number++)
        {
            Validator validator = NewValidator(
                new ValidatorOptions(),
                (Main, """{ "type": "string" }"""),
                (refusedUri, """{ "type": 12 }"""),
                (touchingUri, """{ "$ref": "https://json-schema.org/draft/2020-12/meta/unevaluated#/properties" }"""));
            string plainBefore = Evaluate(validator, Main, "1");
            string refusedBefore = Evaluate(validator, refusedUri, "1");
            Assert.Equal(NotValid, Kind(plainBefore));
            Assert.Equal(nameof(InvalidSchemaException), Kind(refusedBefore));

            // The value is read for the first time while another thread uses the same validator, and by both threads.
            void EvaluateEach()
            {
                Assert.Equal(plainBefore, Evaluate(validator, Main, "1"));
                Assert.Equal(NotValid, Kind(Evaluate(validator, touchingUri, "[ 1 ]")));
                Assert.Equal(Valid, Evaluate(validator, touchingUri, "[ true ]"));
                Assert.Equal(refusedBefore, Evaluate(validator, refusedUri, "1"));
                Assert.Equal(plainBefore, Evaluate(validator, Main, "1"));
            }

            RunTogether(EvaluateEach, EvaluateEach);

            // The first call still closes the validator, whatever it did with the built-in meta-schemas.
            Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/late.json"), "true"));
        }
    }

    // The three values of AssertFormat in one process.

    private const string FormatMetaSchema = "https://example.com/meta/format";

    /// <summary>A custom meta-schema that lists the vocabularies the test needs, with the given format vocabulary.</summary>
    private static (string RetrievalUri, string SchemaText) FormatVocabularyMetaSchema(string draft, string formatVocabulary, string value)
    {
        return (FormatMetaSchema, $$"""
            {
              "$schema": "https://json-schema.org/draft/{{draft}}/schema",
              "$id": "{{FormatMetaSchema}}",
              "$vocabulary": {
                "https://json-schema.org/draft/{{draft}}/vocab/core": true,
                "https://json-schema.org/draft/{{draft}}/vocab/applicator": true,
                "https://json-schema.org/draft/{{draft}}/vocab/validation": true,
                "https://json-schema.org/draft/{{draft}}/vocab/{{formatVocabulary}}": {{value}}
              },
              "$ref": "https://json-schema.org/draft/{{draft}}/schema"
            }
            """);
    }

    private static readonly bool?[][] AssertFormatOrders =
    [
        [ true, false, null ],
        [ true, null, false ],
        [ false, true, null ],
        [ false, null, true ],
        [ null, true, false ],
        [ null, false, true ],
    ];

    /// <summary>Makes a validator for each value of the option, in every order, and checks each result twice.</summary>
    private static void AssertEachValueOfAssertFormat(
        (string RetrievalUri, string SchemaText)[] documents, string schemaUri, string instance, bool validWhenTrue, bool validWhenFalse, bool validWhenNotSet)
    {
        foreach (bool?[] order in AssertFormatOrders)
        {
            (bool? Value, Validator Validator)[] validators = order
                .Select(value => (value, NewValidator(new ValidatorOptions { AssertFormat = value }, documents)))
                .ToArray();
            foreach ((bool? value, Validator validator) in validators.Concat(validators.Reverse()))
            {
                bool expected = value switch
                {
                    true => validWhenTrue,
                    false => validWhenFalse,
                    null => validWhenNotSet,
                };
                Assert.Equal(expected ? Valid : NotValid, Kind(Evaluate(validator, schemaUri, instance)));
            }
        }
    }

    // Section 7.2 of the 2020-12 and of the 2019-09 Validation standard. When the option is not set, the format vocabulary of the meta-schema decides.
    [Theory]
    [InlineData("2020-12", null, null, false, true, true)]
    [InlineData("2020-12", "format-annotation", "true", false, true, true)]
    [InlineData("2020-12", "format-assertion", "true", false, false, false)]
    [InlineData("2020-12", "format-assertion", "false", false, false, false)]
    [InlineData("2019-09", null, null, false, true, true)]
    [InlineData("2019-09", "format", "true", false, true, false)]
    [InlineData("2019-09", "format", "false", false, true, true)]
    public void Each_value_of_AssertFormat_gives_its_own_result_in_every_order(
        string draft, string? formatVocabulary, string? value, bool validWhenTrue, bool validWhenFalse, bool validWhenNotSet)
    {
        string metaSchemaUri = formatVocabulary is null ? $"https://json-schema.org/draft/{draft}/schema" : FormatMetaSchema;
        List<(string, string)> documents = [ (Main, $$"""{ "$schema": "{{metaSchemaUri}}", "format": "ipv4" }""") ];
        if (formatVocabulary is not null)
        {
            documents.Add(FormatVocabularyMetaSchema(draft, formatVocabulary, value!));
        }

        AssertEachValueOfAssertFormat([.. documents], Main, "\"not an address\"", validWhenTrue, validWhenFalse, validWhenNotSet);
    }

    // The built-in meta-schemas use "format" themselves. As the schema of an evaluation they follow the option like any other schema:
    // "$id" has the format "uri-reference", and a space is not allowed in one.
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft06)]
    public void A_built_in_meta_schema_as_the_schema_follows_each_value_of_AssertFormat_in_every_order(Dialect dialect)
    {
        const string instance = """{ "$id": "with a space" }""";
        string metaSchemaUri = MetaSchemaUris[dialect].TrimEnd('#');

        AssertEachValueOfAssertFormat([], metaSchemaUri, instance, validWhenTrue: false, validWhenFalse: true, validWhenNotSet: true);
        AssertEachValueOfAssertFormat(
            [ (Main, $$"""{ "$schema": "{{MetaSchemaUris[dialect]}}", "properties": { "a": { "$ref": "{{metaSchemaUri}}" } } }""") ],
            Main,
            $$"""{ "a": {{instance}} }""",
            validWhenTrue: false,
            validWhenFalse: true,
            validWhenNotSet: true);
    }

    // Only an InvalidSchemaException is kept for later calls. InsufficientExecutionStackException depends on the thread, so it is not.
    [Fact]
    public void A_first_call_in_the_process_with_no_stack_left_does_not_stop_a_later_call()
    {
        // A new process, so that the call with no stack left is the one that would make the shared data.
        string[] outcomes = SmallStackEvaluation.Run("no-stack-left", 1);

        Assert.Equal([ typeof(InsufficientExecutionStackException).FullName!, "Valid" ], outcomes);
    }
}
