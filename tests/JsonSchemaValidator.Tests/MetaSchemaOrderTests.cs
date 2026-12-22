using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Which schema a <c>$schema</c> names when more than one added schema could have its URI, through the public API only. The standard
/// leaves this open. The library takes a dialect only from what is already known: a built-in meta-schema, a retrieval URI, or a URI
/// that a resource with a known dialect gives. Of what is left, loops of custom meta-schemas are settled first, and then the
/// resources whose <c>$schema</c> names nothing. Each such resource takes its fallback, which is the dialect of the resource around
/// it, or <c>DefaultDialect</c> for a document root. A loop whose members have different fallbacks is refused.
/// <para>
/// Each case is run in every order of <see cref="Validator.AddSchema(Uri, string)"/> and, where a document has an object with two or
/// more embedded resources, in every order of the members of that object. Sets of documents made at random are added in every order,
/// and every order must give one result. The letter and the number that start the name of a test are a short name for its case.
/// </para>
/// All retrieval URIs are under https://example.org/, the instance is 2 and <c>DefaultDialect</c> is
/// <see cref="Dialect.Draft202012"/>. No test reads exception message text.
/// </summary>
public class MetaSchemaOrderTests
{
    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft07 = "http://json-schema.org/draft-07/schema#";

    private const string Draft03 = "http://json-schema.org/draft-03/schema#";

    private const string Base = "https://example.org/";

    private const string Instance = "2";

    private enum OutcomeKind
    {
        Valid,
        NotValid,
        UnresolvableReference,
        InvalidSchema,
        OtherException,
    }

    /// <summary>One document to add: its retrieval URI is <see cref="Base"/> followed by the name.</summary>
    /// <param name="Name">The last segment of the retrieval URI.</param>
    /// <param name="Text">The schema as JSON text.</param>
    /// <param name="PermutedObject">A JSON pointer to an object whose members are put in every order, or null.</param>
    private sealed record Document(string Name, string Text, string? PermutedObject = null);

    /// <summary>What one <see cref="Validator.Evaluate(Uri, JsonElement)"/> gave.</summary>
    private sealed record Outcome(
        OutcomeKind Kind,
        IReadOnlyList<string> ErrorLocations,
        string? Reference,
        string? RetrievalUri,
        int InvalidSchemaErrorCount,
        string? ExceptionType)
    {
        /// <summary>The outcome kind, and the error locations when it is not valid. Two orders of one set must give the same.</summary>
        public string Key => Kind switch
        {
            OutcomeKind.NotValid => $"not valid at {string.Join(", ", ErrorLocations)}",
            OutcomeKind.OtherException => $"{ExceptionType}",
            _ => Kind.ToString(),
        };

        public string Describe() => Kind switch
        {
            OutcomeKind.Valid => "valid",
            OutcomeKind.NotValid => $"not valid at {string.Join(", ", ErrorLocations)}",
            OutcomeKind.UnresolvableReference => $"UnresolvableReferenceException for '{Reference}'",
            OutcomeKind.InvalidSchema => $"InvalidSchemaException with RetrievalUri '{RetrievalUri}' and {InvalidSchemaErrorCount} errors",
            _ => $"{ExceptionType}",
        };
    }

    private sealed record Expectation(string Description, Func<Outcome, bool> Matches);

    private static Expectation Valid() => new("valid", outcome => outcome.Kind == OutcomeKind.Valid);

    /// <summary>Not valid, with an error unit at the keyword location, at the root of the instance.</summary>
    private static Expectation NotValidAt(string keywordLocation) => new(
        $"not valid with an error unit at '{keywordLocation}'",
        outcome => outcome.Kind == OutcomeKind.NotValid && outcome.ErrorLocations.Contains($"{keywordLocation} @ ''"));

    private static Expectation Unresolvable() => new(
        "UnresolvableReferenceException",
        outcome => outcome.Kind == OutcomeKind.UnresolvableReference);

    private static Expectation UnresolvableFor(string name) => new(
        $"UnresolvableReferenceException for '{Base}{name}'",
        outcome => outcome.Kind == OutcomeKind.UnresolvableReference && outcome.Reference == Base + name);

    private static Expectation Invalid() => new(
        "InvalidSchemaException",
        outcome => outcome.Kind == OutcomeKind.InvalidSchema);

    private static Expectation InvalidWithNoErrors(string document) => new(
        $"InvalidSchemaException with no errors and RetrievalUri '{Base}{document}'",
        outcome => outcome.Kind == OutcomeKind.InvalidSchema && outcome.InvalidSchemaErrorCount == 0 && outcome.RetrievalUri == Base + document);

    /// <summary>
    /// Two schemas that claim one URI. <see cref="InvalidSchemaException"/> has no property that names its cause, so this checks what
    /// the properties can show: no meta-schema errors, and a retrieval URI that is one of the documents that hold the two schemas.
    /// </summary>
    private static Expectation ClaimedTwice(string firstDocument, string secondDocument) => new(
        $"InvalidSchemaException with no errors and RetrievalUri '{Base}{firstDocument}' or '{Base}{secondDocument}', two schemas claim one URI",
        outcome => outcome.Kind == OutcomeKind.InvalidSchema
            && outcome.InvalidSchemaErrorCount == 0
            && (outcome.RetrievalUri == Base + firstDocument || outcome.RetrievalUri == Base + secondDocument));

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(IEnumerable<(string Name, string Text)> documents)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        foreach ((string name, string text) in documents)
        {
            validator.AddSchema(new Uri(Base + name), text);
        }

        return validator;
    }

    private static Outcome Run(IEnumerable<(string Name, string Text)> documents, string evaluated)
    {
        return Evaluate(NewValidator(documents), evaluated);
    }

    private static Outcome Evaluate(Validator validator, string evaluated)
    {
        try
        {
            EvaluationResult result = validator.Evaluate(new Uri(Base + evaluated), Parse(Instance));
            if (result.Valid)
            {
                return new Outcome(OutcomeKind.Valid, [], null, null, 0, null);
            }

            List<string> locations = result.Errors
                .Select(unit => $"{unit.KeywordLocation} @ '{unit.InstanceLocation}'")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
            return new Outcome(OutcomeKind.NotValid, locations, null, null, 0, null);
        }
        catch (UnresolvableReferenceException exception)
        {
            return new Outcome(OutcomeKind.UnresolvableReference, [], exception.Reference, null, 0, null);
        }
        catch (InvalidSchemaException exception)
        {
            return new Outcome(OutcomeKind.InvalidSchema, [], null, exception.RetrievalUri.OriginalString, exception.Errors.Count, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Recorded as an outcome, so a test that expects another outcome fails and shows it.
            return new Outcome(OutcomeKind.OtherException, [], null, null, 0, exception.GetType().Name);
        }
    }

    private static IEnumerable<IReadOnlyList<T>> Permutations<T>(IReadOnlyList<T> items)
    {
        if (items.Count <= 1)
        {
            yield return items;
            yield break;
        }

        for (int index = 0; index < items.Count; index++)
        {
            List<T> rest = [.. items];
            rest.RemoveAt(index);
            foreach (IReadOnlyList<T> tail in Permutations(rest))
            {
                yield return [items[index], .. tail];
            }
        }
    }

    private static JsonObject ObjectAt(JsonObject root, string pointer)
    {
        JsonObject current = root;
        foreach (string token in pointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = current[token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)]!.AsObject();
        }

        return current;
    }

    /// <summary>The text of the document in every order of the members of its permuted object.</summary>
    private static IReadOnlyList<string> MemberOrders(Document document)
    {
        if (document.PermutedObject is null)
        {
            return [document.Text];
        }

        JsonObject original = JsonNode.Parse(document.Text)!.AsObject();
        List<(string Key, string? Value)> members = ObjectAt(original, document.PermutedObject)
            .Select(member => (member.Key, member.Value?.ToJsonString()))
            .ToList();
        List<string> texts = [];
        foreach (IReadOnlyList<(string Key, string? Value)> order in Permutations(members))
        {
            JsonObject copy = JsonNode.Parse(document.Text)!.AsObject();
            JsonObject target = ObjectAt(copy, document.PermutedObject);
            target.Clear();
            foreach ((string key, string? value) in order)
            {
                target.Add(key, value is null ? null : JsonNode.Parse(value));
            }

            texts.Add(copy.ToJsonString());
        }

        return texts;
    }

    private static IEnumerable<IReadOnlyList<(string Name, string Text)>> Arrangements(IReadOnlyList<Document> documents)
    {
        foreach (IReadOnlyList<Document> order in Permutations(documents))
        {
            IEnumerable<IReadOnlyList<(string Name, string Text)>> combinations = [[]];
            foreach (Document document in order)
            {
                IReadOnlyList<string> texts = MemberOrders(document);
                combinations = combinations.SelectMany(prefix => texts.Select(text => (IReadOnlyList<(string Name, string Text)>)[.. prefix, (document.Name, text)])).ToList();
            }

            foreach (IReadOnlyList<(string Name, string Text)> arrangement in combinations)
            {
                yield return arrangement;
            }
        }
    }

    /// <summary>
    /// Adds the documents in every order of adding and every order of the members of their permuted objects, evaluates the instance
    /// against the schema with the retrieval URI or identifier <paramref name="evaluated"/>, and fails with every order whose result is
    /// not the expected one.
    /// </summary>
    private static void AssertEveryOrder(string evaluated, Expectation expected, params Document[] documents)
    {
        int total = 0;
        List<string> failures = [];
        foreach (IReadOnlyList<(string Name, string Text)> arrangement in Arrangements(documents))
        {
            total++;
            Outcome outcome = Run(arrangement, evaluated);
            if (!expected.Matches(outcome))
            {
                failures.Add($"  Added in this order: {string.Join(" ", arrangement.Select(document => $"{document.Name} = {document.Text}"))}{Environment.NewLine}    gave {outcome.Describe()}");
            }
        }

        if (failures.Count > 0)
        {
            Assert.Fail($"Expected {expected.Description} when evaluating {Base}{evaluated}. {failures.Count} of {total} orders gave something else:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
        }
    }

    // K: which of "$id", "id" and "$anchor" gives a schema the URI. An identifier counts only where the dialect of its resource
    // reads it.

    [Fact]
    public void K1_a_chain_of_draft_03_definitions_through_a_plain_name_is_not_valid_at_const_in_every_order()
    {
        AssertEveryOrder(
            "d",
            NotValidAt("/const"),
            new Document("root", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"m","definitions":{"b":{"id":"b#here","$schema":"https://example.org/m"},"m":{"id":"m","$schema":"https://json-schema.org/draft/2020-12/schema"},"d":{"id":"d","$schema":"https://example.org/b#here","const":1,"examples":[1]}}}""", "/definitions"));
    }

    [Fact]
    public void K2_a_schema_whose_meta_schema_is_an_anchor_in_another_document_is_not_valid_at_const_in_every_order()
    {
        AssertEveryOrder(
            "s",
            NotValidAt("/const"),
            new Document("s", """{"$schema":"https://example.org/b#here","id":"m","const":1}"""),
            new Document("p", """{"$defs":{"b":{"$id":"b","$anchor":"here","$schema":"https://example.org/m"},"m":{"$id":"m"}}}""", "/$defs"));
    }

    [Fact]
    public void K3_a_dollar_id_that_draft_03_does_not_read_claims_nothing_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Valid(),
            new Document("s", """{"$schema":"https://example.org/m","$id":"m","const":1}"""),
            new Document("m", """{"$schema":"http://json-schema.org/draft-03/schema#"}"""));
    }

    [Fact]
    public void K4_a_draft_03_root_named_by_its_id_is_the_meta_schema_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "r1",
            Valid(),
            new Document("r0", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"u2","id":"u2"}"""),
            new Document("r1", """{"$schema":"https://example.org/u2","$id":"u2","const":1}"""));
    }

    [Fact]
    public void K5_a_meta_schema_known_from_a_2020_12_document_wins_over_a_loop_of_id_roots_and_is_not_valid_at_const_in_every_order()
    {
        AssertEveryOrder(
            "s",
            NotValidAt("/const"),
            new Document("s", """{"$schema":"https://example.org/a","const":1}"""),
            new Document("x", """{"id":"a","$schema":"https://example.org/b"}"""),
            new Document("y", """{"id":"b","$schema":"https://example.org/a"}"""),
            new Document("b", """{"$defs":{"real":{"$id":"a"}}}"""));
    }

    [Fact]
    public void K6_an_id_beside_a_draft_03_ref_is_not_read_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "y",
            Valid(),
            new Document("x", """{"id":"a","$schema":"https://example.org/b"}"""),
            new Document("y", """{"id":"b","$schema":"https://example.org/a","$ref":"a"}"""),
            new Document("b", """{"$schema":"http://json-schema.org/draft-03/schema#"}"""));
    }

    [Fact]
    public void K7_roots_whose_ids_2020_12_does_not_read_name_nothing_and_u1_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "d",
            UnresolvableFor("u1"),
            new Document("r0", """{"$schema":"https://example.org/u2","id":"u2#n"}"""),
            new Document("r1", """{"$schema":"https://example.org/u1","id":"u2#n"}"""),
            new Document("r2", """{"$schema":"https://example.org/u2","id":"u2"}"""),
            new Document("d", """{"$schema":"https://example.org/u1","const":1}"""));
    }

    [Fact]
    public void K8_an_id_in_a_2020_12_subschema_identifies_nothing_and_u1_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "d",
            UnresolvableFor("u1"),
            new Document("r0", """{"$schema":"https://example.org/u1","id":"u1"}"""),
            new Document("r1", """{"$schema":"https://json-schema.org/draft/2020-12/schema","properties":{"x":{"$schema":"http://json-schema.org/draft-03/schema#","id":"u0"}}}"""),
            new Document("r2", """{"$schema":"https://example.org/u0","id":"u1"}"""),
            new Document("d", """{"$schema":"https://example.org/u1","const":1}"""));
    }

    // H: a "$schema" that leads back to the schema that holds it, or to a schema inside it.

    [Fact]
    public void H1_a_root_that_names_itself_by_its_dollar_id_is_a_loop_of_one_and_is_not_valid_at_const_in_every_order()
    {
        AssertEveryOrder(
            "s",
            NotValidAt("/const"),
            new Document("doc", """{"$id":"https://example.org/meta","$schema":"https://example.org/meta"}"""),
            new Document("s", """{"$schema":"https://example.org/meta","const":1}"""));
    }

    [Fact]
    public void H2_a_meta_schema_found_only_inside_the_schema_itself_throws_invalid_schema_exception()
    {
        AssertEveryOrder(
            "h2",
            Invalid(),
            new Document("h2", """{"$schema":"https://example.org/i","$defs":{"x":{"$id":"i"}}}"""));
    }

    [Fact]
    public void H3_a_root_that_names_itself_only_by_id_names_nothing_and_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Unresolvable(),
            new Document("doc", """{"id":"https://example.org/meta","$schema":"https://example.org/meta"}"""),
            new Document("s", """{"$schema":"https://example.org/meta","const":1}"""));
    }

    [Fact]
    public void H4_a_draft_03_definition_whose_schema_is_named_only_after_its_fallback_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "z",
            Invalid(),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"p","$schema":"https://example.org/b"}}}"""),
            new Document("z", """{"$schema":"https://example.org/p","id":"b","type":["string","object"]}"""));
    }

    // R: loops of custom meta-schemas, and a "$schema" that names nothing.

    [Fact]
    public void R1_a_loop_of_2020_12_roots_settles_a_chain_through_a_draft_03_definition_and_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "a2",
            Valid(),
            new Document("a2", """{"$schema":"https://example.org/u"}"""),
            new Document("b2", """{"$schema":"https://example.org/g","id":"https://example.org/u"}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"g":{"id":"https://example.org/g","$schema":"https://example.org/a2"}}}"""),
            new Document("c", """{"$schema":"https://example.org/d","$id":"https://example.org/u"}"""),
            new Document("d", """{"$schema":"https://example.org/c"}"""));
    }

    [Fact]
    public void R2_a_loop_across_two_dialects_is_refused_and_a_claims_u_twice_in_every_order()
    {
        AssertEveryOrder(
            "d",
            ClaimedTwice("a", "u"),
            new Document("a", """{"$id":"u","$schema":"https://example.org/u"}"""),
            new Document("u", """{"$schema":"https://example.org/p"}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"p","$schema":"https://example.org/a"}}}"""),
            new Document("d", """{"$schema":"https://example.org/a","const":1}"""));
    }

    [Fact]
    public void R3_a_meta_schema_whose_schema_is_missing_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Unresolvable(),
            new Document("s", """{"$schema":"https://example.org/m","const":1}"""),
            new Document("m", """{"$schema":"https://example.org/missing"}"""));
    }

    [Fact]
    public void R4_a_root_whose_schema_names_its_own_anchor_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Invalid(),
            new Document("doc", """{"$id":"https://example.org/meta","$anchor":"here","$schema":"https://example.org/meta#here"}"""),
            new Document("s", """{"$schema":"https://example.org/meta","const":1}"""));
    }

    [Fact]
    public void R5_an_empty_fragment_counts_as_no_fragment_and_two_roots_that_name_each_other_are_not_valid_at_minimum_in_every_order()
    {
        AssertEveryOrder(
            "a",
            NotValidAt("/minimum"),
            new Document("a", """{"$schema":"https://example.org/b#","minimum":5}"""),
            new Document("b", """{"$schema":"https://example.org/a#"}"""));
    }

    [Fact]
    public void R6_a_loop_of_a_draft_03_definition_and_a_2020_12_root_is_refused_in_every_order()
    {
        AssertEveryOrder(
            "z",
            Invalid(),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"https://example.org/p","$schema":"https://example.org/zz"}}}"""),
            new Document("z", """{"$schema":"https://example.org/p","$id":"https://example.org/zz","multipleOf":7}"""));
    }

    [Fact]
    public void R7_a_refused_loop_where_a_root_claims_the_uri_of_a_draft_03_definition_throws_in_every_order()
    {
        AssertEveryOrder(
            "a",
            ClaimedTwice("a", "e"),
            new Document("a", """{"$schema":"https://example.org/u","$id":"https://example.org/u","multipleOf":7}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"y":{"id":"https://example.org/u","$schema":"https://example.org/a"}}}"""));
    }

    [Fact]
    public void R8_only_the_root_whose_dollar_id_gives_u_is_in_the_loop_and_the_schema_is_not_valid_at_multiple_of_in_every_order()
    {
        AssertEveryOrder(
            "a",
            NotValidAt("/multipleOf"),
            new Document("a", """{"$schema":"https://example.org/u","multipleOf":7}"""),
            new Document("y1", """{"$schema":"https://example.org/a","$id":"https://example.org/u"}"""),
            new Document("y2", """{"$schema":"https://example.org/zg","id":"https://example.org/u"}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"g":{"id":"https://example.org/zg","$schema":"https://example.org/a"}}}"""));
    }

    [Fact]
    public void R9_a_draft_03_id_inside_a_resource_of_a_fallback_document_claims_s_twice_in_every_order()
    {
        AssertEveryOrder(
            "s",
            ClaimedTwice("s", "other"),
            new Document("m", """{"$schema":"http://json-schema.org/draft-03/schema#"}"""),
            new Document("s", """{"$schema":"https://example.org/m","const":1}"""),
            new Document("other", """{"$schema":"https://example.org/missing","$defs":{"b":{"$id":"b","$schema":"https://example.org/m","properties":{"q":{"id":"s"}}}}}"""));
    }

    // S: what a schema claims and holds once its dialect and its vocabularies are known, from its meta-schema or as its fallback.

    [Fact]
    public void S1_a_meta_schema_kept_in_the_defs_of_a_root_that_names_itself_is_not_valid_at_multiple_of_in_every_order()
    {
        AssertEveryOrder(
            "w",
            NotValidAt("/multipleOf"),
            new Document("a", """{"$schema":"https://example.org/l","$id":"https://example.org/l","$defs":{"k":{"$id":"https://example.org/k"}}}"""),
            new Document("w", """{"$schema":"https://example.org/k","multipleOf":7}"""));
    }

    [Fact]
    public void S2_a_draft_03_root_with_a_dollar_id_does_not_give_x_and_the_schema_is_not_valid_at_multiple_of_in_every_order()
    {
        AssertEveryOrder(
            "z",
            NotValidAt("/multipleOf"),
            new Document("a", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"https://example.org/x"}"""),
            new Document("t", """{"$schema":"https://example.org/x","$id":"https://example.org/x"}"""),
            new Document("z", """{"$schema":"https://example.org/x","multipleOf":7}"""));
    }

    [Fact]
    public void S3_a_schema_that_names_x_only_through_ids_no_dialect_reads_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "z",
            Unresolvable(),
            new Document("a", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"https://example.org/x"}"""),
            new Document("z", """{"$schema":"https://example.org/x","definitions":{"k":{"id":"https://example.org/x"}},"multipleOf":7}"""));
    }

    [Fact]
    public void S4_a_schema_that_takes_its_fallback_claims_t_twice_in_every_order()
    {
        AssertEveryOrder(
            "t",
            ClaimedTwice("s", "t"),
            new Document("m", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"u"}"""),
            new Document("s", """{"$schema":"https://example.org/u","$id":"t"}"""),
            new Document("t", """{}"""));
    }

    [Fact]
    public void S5_a_definition_reads_the_dialect_its_own_meta_schema_gives_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "t",
            Valid(),
            new Document("z", """{"$schema":"https://example.org/z","id":"m","$defs":{"a":{"$id":"a","$schema":"https://example.org/m"}},"properties":{"m":{"$id":"m","$schema":"http://json-schema.org/draft-03/schema#"}}}""", ""),
            new Document("t", """{"$schema":"https://example.org/a","const":1}"""));
    }

    [Fact]
    public void S6_a_meta_schema_with_core_only_makes_properties_no_keyword_and_s_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Valid(),
            new Document("s", """{}"""),
            new Document("m", """{"$schema":"https://example.org/missing","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true}}"""),
            new Document("t", """{"$schema":"https://example.org/m","properties":{"x":{"$id":"s"}}}"""));
    }

    [Fact]
    public void S7_a_draft_03_definition_that_learns_2020_12_does_not_read_an_inner_id_and_s_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Valid(),
            new Document("s", """{}"""),
            new Document("m", """{"$schema":"https://example.org/missing"}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"t":{"id":"t","$schema":"https://example.org/m","properties":{"x":{"id":"s"}}}}}"""));
    }

    // T: meta-schemas that name themselves or each other, and meta-schemas kept inside another schema.

    [Fact]
    public void T1_a_meta_schema_with_core_only_in_a_root_that_names_itself_makes_the_schema_valid_in_every_order()
    {
        AssertEveryOrder(
            "w",
            Valid(),
            new Document("a", """{"$schema":"https://example.org/a","$defs":{"k":{"$id":"https://example.org/k","$schema":"https://json-schema.org/draft/2020-12/schema","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true}}}}"""),
            new Document("w", """{"$schema":"https://example.org/k","const":1}"""));
    }

    [Fact]
    public void T2_two_documents_that_each_name_a_resource_inside_the_other_throw_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "a",
            Invalid(),
            new Document("a", """{"$schema":"https://example.org/mb","properties":{"x":{"$id":"ma","$schema":"https://json-schema.org/draft/2020-12/schema"}}}"""),
            new Document("b", """{"$schema":"https://example.org/ma","properties":{"y":{"$id":"mb","$schema":"https://json-schema.org/draft/2020-12/schema"}}}"""));
    }

    [Fact]
    public void T3_an_anchor_of_a_meta_schema_that_names_itself_is_followed_and_is_not_valid_at_const_in_every_order()
    {
        AssertEveryOrder(
            "s",
            NotValidAt("/const"),
            new Document("m", """{"$schema":"https://example.org/m","$anchor":"here"}"""),
            new Document("s", """{"$schema":"https://example.org/m#here","const":1}"""));
    }

    [Fact]
    public void T4_an_anchor_of_a_core_only_meta_schema_that_names_itself_makes_properties_no_keyword_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Valid(),
            new Document("m", """{"$schema":"https://example.org/m","$anchor":"here","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true}}"""),
            new Document("t", """{"$schema":"https://example.org/m#here","properties":{"x":{"$id":"s"}}}"""),
            new Document("s", """{}"""));
    }

    [Fact]
    public void T5_a_definition_whose_meta_schema_is_inside_itself_throws_invalid_schema_exception()
    {
        AssertEveryOrder(
            "d",
            Invalid(),
            new Document("d", """{"$defs":{"r":{"$id":"r","$schema":"https://example.org/i","$defs":{"i":{"$id":"i","$schema":"https://json-schema.org/draft/2020-12/schema"}}}}}"""));
    }

    [Fact]
    public void T6_a_2019_09_definition_that_uses_a_meta_schema_that_names_itself_is_not_valid_at_multiple_of_in_every_order()
    {
        AssertEveryOrder(
            "t",
            NotValidAt("/multipleOf"),
            new Document("m", """{"$schema":"https://example.org/m","$id":"https://example.org/m"}"""),
            new Document("e", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$defs":{"t":{"$id":"https://example.org/t","$schema":"https://example.org/m","multipleOf":7}}}"""));
    }

    [Fact]
    public void T7_a_meta_schema_that_names_itself_by_its_dollar_id_gives_its_vocabularies_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "t",
            Valid(),
            new Document("mdoc", """{"$schema":"https://example.org/m","$id":"https://example.org/m","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true,"https://json-schema.org/draft/2020-12/vocab/applicator":true}}"""),
            new Document("e", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$defs":{"t":{"$id":"https://example.org/t","$schema":"https://example.org/m","multipleOf":7}}}"""));
    }

    [Fact]
    public void T8_a_meta_schema_with_vocabularies_kept_in_a_root_that_names_itself_makes_the_schema_valid_in_every_order()
    {
        AssertEveryOrder(
            "w",
            Valid(),
            new Document("a", """{"$schema":"https://example.org/l","$id":"https://example.org/l","$defs":{"k":{"$id":"https://example.org/k","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true,"https://json-schema.org/draft/2020-12/vocab/applicator":true}}}}"""),
            new Document("w", """{"$schema":"https://example.org/k","multipleOf":7}"""));
    }

    [Fact]
    public void T9_a_draft_03_definition_that_uses_a_2020_12_definition_that_names_itself_is_not_valid_at_minimum_in_every_order()
    {
        AssertEveryOrder(
            "t",
            NotValidAt("/minimum"),
            new Document("p", """{"$defs":{"m":{"$id":"https://example.org/m","$schema":"https://example.org/m"}}}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"t":{"id":"https://example.org/t","$schema":"https://example.org/m","minimum":5}}}"""));
    }

    [Fact]
    public void T10_three_roots_that_name_each_other_by_their_dollar_ids_are_not_valid_at_multiple_of_in_every_order()
    {
        AssertEveryOrder(
            "s",
            NotValidAt("/multipleOf"),
            new Document("d1", """{"$schema":"https://example.org/m2","$id":"https://example.org/m1"}"""),
            new Document("d2", """{"$schema":"https://example.org/m3","$id":"https://example.org/m2"}"""),
            new Document("d3", """{"$schema":"https://example.org/m1","$id":"https://example.org/m3"}"""),
            new Document("s", """{"$schema":"https://example.org/m1","multipleOf":7}"""));
    }

    // N: a "$schema" whose URI is given by two schemas, only by a schema inside the one that holds it, or by none.

    [Fact]
    public void N1_a_known_uri_names_the_draft_03_definition_and_not_the_root_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "a",
            Valid(),
            new Document("a", """{"$schema":"https://example.org/x","$id":"https://example.org/x","multipleOf":7}"""),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"y":{"id":"https://example.org/x","$schema":"https://example.org/q"},"q":{"id":"https://example.org/q","$schema":"https://example.org/q"}}}""", "/definitions"));
    }

    [Fact]
    public void N2_a_root_whose_meta_schema_is_found_only_inside_itself_through_an_id_2020_12_does_not_read_throws_invalid_schema_exception()
    {
        AssertEveryOrder(
            "b",
            Invalid(),
            new Document("b", """{"$schema":"https://example.org/u","id":"https://example.org/u","$defs":{"m":{"$schema":"https://json-schema.org/draft/2020-12/schema","$id":"https://example.org/u"}},"multipleOf":7}"""));
    }

    [Fact]
    public void N3_a_draft_03_definition_that_names_itself_is_the_meta_schema_and_the_schema_is_valid_in_every_order()
    {
        AssertEveryOrder(
            "a",
            Valid(),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"p","$schema":"https://example.org/p"}}}"""),
            new Document("a", """{"$schema":"https://example.org/p","$id":"p","const":1}"""));
    }

    [Fact]
    public void N4_two_resources_that_take_their_fallbacks_together_claim_s_twice_in_every_order()
    {
        AssertEveryOrder(
            "s",
            ClaimedTwice("t", "s"),
            new Document("e", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"p","$schema":"https://example.org/missing"}}}"""),
            new Document("b", """{"$schema":"https://example.org/p","id":"u"}"""),
            new Document("t", """{"$schema":"https://example.org/u","$id":"s"}"""),
            new Document("s", """{}"""));
    }

    // The refusal of a comes before any reference inside its meta-schema k is followed. So the exception is InvalidSchemaException
    // with no errors and the retrieval URI of a, and not the UnresolvableReferenceException of the reference in k.
    [Fact]
    public void N5_a_meta_schema_inside_the_schema_beside_a_reference_that_names_nothing_throws_invalid_schema_exception()
    {
        AssertEveryOrder(
            "a",
            InvalidWithNoErrors("a"),
            new Document("a", """{"$schema":"https://example.org/k","$defs":{"k":{"$id":"k","$ref":"missing"}}}"""));
    }

    // V: a "$schema" with a fragment, a "$schema" that names nothing, and a refused meta-schema with a reference that names nothing.

    [Fact]
    public void V1_a_meta_schema_that_is_not_the_root_of_a_resource_makes_m_take_its_fallback_and_s_is_valid_in_every_order()
    {
        Document[] documents =
        [
            new Document("s", """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"x":{}}}"""),
            new Document("m", """{"$schema":"https://example.org/s#/definitions/x","$defs":{"k":{"$id":"k","$schema":"http://json-schema.org/draft-03/schema#"}}}"""),
            new Document("t", """{"$schema":"https://example.org/k","$id":"s"}"""),
        ];
        AssertEveryOrder("s", Valid(), documents);
        AssertEveryOrder("m", Invalid(), documents);
        AssertEveryOrder("t", Invalid(), documents);
    }

    [Fact]
    public void V2_a_draft_07_definition_inside_a_fallback_document_makes_an_items_schema_claim_s_twice_in_every_order()
    {
        AssertEveryOrder(
            "s",
            ClaimedTwice("s", "p"),
            new Document("s", """{}"""),
            new Document("p", """{"$schema":"https://example.org/p#here","$anchor":"here","$defs":{"m":{"$id":"m","$schema":"http://json-schema.org/draft-07/schema#"},"q":{"$id":"q","$schema":"https://example.org/m","items":[{"$id":"s"}]}}}"""));
    }

    [Fact]
    public void V3_a_definition_whose_schema_names_nothing_is_unresolvable_for_missing()
    {
        AssertEveryOrder(
            "d",
            UnresolvableFor("missing"),
            new Document("d", """{"$defs":{"p":{"$id":"p","$schema":"https://example.org/missing","$defs":{"k":{"$id":"k","$schema":"https://example.org/k"}}}}}"""));
    }

    [Fact]
    public void V4_two_schemas_with_fragments_that_are_not_empty_take_their_fallbacks_and_t_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "t",
            Invalid(),
            new Document("m", """{"$schema":"https://example.org/m#%FF","$anchor":"here"}"""),
            new Document("t", """{"$schema":"https://example.org/m#here"}"""));
    }

    [Fact]
    public void V5_a_refused_meta_schema_whose_reference_names_nothing_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Invalid(),
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/d#/$defs/t"},"t":{"$id":"t","$schema":"https://example.org/p","$ref":"missing"}}}""", "/$defs"),
            new Document("e", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$defs":{"p":{"$id":"p","$schema":"https://example.org/t"}}}"""));
    }

    [Fact]
    public void V6_a_core_only_meta_schema_that_names_a_resource_of_its_own_document_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Invalid(),
            new Document("d", """{"$defs":{"m":{"$id":"m","$schema":"https://example.org/d#/~2","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true}},"x":{"$id":"x","$schema":"https://example.org/leaf"}}}""", "/$defs"),
            new Document("t", """{"$schema":"https://example.org/d#/$defs/m","properties":{"k":{"$id":"leaf"}}}"""));
    }

    [Fact]
    public void V7_a_core_only_meta_schema_kept_in_the_defs_of_a_definition_makes_the_schema_valid_in_every_order()
    {
        AssertEveryOrder(
            "s",
            Valid(),
            new Document("d", """{"$defs":{"r":{"$id":"r","$schema":"https://example.org/r","$defs":{"k":{"$id":"k","$schema":"https://example.org/k","$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true}}}}}}"""),
            new Document("s", """{"$schema":"https://example.org/d#/$defs/r/$defs/k","const":1}"""));
    }

    [Fact]
    public void V8_a_meta_schema_whose_reference_reaches_a_refused_resource_with_a_reference_that_names_nothing_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Invalid(),
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/m"},"m":{"$id":"m","$ref":"t"},"t":{"$id":"t","$schema":"https://example.org/p","$ref":"missing"}}}""", "/$defs"),
            new Document("e", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$defs":{"p":{"$id":"p","$schema":"https://example.org/t"}}}"""));
    }

    [Fact]
    public void V9_a_meta_schema_whose_reference_reaches_a_resource_whose_meta_schema_is_inside_itself_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Invalid(),
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/m"},"m":{"$id":"m","$ref":"t"},"t":{"$id":"t","$schema":"https://example.org/q","$ref":"missing","$defs":{"x":{"$id":"q"}}}}}""", "/$defs"));
    }

    [Fact]
    public void V10_a_refused_resource_reached_through_the_meta_schema_of_another_document_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "h",
            Invalid(),
            new Document("h", """{"properties":{"p1":{"$ref":"https://example.org/x1"},"p2":{"$ref":"https://example.org/k#/$defs/a"}}}""", "/properties"),
            new Document("d", """{"$defs":{"x1":{"$id":"https://example.org/x1"},"t":{"$id":"t","$schema":"https://example.org/q","$ref":"missing","$defs":{"x":{"$id":"q"}}}}}"""),
            new Document("k", """{"$defs":{"a":{"$id":"https://example.org/a","$schema":"https://example.org/g"}}}"""),
            new Document("g", """{"$id":"https://example.org/g","$ref":"https://example.org/t"}"""));
    }

    [Fact]
    public void V11_a_refused_meta_schema_with_a_reference_that_names_nothing_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "t",
            Invalid(),
            new Document("m", """{"$schema":"https://example.org/q","$ref":"https://example.org/missing","$defs":{"x":{"$id":"https://example.org/q"}}}"""),
            new Document("t", """{"$schema":"https://example.org/m"}"""));
    }

    // Sets of documents made at random. Each set is added in every order, and each of its documents is evaluated in a new validator
    // for each order. Every order must give the same outcome kind, and the same error locations when it is not valid.

    private const int RandomSeed = 20261219;

    private const int RandomSetCount = 300;

    private static readonly string[] Names = ["a", "b", "m", "u", "x"];

    private static readonly string[] BuiltInMetaSchemas = [Draft202012, Draft201909, Draft07, Draft03];

    private static readonly string[] Constraints = ["\"const\":1", "\"multipleOf\":7", "\"minimum\":5", "\"divisibleBy\":7", "\"type\":\"string\""];

    private static readonly string[] Containers = ["$defs", "definitions", "properties"];

    private static T Pick<T>(Random random, IReadOnlyList<T> items) => items[random.Next(items.Count)];

    private static string CustomMetaSchema(Random random, string name)
    {
        return Base + name + (random.Next(5) == 0 ? "#" : string.Empty);
    }

    private static string RandomRoot(Random random, string ownName)
    {
        JsonObject root = [];
        int identifierChoice = random.Next(10);
        string identifierName = Pick(random, Names);
        int schemaChoice = random.Next(20);
        if (schemaChoice is >= 3 and <= 4)
        {
            root["$schema"] = Draft202012;
        }
        else if (schemaChoice == 5)
        {
            root["$schema"] = Draft201909;
        }
        else if (schemaChoice == 6)
        {
            root["$schema"] = Draft07;
        }
        else if (schemaChoice is >= 7 and <= 8)
        {
            root["$schema"] = Draft03;
        }
        else if (schemaChoice is >= 9 and <= 11)
        {
            // A root that names itself, by its retrieval URI or by the name its identifier gives.
            root["$schema"] = CustomMetaSchema(random, random.Next(2) == 0 ? ownName : identifierName);
        }
        else if (schemaChoice >= 12)
        {
            root["$schema"] = CustomMetaSchema(random, Pick(random, Names));
        }

        // Identifier keywords are drawn apart from the dialect, so a root settled by a built-in meta-schema can carry the other
        // dialect's identifier keyword.
        if (identifierChoice is >= 2 and <= 5 or 9)
        {
            root["$id"] = identifierName;
        }

        if (identifierChoice is >= 6 and <= 9)
        {
            root["id"] = identifierChoice == 9 ? Pick(random, Names) : identifierName;
        }

        if (random.Next(10) == 0)
        {
            root["$vocabulary"] = new JsonObject { ["https://json-schema.org/draft/2020-12/vocab/core"] = true };
        }

        int embeddedCount = random.Next(3);
        for (int index = 0; index < embeddedCount; index++)
        {
            string container = Pick(random, Containers);
            if (root[container] is not JsonObject members)
            {
                members = [];
                root[container] = members;
            }

            JsonObject embedded = [];
            embedded[random.Next(2) == 0 ? "$id" : "id"] = Pick(random, Names);
            int embeddedSchemaChoice = random.Next(4);
            if (embeddedSchemaChoice == 1)
            {
                embedded["$schema"] = Pick(random, BuiltInMetaSchemas);
            }
            else if (embeddedSchemaChoice >= 2)
            {
                embedded["$schema"] = CustomMetaSchema(random, Pick(random, Names));
            }

            if (random.Next(2) == 0)
            {
                AddConstraint(random, embedded);
            }

            members["r" + index] = embedded;
        }

        if (random.Next(3) != 0)
        {
            AddConstraint(random, root);
        }

        return root.ToJsonString();
    }

    private static void AddConstraint(Random random, JsonObject schema)
    {
        JsonObject constraint = JsonNode.Parse("{" + Pick(random, Constraints) + "}")!.AsObject();
        foreach (KeyValuePair<string, JsonNode?> member in constraint.ToList())
        {
            constraint.Remove(member.Key);
            schema[member.Key] = member.Value;
        }
    }

    private static Document[] RandomSet(Random random)
    {
        int count = random.Next(2, 5);
        List<string> names = [.. Names];
        for (int index = names.Count - 1; index > 0; index--)
        {
            int other = random.Next(index + 1);
            (names[index], names[other]) = (names[other], names[index]);
        }

        return names.Take(count).Select(name => new Document(name, RandomRoot(random, name))).ToArray();
    }

    [Fact]
    public void Every_order_of_adding_a_set_of_documents_made_at_random_gives_one_result()
    {
        Random random = new(RandomSeed);
        int differing = 0;
        StringBuilder report = new();
        for (int set = 0; set < RandomSetCount; set++)
        {
            Document[] documents = RandomSet(random);
            string? firstOrder = null;
            string? firstResults = null;
            foreach (IReadOnlyList<Document> order in Permutations(documents))
            {
                // One validator for each order. Each document of the set is evaluated in it, in the order the set was made.
                Validator validator = NewValidator(order.Select(document => (document.Name, document.Text)));
                string results = string.Join(
                    "; ",
                    documents.Select(document => $"{document.Name}: {Evaluate(validator, document.Name).Key}"));
                string orderText = string.Join(" ", order.Select(document => document.Name));
                if (firstResults is null)
                {
                    firstOrder = orderText;
                    firstResults = results;
                }
                else if (results != firstResults)
                {
                    differing++;
                    if (differing <= 10)
                    {
                        report.AppendLine($"Set {set}:");
                        foreach (Document document in documents)
                        {
                            report.AppendLine($"  {Base}{document.Name} = {document.Text}");
                        }

                        report.AppendLine($"  Added in the order {firstOrder}: {firstResults}");
                        report.AppendLine($"  Added in the order {orderText}: {results}");
                    }

                    break;
                }
            }
        }

        if (differing > 0)
        {
            Assert.Fail($"{differing} of {RandomSetCount} sets made at random with seed {RandomSeed} give more than one result. The first {Math.Min(differing, 10)}:{Environment.NewLine}{report}");
        }
    }
}
