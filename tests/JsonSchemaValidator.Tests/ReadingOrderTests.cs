using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The order in which the library reads schemas, and when it refuses a schema resource, through the public API only.
/// <para>
/// The library reads the added documents in the ordinal order of their normalized retrieval URIs, and the members of an object of
/// schemas, such as <c>properties</c>, in the ordinal order of their names. So a set of documents gives one result in every order
/// of the calls to <see cref="Validator.AddSchema(Uri, string)"/> and every order of the members of every object.
/// </para>
/// <para>
/// A refused resource is one whose dialect cannot be settled: it is in a loop of custom meta-schemas across two dialects, or its
/// <c>$schema</c> names a resource that becomes known only after the resource has been read by the dialect it falls back to. From
/// the evaluated schema the library walks through subschemas and references. When it first comes to a document that holds a refused
/// resource it throws <see cref="InvalidSchemaException"/>, before it follows any reference in that document.
/// </para>
/// <para>
/// The names W1 to W40 are short names for the sets of documents in this file. Other tests use sets made at random with a fixed
/// seed. All retrieval URIs are under https://example.org/, the instance is 2 and
/// <c>DefaultDialect</c> is <see cref="Dialect.Draft202012"/>. A result is valid, not valid with a set of error locations, or the
/// type of the exception. No test reads exception message text or the order of output units, because the library does not promise
/// them.
/// </para>
/// </summary>
public class ReadingOrderTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper output = output;

    private const string Base = "https://example.org/";

    private const string Instance = "2";

    private const string Draft03 = "http://json-schema.org/draft-03/schema#";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    /// <summary>The most arrangements one set runs. Above it, member orders are sampled with a fixed seed.</summary>
    private const int ArrangementLimit = 5000;

    private const int MemberOrderSeed = 20261219;

    /// <summary>A refused resource: its $schema names a resource that is found only inside it. It also has a reference that names nothing.</summary>
    private const string RefusedShape = """{"$id":"t","$schema":"https://example.org/q","$ref":"missing","$defs":{"x":{"$id":"q"}}}""";

    private const string Valid = "valid";

    private const string InvalidSchema = nameof(InvalidSchemaException);

    private const string Unresolvable = nameof(UnresolvableReferenceException);

    /// <summary>One document to add: its retrieval URI is <see cref="Base"/> followed by the name.</summary>
    private sealed record Document(string Name, string Text);

    /// <summary>One way to add a set: the documents in the order of the calls to AddSchema, each with its text as written for this arrangement.</summary>
    private sealed record Arrangement(IReadOnlyList<Document> Documents)
    {
        public string Describe() => string.Join(
            Environment.NewLine,
            Documents.Select(document => $"      AddSchema({Base}{document.Name}, {document.Text})"));
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Adds the documents in the arrangement's order to a new validator and evaluates the instance against
    /// <see cref="Base"/> followed by <paramref name="evaluated"/>. The result is "valid", "not valid at" and the sorted set of error
    /// locations, or the type name of the exception.
    /// </summary>
    private static string Run(Arrangement arrangement, string evaluated)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        try
        {
            foreach (Document document in arrangement.Documents)
            {
                validator.AddSchema(new Uri(Base + document.Name), document.Text);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return $"AddSchema threw {exception.GetType().Name}";
        }

        try
        {
            EvaluationResult result = validator.Evaluate(new Uri(Base + evaluated), Parse(Instance));
            if (result.Valid)
            {
                return Valid;
            }

            IEnumerable<string> locations = result.Errors
                .Select(unit => $"{unit.KeywordLocation} @ '{unit.InstanceLocation}'")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);
            return $"not valid at {string.Join(", ", locations)}";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Recorded as a result, so a test that expects another result fails and shows it.
            return exception.GetType().Name;
        }
    }

    // Orders.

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

    private static IEnumerable<IReadOnlyList<T>> Cartesian<T>(IReadOnlyList<IReadOnlyList<T>> lists)
    {
        IEnumerable<IReadOnlyList<T>> combinations = [[]];
        foreach (IReadOnlyList<T> list in lists)
        {
            IEnumerable<IReadOnlyList<T>> previous = combinations;
            combinations = previous.SelectMany(prefix => list.Select(item => (IReadOnlyList<T>)[.. prefix, item])).ToList();
        }

        return combinations;
    }

    private static double Factorial(int count)
    {
        double product = 1;
        for (int factor = 2; factor <= count; factor++)
        {
            product *= factor;
        }

        return product;
    }

    /// <summary>How many texts a JSON value has when the members of every object, at every depth, are put in every order.</summary>
    private static double MemberOrderCount(JsonNode? node) => node switch
    {
        JsonObject members => members.Aggregate(Factorial(members.Count), (product, member) => product * MemberOrderCount(member.Value)),
        JsonArray items => items.Aggregate(1.0, (product, item) => product * MemberOrderCount(item)),
        _ => 1,
    };

    private static string MemberName(string name) => JsonSerializer.Serialize(name);

    /// <summary>Every text of a JSON value, with the members of every object at every depth in every order. Arrays keep their order.</summary>
    private static IReadOnlyList<string> AllMemberOrders(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject members:
            {
                List<(string Name, IReadOnlyList<string> Texts)> entries = members
                    .Select(member => (MemberName(member.Key), AllMemberOrders(member.Value)))
                    .ToList();
                List<string> texts = [];
                foreach (IReadOnlyList<(string Name, IReadOnlyList<string> Texts)> order in Permutations(entries))
                {
                    foreach (IReadOnlyList<string> values in Cartesian(order.Select(entry => entry.Texts).ToList()))
                    {
                        texts.Add("{" + string.Join(",", order.Select((entry, index) => entry.Name + ":" + values[index])) + "}");
                    }
                }

                return texts;
            }

            case JsonArray items:
            {
                List<IReadOnlyList<string>> itemTexts = items.Select(AllMemberOrders).ToList();
                return Cartesian(itemTexts).Select(values => "[" + string.Join(",", values) + "]").ToList();
            }

            default:
                return [node is null ? "null" : node.ToJsonString()];
        }
    }

    private enum MemberOrder
    {
        AsWritten,
        Ordinal,
        ReverseOrdinal,
        Shuffled,
    }

    /// <summary>One text of a JSON value, with the members of every object at every depth in the given order.</summary>
    private static string WriteInOrder(JsonNode? node, MemberOrder order, Random random)
    {
        switch (node)
        {
            case JsonObject members:
            {
                List<KeyValuePair<string, JsonNode?>> entries = [.. members];
                switch (order)
                {
                    case MemberOrder.Ordinal:
                        entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.Key, right.Key));
                        break;
                    case MemberOrder.ReverseOrdinal:
                        entries.Sort((left, right) => StringComparer.Ordinal.Compare(right.Key, left.Key));
                        break;
                    case MemberOrder.Shuffled:
                        for (int index = entries.Count - 1; index > 0; index--)
                        {
                            int other = random.Next(index + 1);
                            (entries[index], entries[other]) = (entries[other], entries[index]);
                        }

                        break;
                }

                return "{" + string.Join(",", entries.Select(entry => MemberName(entry.Key) + ":" + WriteInOrder(entry.Value, order, random))) + "}";
            }

            case JsonArray items:
                return "[" + string.Join(",", items.Select(item => WriteInOrder(item, order, random))) + "]";

            default:
                return node is null ? "null" : node.ToJsonString();
        }
    }

    /// <summary>
    /// Every way to write the set with the members of every object in every order: one list of texts per way, in the order of
    /// <paramref name="documents"/>. When there are more than <paramref name="limit"/> ways, a fixed-seed sample of
    /// <paramref name="limit"/> ways: the texts as written, all members in ordinal order, all in reverse ordinal order, and the rest
    /// shuffled at random.
    /// </summary>
    private static IReadOnlyList<IReadOnlyList<string>> MemberArrangements(IReadOnlyList<Document> documents, int limit, Random random)
    {
        List<JsonNode?> nodes = documents.Select(document => JsonNode.Parse(document.Text)).ToList();
        double total = nodes.Aggregate(1.0, (product, node) => product * MemberOrderCount(node));
        if (total <= limit)
        {
            return Cartesian(nodes.Select(AllMemberOrders).ToList()).ToList();
        }

        List<IReadOnlyList<string>> sample = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        MemberOrder[] fixedOrders = [MemberOrder.AsWritten, MemberOrder.Ordinal, MemberOrder.ReverseOrdinal];
        for (int attempt = 0; sample.Count < limit && attempt < limit * 4; attempt++)
        {
            MemberOrder order = attempt < fixedOrders.Length ? fixedOrders[attempt] : MemberOrder.Shuffled;
            List<string> texts = nodes.Select(node => WriteInOrder(node, order, random)).ToList();
            if (seen.Add(string.Join("\u0000", texts)))
            {
                sample.Add(texts);
            }
        }

        return sample;
    }

    /// <summary>
    /// Every order of the calls to AddSchema crossed with the member arrangements of the set. The number of member arrangements is
    /// <paramref name="memberLimit"/> at most.
    /// </summary>
    private static IReadOnlyList<Arrangement> Arrangements(IReadOnlyList<Document> documents, int memberLimit, Random random)
    {
        IReadOnlyList<IReadOnlyList<string>> memberArrangements = MemberArrangements(documents, memberLimit, random);
        int[] indexes = Enumerable.Range(0, documents.Count).ToArray();
        List<Arrangement> arrangements = [];
        foreach (IReadOnlyList<int> order in Permutations(indexes))
        {
            foreach (IReadOnlyList<string> texts in memberArrangements)
            {
                arrangements.Add(new Arrangement(order.Select(index => new Document(documents[index].Name, texts[index])).ToList()));
            }
        }

        return arrangements;
    }

    /// <summary>
    /// Every order of the calls to AddSchema, each paired with one member arrangement of the set, taken in turn, so that every
    /// order of the calls and every member arrangement is run at least once. There are as many arrangements as the larger of the two
    /// numbers. The sets made at random use this, to stay fast: a run of one validator takes about a millisecond.
    /// </summary>
    private static IReadOnlyList<Arrangement> PairedArrangements(IReadOnlyList<Document> documents, int memberLimit, Random random)
    {
        IReadOnlyList<IReadOnlyList<string>> memberArrangements = MemberArrangements(documents, memberLimit, random);
        List<IReadOnlyList<int>> orders = Permutations(Enumerable.Range(0, documents.Count).ToArray()).ToList();
        int count = Math.Max(orders.Count, memberArrangements.Count);
        List<Arrangement> arrangements = [];
        for (int index = 0; index < count; index++)
        {
            IReadOnlyList<int> order = orders[index % orders.Count];
            IReadOnlyList<string> texts = memberArrangements[index % memberArrangements.Count];
            arrangements.Add(new Arrangement(order.Select(position => new Document(documents[position].Name, texts[position])).ToList()));
        }

        return arrangements;
    }

    private static int DocumentOrderCount(int documentCount) => (int)Factorial(documentCount);

    /// <summary>
    /// Runs every arrangement, each in its own validator. The results are in the order of the arrangements. It runs on one thread,
    /// so that the timing tests of other classes, which run at the same time, are not starved.
    /// </summary>
    private static string[] RunAll(IReadOnlyList<Arrangement> arrangements, string evaluated)
    {
        string[] results = new string[arrangements.Count];
        for (int index = 0; index < arrangements.Count; index++)
        {
            results[index] = Run(arrangements[index], evaluated);
        }

        return results;
    }

    /// <summary>
    /// Runs a set of documents in every order of the calls to AddSchema and every order of the members of every object in every
    /// document, or in every order of the calls and a fixed-seed sample of member orders when that is above
    /// <see cref="ArrangementLimit"/>, and fails with every arrangement whose result is not <paramref name="expected"/>. Writes the
    /// number of arrangements it ran to the test output.
    /// </summary>
    private void AssertEveryOrder(string evaluated, string expected, params Document[] documents)
    {
        int memberLimit = Math.Max(1, ArrangementLimit / DocumentOrderCount(documents.Length));
        IReadOnlyList<Arrangement> arrangements = Arrangements(documents, memberLimit, new Random(MemberOrderSeed));
        string[] results = RunAll(arrangements, evaluated);
        this.output.WriteLine($"{arrangements.Count} arrangements run.");
        List<string> failures = [];
        for (int index = 0; index < arrangements.Count; index++)
        {
            if (results[index] != expected)
            {
                failures.Add($"    {results[index]}, from{Environment.NewLine}{arrangements[index].Describe()}");
            }
        }

        if (failures.Count > 0)
        {
            Assert.Fail(
                $"Expected {expected} when evaluating {Base}{evaluated} against {Instance}. {failures.Count} of {arrangements.Count} arrangements gave something else. The first {Math.Min(failures.Count, 10)}:{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(10))}");
        }
    }

    // Sets of documents with one result in every order. The comment on each of W1 to W12 gives the number of arrangements: orders of
    // the calls to AddSchema times orders of members. They are below 5,000, so each runs every arrangement. A set with more, such as
    // W16 and W17, runs every order of the calls and a fixed-seed sample of the member orders.

    // 2 orders of adding times 24 member orders of d: 48 arrangements.
    [Fact]
    public void W1_a_reference_to_a_refused_resource_in_another_document_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "s",
            InvalidSchema,
            new Document("s", """{"$ref":"t"}"""),
            new Document("d", """{"$defs":{"t":""" + RefusedShape + "}}"));
    }

    // 24 member orders of d: 24 arrangements.
    [Fact]
    public void W2_evaluating_the_refused_resource_itself_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "t",
            InvalidSchema,
            new Document("d", """{"$defs":{"t":""" + RefusedShape + "}}"));
    }

    // 48 member orders of d: 48 arrangements.
    [Fact]
    public void W3_a_document_that_holds_a_refused_resource_and_a_reference_that_names_nothing_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$ref":"missing","$defs":{"t":""" + RefusedShape + "}}"));
    }

    // 6 orders of adding times 48 member orders of m: 288 arrangements.
    [Fact]
    public void W4_a_refused_resource_in_a_document_nothing_reaches_leaves_the_schema_valid_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Valid,
            new Document("d", "{}"),
            new Document("m", """{"$schema":"https://example.org/k","$defs":{"t":""" + RefusedShape + "}}"),
            new Document("k", """{"$ref":"missing"}"""));
    }

    private const string RefusedMetaSchemaDocument = """{"$schema":"https://example.org/k","$defs":{"t":{"$id":"t","$schema":"https://example.org/q","$ref":"missing","$defs":{"q":{"$id":"q"}}}}}""";

    // 6 orders of adding times 8 member orders of d times 48 of m: 2,304 arrangements.
    [Fact]
    public void W5_the_first_property_by_name_has_a_refused_meta_schema_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"properties":{"a":{"$id":"a","$schema":"https://example.org/t"},"b":{"$id":"b","$schema":"https://example.org/k"}}}"""),
            new Document("m", RefusedMetaSchemaDocument),
            new Document("k", """{"$ref":"t"}"""));
    }

    // 2,304 arrangements, as W5.
    [Fact]
    public void W6_the_first_property_by_name_has_a_meta_schema_that_reaches_a_document_with_a_refused_resource_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"properties":{"a":{"$id":"a","$schema":"https://example.org/k"},"b":{"$id":"b","$schema":"https://example.org/t"}}}"""),
            new Document("m", RefusedMetaSchemaDocument),
            new Document("k", """{"$ref":"t"}"""));
    }

    // 2,304 arrangements, as W5.
    [Fact]
    public void W7_the_first_property_by_name_has_a_meta_schema_whose_document_holds_a_refused_resource_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"properties":{"a":{"$id":"a","$schema":"https://example.org/m"},"b":{"$id":"b","$schema":"https://example.org/k"}}}"""),
            new Document("m", RefusedMetaSchemaDocument),
            new Document("k", """{"$ref":"missing"}"""));
    }

    // 2,304 arrangements, as W5.
    [Fact]
    public void W8_the_first_property_by_name_has_a_meta_schema_with_a_reference_that_names_nothing_and_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"properties":{"a":{"$id":"a","$schema":"https://example.org/k"},"b":{"$id":"b","$schema":"https://example.org/m"}}}"""),
            new Document("m", RefusedMetaSchemaDocument),
            new Document("k", """{"$ref":"missing"}"""));
    }

    // 6 orders of adding times 2 member orders of each of d, p and m: 48 arrangements.
    [Fact]
    public void W9_the_first_property_by_name_has_a_reference_that_is_not_a_uri_reference_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"properties":{"a":{"$ref":"bad uri"},"b":{"$ref":"t"}}}"""),
            new Document("p", """{"$schema":"https://example.org/u","id":"t"}"""),
            new Document("m", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"u"}"""));
    }

    // 48 arrangements, as W9.
    [Fact]
    public void W10_the_first_property_by_name_has_a_reference_that_names_nothing_and_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"properties":{"a":{"$ref":"t"},"b":{"$ref":"bad uri"}}}"""),
            new Document("p", """{"$schema":"https://example.org/u","id":"t"}"""),
            new Document("m", """{"$schema":"http://json-schema.org/draft-03/schema#","$id":"u"}"""));
    }

    // 6 orders of adding times 8 member orders of d: 48 arrangements.
    [Fact]
    public void W11_the_first_definition_by_name_has_a_meta_schema_with_a_reference_that_names_nothing_and_is_unresolvable_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/ma"},"b":{"$id":"b","$schema":"https://example.org/mb"}}}"""),
            new Document("ma", """{"$ref":"missing"}"""),
            new Document("mb", """{"required":["never"]}"""));
    }

    // 48 arrangements, as W11.
    [Fact]
    public void W12_the_first_definition_by_name_is_not_valid_against_its_meta_schema_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/mb"},"b":{"$id":"b","$schema":"https://example.org/ma"}}}"""),
            new Document("ma", """{"$ref":"missing"}"""),
            new Document("mb", """{"required":["never"]}"""));
    }

    // W13 to W17: a refused resource, and a meta-schema with a reference that names nothing. The refused resource comes first in the
    // order of reading, so its refusal is thrown and not the unresolvable reference.
    private const string LoopAcrossTwoDialectsFirst = """{"$schema":"http://json-schema.org/draft-03/schema#","definitions":{"p":{"id":"https://example.org/p","$schema":"https://example.org/z"}}}""";
    private const string LoopAcrossTwoDialectsSecond = """{"$schema":"https://example.org/p","$id":"https://example.org/z"}""";
    private const string MetaSchemaWithAReferenceThatNamesNothing = """{"$ref":"https://example.org/missing"}""";

    [Fact]
    public void W13_a_document_that_holds_a_refused_resource_and_has_a_meta_schema_with_a_reference_that_names_nothing_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$schema":"https://example.org/m2","$defs":{"t":{"$id":"https://example.org/t","$schema":"https://example.org/q2","$defs":{"x":{"$id":"https://example.org/q2"}}}}}"""),
            new Document("m2", MetaSchemaWithAReferenceThatNamesNothing));
    }

    [Fact]
    public void W14_a_reference_to_a_refused_document_comes_before_a_meta_schema_with_a_reference_that_names_nothing_in_every_order()
    {
        AssertEveryOrder(
            "h",
            InvalidSchema,
            new Document("h", """{"properties":{"a":{"$ref":"https://example.org/z"}},"$defs":{"r2":{"$id":"https://example.org/r2","$schema":"https://example.org/m2"}}}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"https://example.org/q"}}}"""),
            new Document("m2", MetaSchemaWithAReferenceThatNamesNothing));
    }

    [Fact]
    public void W15_the_first_definition_by_name_has_a_member_of_a_refused_loop_as_its_meta_schema_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "h",
            InvalidSchema,
            new Document("h", """{"$defs":{"r1":{"$id":"https://example.org/r1","$schema":"https://example.org/z"},"r2":{"$id":"https://example.org/r2","$schema":"https://example.org/m2"}}}"""),
            new Document("e", LoopAcrossTwoDialectsFirst),
            new Document("z", LoopAcrossTwoDialectsSecond),
            new Document("m2", MetaSchemaWithAReferenceThatNamesNothing));
    }

    [Fact]
    public void W16_the_first_definition_by_name_has_a_meta_schema_that_refers_to_a_member_of_a_refused_loop_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "h",
            InvalidSchema,
            new Document("h", """{"$defs":{"r1":{"$id":"https://example.org/r1","$schema":"https://example.org/k1"},"r2":{"$id":"https://example.org/r2","$schema":"https://example.org/m2"}}}"""),
            new Document("k1", """{"$ref":"https://example.org/z"}"""),
            new Document("e", LoopAcrossTwoDialectsFirst),
            new Document("z", LoopAcrossTwoDialectsSecond),
            new Document("m2", MetaSchemaWithAReferenceThatNamesNothing));
    }

    [Fact]
    public void W17_the_first_property_by_name_refers_to_a_document_whose_meta_schema_is_a_member_of_a_refused_loop_and_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "h",
            InvalidSchema,
            new Document("h", """{"properties":{"a":{"$ref":"https://example.org/A"},"b":{"$ref":"https://example.org/B"}}}"""),
            new Document("A", """{"$schema":"https://example.org/z"}"""),
            new Document("B", """{"$schema":"https://example.org/m2"}"""),
            new Document("e", LoopAcrossTwoDialectsFirst),
            new Document("z", LoopAcrossTwoDialectsSecond),
            new Document("m2", MetaSchemaWithAReferenceThatNamesNothing));
    }

    // W18 to W21: vocabulary names, the order in which the walk comes to documents, and more than two schemas that claim one URI.
    [Fact]
    public void W18_a_meta_schema_that_lists_the_core_vocabulary_under_two_spellings_with_true_and_false_throws_invalid_schema_exception_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$schema":"https://example.org/m"}"""),
            new Document("m", """{"$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true,"HTTPS://json-schema.org/draft/2020-12/vocab/core":false}}"""));
    }

    [Fact]
    public void W19_a_refused_document_the_walk_takes_first_comes_before_a_reference_that_names_nothing_in_another_document_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"allOf":[{"$ref":"z"},{"$ref":"b"}]}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}"""),
            new Document("b", """{"$ref":"missing"}"""));
    }

    [Fact]
    public void W20_the_walk_comes_to_a_document_with_a_refused_resource_before_any_meta_schema_is_loaded_in_every_order()
    {
        AssertEveryOrder(
            "h",
            InvalidSchema,
            new Document("h", """{"properties":{"a":{"$ref":"https://example.org/A"},"b":{"$ref":"https://example.org/B"}}}"""),
            new Document("A", """{"$schema":"https://example.org/k"}"""),
            new Document("k", """{"$ref":"https://example.org/missing"}"""),
            new Document("B", """{"$defs":{"t":{"$id":"https://example.org/t","$schema":"https://example.org/q","$defs":{"x":{"$id":"https://example.org/q"}}}}}"""));
    }

    [Fact]
    public void W21_three_documents_that_claim_one_uri_throw_invalid_schema_exception_in_every_order()
    {
        const string claim = """{"$id":"https://example.org/w"}""";
        AssertEveryOrder(
            "a",
            InvalidSchema,
            new Document("a", claim),
            new Document("b", claim),
            new Document("c", claim));
    }

    [Fact]
    public void W21_with_three_documents_that_claim_one_uri_the_exception_names_the_later_added_of_the_first_two_by_retrieval_uri()
    {
        const string claim = """{"$id":"https://example.org/w"}""";
        foreach (IReadOnlyList<string> order in Permutations<string>(["a", "b", "c"]))
        {
            Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
            foreach (string name in order)
            {
                validator.AddSchema(new Uri(Base + name), claim);
            }

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(Base + "a"), Parse(Instance)));

            // "a" and "b" are the first two claimants in the ordinal order of the retrieval URIs.
            string laterAdded = order.Last(name => name is "a" or "b");
            Assert.Equal(new Uri(Base + laterAdded), exception.RetrievalUri);
        }
    }

    // W22 to W26: where a refused resource stands in the walk beside a reference that names nothing. The walk takes schemas breadth first.
    [Fact]
    public void W22_a_resource_that_took_its_fallback_and_whose_schema_keyword_then_names_another_document_is_refused_before_its_reference_is_followed_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$schema":"https://example.org/m#x","$ref":"missing"}"""),
            new Document("m", """{"$schema":"https://example.org/unknown","$anchor":"x"}"""));
    }

    [Fact]
    public void W23_a_refused_document_comes_before_a_reference_that_names_nothing_in_a_document_the_walk_took_earlier_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"allOf":[{"$ref":"z"},{"$ref":"#/$defs/x"}],"$defs":{"x":{"$ref":"missing"}}}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}"""));
    }

    [Fact]
    public void W24_the_walk_follows_a_reference_that_names_nothing_before_it_adds_the_schema_with_the_dynamic_anchor_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$dynamicRef":"t#x","$defs":{"x":{"$dynamicAnchor":"x","$ref":"bad uri"}},"allOf":[{"allOf":[{"$ref":"missing"}]}]}"""),
            new Document("t", """{"$dynamicAnchor":"x"}"""));
    }

    [Fact]
    public void W25_the_subschemas_of_a_schema_are_taken_before_the_target_of_its_reference_so_the_reference_that_names_nothing_is_met_first_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$ref":"z","allOf":[{"$ref":"missing"}]}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}"""));
    }

    [Fact]
    public void W26_the_target_of_a_reference_is_taken_before_a_subschema_one_step_deeper_so_the_refused_document_is_met_first_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$ref":"z","allOf":[{"allOf":[{"$ref":"missing"}]}]}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}"""));
    }

    [Fact]
    public void A_document_with_a_refused_resource_is_refused_again_on_the_same_validator_after_another_schema_was_evaluated()
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        validator.AddSchema(new Uri(Base + "d"), """{"$ref":"missing","$defs":{"t":{"$id":"t","$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}}}""");
        validator.AddSchema(new Uri(Base + "ok"), "{}");
        validator.AddSchema(new Uri(Base + "u"), """{"$ref":"missing"}""");

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(Base + "d"), Parse(Instance)));
        Assert.True(validator.Evaluate(new Uri(Base + "ok"), Parse(Instance)).Valid);
        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(Base + "d"), Parse(Instance)));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "u"), Parse(Instance)));
        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(Base + "d"), Parse(Instance)));
        Assert.True(validator.Evaluate(new Uri(Base + "ok"), Parse(Instance)).Valid);
    }

    // W27 to W31: which schemas the walk reaches through the dynamic scope, and in which order.
    [Fact]
    public void W27_a_dynamic_reference_whose_first_target_was_named_by_an_anchor_starts_no_search_through_the_dynamic_scope_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Valid,
            new Document("d", """{"$dynamicRef":"t#x","$defs":{"x":{"$dynamicAnchor":"x","$ref":"missing"}}}"""),
            new Document("t", """{"$anchor":"x"}"""));
    }

    [Fact]
    public void W28_a_recursive_reference_whose_first_target_has_no_recursive_anchor_starts_no_search_through_the_dynamic_scope_in_every_order()
    {
        AssertEveryOrder(
            "d#/$defs/s",
            Valid,
            new Document("d", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$recursiveAnchor":true,"$ref":"missing","$defs":{"s":{"$ref":"t"}}}"""),
            new Document("t", """{"$schema":"https://json-schema.org/draft/2019-09/schema","properties":{"p":{"$recursiveRef":"#"}}}"""));
    }

    [Fact]
    public void W29_the_schemas_found_through_the_dynamic_scope_are_added_in_the_order_the_walk_met_their_names_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"allOf":[{"$dynamicRef":"t#z"},{"$dynamicRef":"t#a"}],"$defs":{"a":{"$dynamicAnchor":"a","$ref":"bad uri"},"z":{"$dynamicAnchor":"z","$ref":"missing"}}}"""),
            new Document("t", """{"$defs":{"a":{"$dynamicAnchor":"a"},"z":{"$dynamicAnchor":"z"}}}"""));
    }

    [Fact]
    public void W30_a_reference_keyword_whose_value_is_not_a_string_is_no_reference_for_the_walk_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$ref":42,"allOf":[{"$ref":"missing"}]}"""));
    }

    [Fact]
    public void W31_the_resource_around_a_schema_the_walk_took_counts_as_reached_in_the_search_through_the_dynamic_scope_in_every_order()
    {
        AssertEveryOrder(
            "in",
            InvalidSchema,
            new Document("o", """{"$defs":{"in":{"$id":"in","$dynamicRef":"#h","$defs":{"hh":{"$dynamicAnchor":"h"}}},"x":{"$dynamicAnchor":"h","$ref":"z"}}}"""),
            new Document("z", """{"$schema":"https://example.org/q","$ref":"missing","$defs":{"x":{"$id":"q"}}}"""));
    }

    [Fact]
    public void A_load_that_throws_after_a_json_pointer_made_a_value_a_schema_leaves_later_evaluations_on_the_same_validator_right()
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = true });
        validator.AddSchema(new Uri(Base + "m"), """{"$defs":{"a":{"$id":"a","$ref":"#/x","x":{"type":"object"}}}}""");
        validator.AddSchema(new Uri(Base + "d"), """{"$schema":"https://example.org/m"}""");
        validator.AddSchema(new Uri(Base + "f"), """{"allOf":[{"$ref":"a"},{"allOf":[{"$ref":"missing"}]}]}""");
        validator.AddSchema(new Uri(Base + "s"), """{"$schema":"https://example.org/a"}""");

        Assert.True(validator.Evaluate(new Uri(Base + "m"), Parse(Instance)).Valid);
        Assert.True(validator.Evaluate(new Uri(Base + "d"), Parse(Instance)).Valid);
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "f"), Parse(Instance)));
        Assert.True(validator.Evaluate(new Uri(Base + "s"), Parse(Instance)).Valid);
        Assert.False(validator.Evaluate(new Uri(Base + "a"), Parse(Instance)).Valid);
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "f"), Parse(Instance)));
        Assert.False(validator.Evaluate(new Uri(Base + "a"), Parse(Instance)).Valid);
    }

    // W32 to W35: the order in which resources are checked against their meta-schemas and schemas are taken by the walk.
    [Fact]
    public void W32_a_document_that_is_its_own_meta_schema_is_compiled_before_the_check_of_its_other_resources_goes_on_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$schema":"https://example.org/d","$defs":{"a":{"$id":"a","$schema":"https://example.org/k"},"b":{"type":42}}}"""),
            new Document("k", """{"$ref":"missing"}"""));
    }

    [Fact]
    public void W33_a_resource_and_the_resources_inside_it_are_checked_before_the_next_resource_beside_it_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$defs":{"a":{"$id":"a","$defs":{"x":{"$id":"x","$schema":"https://example.org/ma"}}},"b":{"$id":"b","$schema":"https://example.org/mb"}}}"""),
            new Document("ma", """{"$ref":"missing"}"""),
            new Document("mb", """{"required":["never"]}"""));
    }

    [Fact]
    public void W34_a_recursive_reference_whose_value_is_not_the_empty_fragment_is_refused_when_its_schema_is_taken_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$recursiveRef":"https://example.org/t","allOf":[{"$ref":"missing"}]}"""),
            new Document("t", "{}"));
    }

    [Fact]
    public void W35_the_search_through_the_dynamic_scope_takes_the_names_in_the_order_a_search_was_started_for_each_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"allOf":[{"$dynamicRef":"p#a"},{"$dynamicRef":"t#z"},{"$dynamicRef":"t#a"}],"$defs":{"a":{"$dynamicAnchor":"a","$ref":"bad uri"},"z":{"$dynamicAnchor":"z","$ref":"missing"}}}"""),
            new Document("p", """{"$anchor":"a"}"""),
            new Document("t", """{"$defs":{"a":{"$dynamicAnchor":"a"},"z":{"$dynamicAnchor":"z"}}}"""));
    }

    // W36: a schema that is already in the queue of the walk keeps its place.
    [Fact]
    public void W36_a_target_that_is_already_in_the_queue_keeps_its_place_when_a_second_reference_names_it_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"allOf":[{"$ref":"z"},{"$ref":"z","allOf":[{"$ref":"missing"}]}]}"""),
            new Document("z", """{"$schema":"https://example.org/q","$defs":{"x":{"$id":"q"}}}"""));
    }

    // W37 to W39: a reference keyword that is not a string, and the order of reading by normalized retrieval URI.
    [Fact]
    public void W37_a_reference_keyword_that_is_not_a_string_is_refused_when_its_document_is_checked_against_a_built_in_meta_schema_in_every_order()
    {
        AssertEveryOrder(
            "d",
            InvalidSchema,
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"https://example.org/k"},"b":{"$ref":42}}}"""),
            new Document("k", """{"$ref":"missing"}"""));
    }

    [Fact]
    public void W38_a_reference_keyword_that_is_not_a_string_is_not_refused_by_the_check_against_a_meta_schema_that_allows_it_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$schema":"https://example.org/m","$ref":42,"$defs":{"a":{"$id":"a","$schema":"https://example.org/k"}}}"""),
            new Document("m", """{"$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true,"https://json-schema.org/draft/2020-12/vocab/applicator":true}}"""),
            new Document("k", """{"$ref":"missing"}"""));
    }

    [Fact]
    public void W39_the_documents_are_read_in_the_order_of_their_retrieval_uris_after_normalization()
    {
        const string claim = """{"$id":"https://example.org/w"}""";
        string[] retrievalUris = ["https://Example.org/z", "https://example.org/a", "https://example.org/b"];
        foreach (IReadOnlyList<string> order in Permutations<string>(retrievalUris))
        {
            Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
            foreach (string retrievalUri in order)
            {
                validator.AddSchema(new Uri(retrievalUri), claim);
            }

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(Base + "a"), Parse(Instance)));

            // After normalization the host is in lower case, so "a" and "b" are the first two claimants and "z" is the last.
            string laterAdded = order.Last(retrievalUri => retrievalUri.EndsWith("/a", StringComparison.Ordinal) || retrievalUri.EndsWith("/b", StringComparison.Ordinal));
            Assert.Equal(new Uri(laterAdded), exception.RetrievalUri);
        }
    }

    // W40: a reference keyword that is not a string, in draft-04.
    [Fact]
    public void W40_a_reference_keyword_that_is_not_a_string_passes_the_check_against_the_draft_04_meta_schema_in_every_order()
    {
        AssertEveryOrder(
            "d",
            Unresolvable,
            new Document("d", """{"$defs":{"a":{"$id":"a","$schema":"http://json-schema.org/draft-04/schema#","$ref":42},"b":{"$id":"b","$schema":"https://example.org/k"}}}"""),
            new Document("k", """{"$ref":"missing"}"""));
    }

    // Two sets with no error, in which custom meta-schemas name themselves or each other. Each is not valid at /multipleOf, with the
    // same validity and the same error locations in every order.

    /// <summary>Runs the set in every arrangement and fails when two arrangements give different results or a result is not <paramref name="expected"/>.</summary>
    private void AssertOneResultInEveryOrder(string evaluated, Func<string, bool> expected, string expectedDescription, params Document[] documents)
    {
        int memberLimit = Math.Max(1, ArrangementLimit / DocumentOrderCount(documents.Length));
        IReadOnlyList<Arrangement> arrangements = Arrangements(documents, memberLimit, new Random(MemberOrderSeed));
        string[] results = RunAll(arrangements, evaluated);
        this.output.WriteLine($"{arrangements.Count} arrangements run.");
        Assert.True(expected(results[0]), $"Expected {expectedDescription}, got {results[0]}, from{Environment.NewLine}{arrangements[0].Describe()}");
        for (int index = 1; index < arrangements.Count; index++)
        {
            if (results[index] != results[0])
            {
                Assert.Fail(
                    $"Two arrangements of one set give two results when evaluating {Base}{evaluated} against {Instance}.{Environment.NewLine}"
                    + $"  {results[0]}, from{Environment.NewLine}{arrangements[0].Describe()}{Environment.NewLine}"
                    + $"  {results[index]}, from{Environment.NewLine}{arrangements[index].Describe()}");
            }
        }
    }

    private static bool NotValidAtMultipleOf(string result) =>
        result.StartsWith("not valid at ", StringComparison.Ordinal) && result.Contains("/multipleOf @ ''", StringComparison.Ordinal);

    // 2 orders of adding times 2 member orders of m times 48 of e: 192 arrangements.
    [Fact]
    public void A_meta_schema_that_names_itself_gives_the_same_validity_and_error_locations_in_every_order()
    {
        AssertOneResultInEveryOrder(
            "t",
            NotValidAtMultipleOf,
            "not valid at /multipleOf",
            new Document("m", """{"$schema":"https://example.org/m","$id":"https://example.org/m"}"""),
            new Document("e", """{"$schema":"https://json-schema.org/draft/2019-09/schema","$defs":{"t":{"$id":"https://example.org/t","$schema":"https://example.org/m","multipleOf":7}}}"""));
    }

    // 24 orders of adding times 16 member orders: 384 arrangements.
    [Fact]
    public void A_loop_of_three_meta_schemas_gives_the_same_validity_and_error_locations_in_every_order()
    {
        AssertOneResultInEveryOrder(
            "s",
            NotValidAtMultipleOf,
            "not valid at /multipleOf",
            new Document("d1", """{"$schema":"https://example.org/m2","$id":"https://example.org/m1"}"""),
            new Document("d2", """{"$schema":"https://example.org/m3","$id":"https://example.org/m2"}"""),
            new Document("d3", """{"$schema":"https://example.org/m1","$id":"https://example.org/m3"}"""),
            new Document("s", """{"$schema":"https://example.org/m1","multipleOf":7}"""));
    }

    // Sets made at random, 1,500 sets in three tests of 500. Each set has 2 to 4 documents. The first document is evaluated
    // against the instance 2 in every order of the calls to AddSchema, and in every order of the members when the set has 4 or fewer
    // member orders, otherwise in 4 member orders: as written, all objects in ordinal order, all in reverse ordinal order, and one
    // shuffled with a fixed seed. The orders of the calls and the member orders are paired in turn, not crossed, so a set runs 4, 6
    // or 24 arrangements; the three tests run 13,992 together. Every arrangement must give the same result.

    private const int RandomSetsPerTest = 500;

    private const int RandomMemberLimit = 4;

    private static readonly string[] DocumentNames = ["a", "b", "c", "d", "e", "f"];

    private enum Defect
    {
        MissingReference,
        BadUriReference,
        SchemaNamesNothing,
        UnsatisfiedMetaSchema,
        MetaSchemaWithMissingReference,
        RefusedResource,
    }

    private enum Placement
    {
        /// <summary>The defects go to schemas anywhere in the set: document roots and subschemas under properties and $defs.</summary>
        Spread,

        /// <summary>The two defects go to two members of one object of the first document, under properties or $defs, as in W5 to W12.</summary>
        Siblings,
    }

    /// <summary>Builds one set of documents made at random from the pieces the tests ask for.</summary>
    private sealed class RandomSetBuilder
    {
        private static readonly Defect[] AllDefects = Enum.GetValues<Defect>();

        private static readonly string[] Constraints = ["minimum", "multipleOf", "type"];

        private readonly Random random;

        private readonly List<string> names;

        private readonly JsonObject[] roots;

        private readonly bool[] isMetaSchema;

        private readonly Dictionary<Defect, string> metaSchemaNames = [];

        private int identifierCounter;

        public RandomSetBuilder(Random random, Placement placement, int defectCount)
        {
            this.random = random;
            List<Defect> defects = [];
            while (defects.Count < defectCount)
            {
                Defect defect = AllDefects[random.Next(AllDefects.Length)];
                if (!defects.Contains(defect))
                {
                    defects.Add(defect);
                }
            }

            int metaSchemasNeeded = defects.Count(defect => defect is Defect.UnsatisfiedMetaSchema or Defect.MetaSchemaWithMissingReference);
            // 2 documents in 35 of 100 sets, 3 in 40 and 4 in 25, and enough for the meta-schemas of the defects.
            int draw = random.Next(100);
            int count = Math.Max(draw < 35 ? 2 : draw < 75 ? 3 : 4, 1 + metaSchemasNeeded);
            this.names = [.. DocumentNames];
            for (int index = this.names.Count - 1; index > 0; index--)
            {
                int other = random.Next(index + 1);
                (this.names[index], this.names[other]) = (this.names[other], this.names[index]);
            }

            this.names = this.names.Take(count).ToList();
            this.roots = Enumerable.Range(0, count).Select(_ => new JsonObject()).ToArray();
            this.isMetaSchema = new bool[count];

            // A draft-03 or 2019-09 $schema on some documents.
            for (int index = 0; index < count; index++)
            {
                int choice = random.Next(10);
                if (choice == 0)
                {
                    this.roots[index]["$schema"] = Draft03;
                }
                else if (choice == 1)
                {
                    this.roots[index]["$schema"] = Draft201909;
                }
                else if (choice == 2)
                {
                    this.roots[index]["$schema"] = Draft202012;
                }
            }

            // The meta-schemas of defects are set aside first, so no other piece goes into them.
            foreach (Defect defect in defects)
            {
                if (defect == Defect.UnsatisfiedMetaSchema)
                {
                    this.metaSchemaNames[defect] = this.MetaSchema("""{"required":["never"]}""");
                }
                else if (defect == Defect.MetaSchemaWithMissingReference)
                {
                    this.metaSchemaNames[defect] = this.MetaSchema("""{"$ref":"missing"}""");
                }
            }

            List<JsonObject> sites = placement == Placement.Siblings ? this.SiblingSites(defects.Count) : [];
            for (int index = 0; index < defects.Count; index++)
            {
                JsonObject site = placement == Placement.Siblings ? sites[index] : this.AnySite();
                this.AddDefect(site, defects[index]);
            }

            int extraPieces = random.Next(0, 4);
            for (int piece = 0; piece < extraPieces; piece++)
            {
                this.AddPiece();
            }

            // The other documents are reached from the first one most of the time.
            for (int index = 1; index < count; index++)
            {
                if (!this.isMetaSchema[index] && random.Next(5) != 0)
                {
                    this.NewChild(this.roots[0], "properties", withIdentifier: false)["$ref"] = this.names[index];
                }
            }
        }

        public IReadOnlyList<Document> Build() =>
            this.names.Select((name, index) => new Document(name, this.roots[index].ToJsonString())).ToList();

        private string NewIdentifier()
        {
            this.identifierCounter++;

            // Now and then an identifier that is the retrieval URI of a document of the set.
            return this.random.Next(20) == 0 ? this.names[this.random.Next(this.names.Count)] : "s" + this.identifierCounter;
        }

        /// <summary>A new subschema under properties or $defs of <paramref name="parent"/>, with or without an $id.</summary>
        private JsonObject NewChild(JsonObject parent, string container, bool withIdentifier)
        {
            if (parent[container] is not JsonObject members)
            {
                members = [];
                parent[container] = members;
            }

            string key;
            do
            {
                key = ((char)('a' + this.random.Next(6))).ToString();
            }
            while (members.ContainsKey(key));

            JsonObject child = [];
            if (withIdentifier)
            {
                child["$id"] = this.NewIdentifier();
            }

            members[key] = child;
            return child;
        }

        private string RandomContainer() => this.random.Next(2) == 0 ? "properties" : "$defs";

        private int RandomDocument(bool includeMetaSchemas)
        {
            List<int> candidates = Enumerable.Range(0, this.roots.Length).Where(index => includeMetaSchemas || !this.isMetaSchema[index]).ToList();
            return candidates[this.random.Next(candidates.Count)];
        }

        /// <summary>A schema anywhere in a document that is not a meta-schema of a defect: its root, or a new subschema.</summary>
        private JsonObject AnySite()
        {
            JsonObject root = this.roots[this.RandomDocument(includeMetaSchemas: false)];
            return this.random.Next(3) == 0 ? root : this.NewChild(root, this.RandomContainer(), withIdentifier: this.random.Next(2) == 0);
        }

        /// <summary>Two or more new members of one object of the first document, under properties or $defs.</summary>
        private List<JsonObject> SiblingSites(int count)
        {
            string container = this.RandomContainer();
            return Enumerable.Range(0, count)
                .Select(_ => this.NewChild(this.roots[0], container, withIdentifier: this.random.Next(4) != 0))
                .ToList();
        }

        /// <summary>A schema with no $ref of its own: the site, or a new subschema under it.</summary>
        private JsonObject WithoutReference(JsonObject site) =>
            site.ContainsKey("$ref") ? this.NewChild(site, this.RandomContainer(), withIdentifier: false) : site;

        /// <summary>A schema with no $schema of its own: the site, or a new subschema under it, mostly with an $id.</summary>
        private JsonObject WithoutSchema(JsonObject site) =>
            site.ContainsKey("$schema") ? this.NewChild(site, this.RandomContainer(), withIdentifier: this.random.Next(5) != 0) : site;

        /// <summary>A document of the set turned into a meta-schema with the given text. A new one when one is free.</summary>
        private string MetaSchema(string text)
        {
            for (int index = this.roots.Length - 1; index > 0; index--)
            {
                if (!this.isMetaSchema[index])
                {
                    this.isMetaSchema[index] = true;
                    this.roots[index] = JsonNode.Parse(text)!.AsObject();
                    return this.names[index];
                }
            }

            throw new InvalidOperationException("The set has no document left to be a meta-schema.");
        }

        private void AddDefect(JsonObject site, Defect defect)
        {
            switch (defect)
            {
                case Defect.MissingReference:
                    this.WithoutReference(site)["$ref"] = "missing";
                    break;
                case Defect.BadUriReference:
                    this.WithoutReference(site)["$ref"] = "bad uri";
                    break;
                case Defect.SchemaNamesNothing:
                    this.WithoutSchema(site)["$schema"] = Base + "nothing";
                    break;
                case Defect.UnsatisfiedMetaSchema:
                case Defect.MetaSchemaWithMissingReference:
                    this.WithoutSchema(site)["$schema"] = Base + this.metaSchemaNames[defect];
                    break;
                case Defect.RefusedResource:
                {
                    if (site["$defs"] is not JsonObject definitions)
                    {
                        definitions = [];
                        site["$defs"] = definitions;
                    }

                    string suffix = this.random.Next(2) == 0 ? string.Empty : (++this.identifierCounter).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    JsonObject refused = JsonNode.Parse(RefusedShape)!.AsObject();
                    refused["$id"] = "t" + suffix;
                    refused["$schema"] = Base + "q" + suffix;
                    refused["$defs"]!["x"]!["$id"] = "q" + suffix;
                    definitions["r" + suffix] = refused;
                    break;
                }
            }
        }

        /// <summary>One piece that is not a defect on its own.</summary>
        private void AddPiece()
        {
            int choice = this.random.Next(5);
            JsonObject site = this.AnySite();
            switch (choice)
            {
                case 0:
                    // A $ref to a document of the set.
                    int target = this.RandomDocument(includeMetaSchemas: true);
                    this.WithoutReference(site)["$ref"] = this.names[target];
                    break;
                case 1:
                    // A $schema that names another added document.
                    this.WithoutSchema(site)["$schema"] = Base + this.names[this.RandomDocument(includeMetaSchemas: true)];
                    break;
                case 2:
                    // A constraint the instance 2 does not meet, so that some sets are not valid.
                    string keyword = Constraints[this.random.Next(Constraints.Length)];
                    site[keyword] = keyword switch
                    {
                        "minimum" => 5,
                        "multipleOf" => 7,
                        _ => "string",
                    };
                    break;
                default:
                    // Subschemas under properties and $defs, with and without an $id.
                    JsonObject child = this.NewChild(site, this.RandomContainer(), withIdentifier: this.random.Next(2) == 0);
                    if (this.random.Next(2) == 0)
                    {
                        child["minimum"] = 5;
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Makes <paramref name="setCount"/> sets with the seed, runs each in its arrangements, and fails when a set gives two results.
    /// The message shows, for each such set, the documents, two arrangements and their two results.
    /// </summary>
    private void AssertRandomSetsGiveOneResult(int seed, int setCount, Func<Random, RandomSetBuilder> makeBuilder)
    {
        // The sets and their arrangements are made in one thread, so they depend on the seed only. The sets are then run on several
        // threads, and the arrangements of one set in order, so the report is the same on every run.
        Random random = new(seed);
        List<(IReadOnlyList<Document> Documents, IReadOnlyList<Arrangement> Arrangements)> sets = [];
        for (int set = 0; set < setCount; set++)
        {
            IReadOnlyList<Document> documents = makeBuilder(random).Build();
            sets.Add((documents, PairedArrangements(documents, RandomMemberLimit, new Random(seed + set))));
        }

        // For each set: the result of its first arrangement, and the index and result of the first arrangement that gives another.
        (string FirstResult, int DifferingIndex, string? DifferingResult)[] outcomes = new (string, int, string?)[setCount];
        for (int set = 0; set < setCount; set++)
        {
            string evaluated = sets[set].Documents[0].Name;
            IReadOnlyList<Arrangement> arrangements = sets[set].Arrangements;
            string firstResult = Run(arrangements[0], evaluated);
            outcomes[set] = (firstResult, -1, null);
            for (int index = 1; index < arrangements.Count; index++)
            {
                string result = Run(arrangements[index], evaluated);
                if (result != firstResult)
                {
                    outcomes[set] = (firstResult, index, result);
                    break;
                }
            }
        }

        int arrangementCount = sets.Sum(set => set.Arrangements.Count);
        this.output.WriteLine($"{setCount} sets, {arrangementCount} arrangements at most (a set stops at its first arrangement with another result).");
        foreach (IGrouping<string, string> group in outcomes.Select(outcome => outcome.FirstResult.StartsWith("not valid", StringComparison.Ordinal) ? "not valid" : outcome.FirstResult).GroupBy(kind => kind).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            this.output.WriteLine($"  {group.Count()} sets give {group.Key} in their first arrangement.");
        }

        int differing = 0;
        StringBuilder report = new();
        for (int set = 0; set < setCount; set++)
        {
            (string firstResult, int differingIndex, string? differingResult) = outcomes[set];
            if (differingIndex < 0)
            {
                continue;
            }

            differing++;
            if (differing > 5)
            {
                continue;
            }

            (IReadOnlyList<Document> documents, IReadOnlyList<Arrangement> arrangements) = sets[set];
            report.AppendLine($"Set {set}, evaluating {Base}{documents[0].Name} against {Instance}. The documents:");
            foreach (Document document in documents)
            {
                report.AppendLine($"  {Base}{document.Name} = {document.Text}");
            }

            report.AppendLine($"  This arrangement gives {firstResult}:");
            report.AppendLine(arrangements[0].Describe());
            report.AppendLine($"  This arrangement gives {differingResult}:");
            report.AppendLine(arrangements[differingIndex].Describe());
        }

        if (differing > 0)
        {
            Assert.Fail($"{differing} of {setCount} sets made at random with seed {seed} give more than one result. The first {Math.Min(differing, 5)}:{Environment.NewLine}{report}");
        }
    }

    [Fact]
    public void Sets_made_at_random_with_two_defects_of_different_kinds_anywhere_give_one_result_in_every_order()
    {
        AssertRandomSetsGiveOneResult(20261219, RandomSetsPerTest, random => new RandomSetBuilder(random, Placement.Spread, defectCount: 2));
    }

    [Fact]
    public void Sets_made_at_random_with_two_defects_of_different_kinds_in_sibling_members_give_one_result_in_every_order()
    {
        AssertRandomSetsGiveOneResult(20261220, RandomSetsPerTest, random => new RandomSetBuilder(random, Placement.Siblings, defectCount: 2));
    }

    [Fact]
    public void Sets_made_at_random_with_up_to_one_defect_give_one_result_in_every_order()
    {
        AssertRandomSetsGiveOneResult(20261221, RandomSetsPerTest, random => new RandomSetBuilder(random, Placement.Spread, defectCount: random.Next(2)));
    }
}
