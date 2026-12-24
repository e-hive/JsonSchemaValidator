using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <see cref="Validator.GetUnresolvableReferences"/>: every reference in the added schemas that names no schema. Each entry stands for
/// an <see cref="UnresolvableReferenceException"/> that <see cref="Validator.Evaluate(Uri, JsonElement)"/> can throw, so most tests
/// here compare the two. A listing changes no result and adds nothing to the validator.
/// </summary>
public class UnresolvableReferenceListTests
{
    private const string A = "https://example.com/a.json";

    private const string B = "https://example.com/b.json";

    private const string C = "https://example.com/c.json";

    private const string Missing = "https://example.com/missing.json";

    private const string OtherMissing = "https://example.com/other-missing.json";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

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

    /// <summary>The list as pairs, in the order it was given.</summary>
    private static (string AbsoluteKeywordLocation, string Reference)[] List(Validator validator)
    {
        return validator.GetUnresolvableReferences().Select(entry => (entry.AbsoluteKeywordLocation, entry.Reference)).ToArray();
    }

    /// <summary>What Evaluate gives, as text, so that two equal texts mean two equal results.</summary>
    private static string Evaluate(Validator validator, string schemaUri, string instanceJson = "1")
    {
        try
        {
            EvaluationResult result = validator.Evaluate(new Uri(schemaUri), Parse(instanceJson));
            return $"{result.Valid}" + string.Concat(result.Errors.Select(unit => $"\n{unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error}"));
        }
        catch (Exception exception) when (exception is InvalidSchemaException or UnresolvableReferenceException)
        {
            return $"{exception.GetType().Name}\n{exception.Message}";
        }
    }

    /// <summary>The keyword location and the reference of the exception Evaluate throws for a reference, or null when it throws none.</summary>
    private static (string AbsoluteKeywordLocation, string Reference)? ThrownFor(Validator validator, string schemaUri)
    {
        try
        {
            validator.Evaluate(new Uri(schemaUri), Parse("1"));
            return null;
        }
        catch (UnresolvableReferenceException exception)
        {
            Assert.NotNull(exception.AbsoluteKeywordLocation);
            return (exception.AbsoluteKeywordLocation, exception.Reference);
        }
        catch (InvalidSchemaException)
        {
            return null;
        }
    }

    // What is listed.

    [Fact]
    public void With_no_schema_added_the_list_is_empty()
    {
        IReadOnlyList<UnresolvableReference> list = new Validator().GetUnresolvableReferences();

        Assert.NotNull(list);
        Assert.Empty(list);
    }

    [Fact]
    public void With_nothing_missing_the_list_is_empty()
    {
        Validator validator = NewValidator(
            (A, """{ "$ref": "b.json", "properties": { "x": { "$ref": "#/$defs/x" }, "y": { "$ref": "b.json#name" } }, "$defs": { "x": true } }"""),
            (B, """{ "$defs": { "n": { "$anchor": "name" } } }"""),
            (C, "true"));

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void A_reference_that_names_nothing_is_listed()
    {
        Validator validator = NewValidator((A, """{ "properties": { "x": { "$ref": "missing.json" } } }"""));

        UnresolvableReference entry = Assert.Single(validator.GetUnresolvableReferences());

        Assert.Equal(Missing, entry.Reference);
        Assert.Equal(Missing, entry.ReferenceWithoutFragment);
        Assert.Equal(A + "#/properties/x/$ref", entry.AbsoluteKeywordLocation);
        UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(A), Parse("1")));
        Assert.Equal(exception.Reference, entry.Reference);
        Assert.Equal(exception.AbsoluteKeywordLocation, entry.AbsoluteKeywordLocation);
    }

    [Fact]
    public void Every_missing_schema_of_every_document_is_listed_in_ordinal_order()
    {
        Validator validator = NewValidator(
            (B, """{ "allOf": [ { "$ref": "z.json" }, { "$ref": "y.json#/$defs/q" } ] }"""),
            (A, """{ "properties": { "b": { "$ref": "x.json" }, "B": { "$ref": "w.json" }, "a": { "$ref": "b.json" } } }"""));

        Assert.Equal(
            [
                (A + "#/properties/B/$ref", "https://example.com/w.json"),
                (A + "#/properties/b/$ref", "https://example.com/x.json"),
                (B + "#/allOf/0/$ref", "https://example.com/z.json"),
                (B + "#/allOf/1/$ref", "https://example.com/y.json#/$defs/q"),
            ],
            List(validator));
    }

    [Fact]
    public void One_missing_schema_named_by_two_keywords_is_two_entries()
    {
        Validator validator = NewValidator((A, """{ "$ref": "missing.json", "$dynamicRef": "missing.json" }"""));

        Assert.Equal([(A + "#/$dynamicRef", Missing), (A + "#/$ref", Missing)], List(validator));
    }

    [Fact]
    public void A_keyword_reached_from_several_documents_is_one_entry()
    {
        Validator validator = NewValidator(
            (A, """{ "$ref": "c.json" }"""),
            (B, """{ "$ref": "c.json#" }"""),
            (C, """{ "$ref": "missing.json" }"""));

        Assert.Equal([(C + "#/$ref", Missing)], List(validator));
    }

    [Fact]
    public void Adding_what_is_listed_until_the_list_is_empty_finds_a_missing_schema_behind_a_missing_schema()
    {
        Dictionary<string, string> source = new()
        {
            [B] = """{ "$ref": "c.json#/$defs/number" }""",
            [C] = """{ "$defs": { "number": { "type": "number" } } }""",
        };
        Validator validator = NewValidator((A, """{ "$ref": "b.json" }"""));

        Assert.Equal([(A + "#/$ref", B)], List(validator));
        validator.AddSchema(new Uri(B), source[Assert.Single(validator.GetUnresolvableReferences()).ReferenceWithoutFragment]);

        Assert.Equal([(B + "#/$ref", C + "#/$defs/number")], List(validator));
        validator.AddSchema(new Uri(C), source[Assert.Single(validator.GetUnresolvableReferences()).ReferenceWithoutFragment]);

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.True(validator.Evaluate(new Uri(A), Parse("1")).Valid);
        Assert.False(validator.Evaluate(new Uri(A), Parse("\"text\"")).Valid);
    }

    [Theory]
    [InlineData("""{ "$ref": "missing.json#/a/b" }""", Missing + "#/a/b", Missing)]
    [InlineData("""{ "$ref": "missing.json#name" }""", Missing + "#name", Missing)]
    [InlineData("""{ "$ref": "missing.json#" }""", null, Missing)]
    [InlineData("""{ "$ref": "#/$defs/none" }""", A + "#/$defs/none", A)]
    [InlineData("""{ "$ref": "#none" }""", A + "#none", A)]
    [InlineData("""{ "$ref": "urn:example:missing" }""", "urn:example:missing", "urn:example:missing")]
    [InlineData("""{ "$ref": "missing.json?q=1#f" }""", Missing + "?q=1#f", Missing + "?q=1")]
    public void The_properties_are_never_null_and_the_reference_without_fragment_has_no_number_sign(string schemaText, string? expectedReference, string expectedWithoutFragment)
    {
        Validator validator = NewValidator((A, schemaText));

        UnresolvableReference entry = Assert.Single(validator.GetUnresolvableReferences());

        Assert.NotNull(entry.Reference);
        Assert.Equal(A + "#/$ref", entry.AbsoluteKeywordLocation);
        Assert.Equal(expectedWithoutFragment, entry.ReferenceWithoutFragment);
        Assert.DoesNotContain('#', entry.ReferenceWithoutFragment);

        // The text is the one the exception has.
        Assert.Equal((entry.AbsoluteKeywordLocation, entry.Reference), ThrownFor(validator, A));
        if (expectedReference is not null)
        {
            Assert.Equal(expectedReference, entry.Reference);
        }
    }

    // Fragments.

    [Theory]
    [InlineData("b.json#/$defs/none")]
    [InlineData("b.json#none")]
    [InlineData("b.json#/$defs/x/title")]
    [InlineData("b.json#/$defs/%FF")]
    public void A_fragment_that_names_nothing_in_an_added_document_is_listed(string reference)
    {
        Validator validator = NewValidator(
            (A, $$"""{ "$ref": "{{reference}}" }"""),
            (B, """{ "$defs": { "x": { "title": "T" } } }"""));

        UnresolvableReference entry = Assert.Single(validator.GetUnresolvableReferences());

        Assert.Equal(B, entry.ReferenceWithoutFragment);
        Assert.Equal((entry.AbsoluteKeywordLocation, entry.Reference), ThrownFor(validator, A));
    }

    [Fact]
    public void A_fragment_that_names_nothing_in_a_built_in_meta_schema_is_listed()
    {
        Validator validator = NewValidator((A, $$"""{ "$ref": "{{Draft202012}}#/$defs/none" }"""));

        UnresolvableReference entry = Assert.Single(validator.GetUnresolvableReferences());

        Assert.Equal(Draft202012, entry.ReferenceWithoutFragment);
        Assert.Equal((entry.AbsoluteKeywordLocation, entry.Reference), ThrownFor(validator, A));
    }

    [Fact]
    public void A_reference_inside_a_value_that_a_pointer_makes_a_schema_is_listed()
    {
        // The value under an unknown keyword is a schema only because a reached reference names it.
        Validator validator = NewValidator((A, """{ "$ref": "#/unknown/x", "unknown": { "x": { "$ref": "missing.json" }, "y": { "$ref": "other-missing.json" } } }"""));

        Assert.Equal([(A + "#/unknown/x/$ref", Missing)], List(validator));
        Assert.Equal((A + "#/unknown/x/$ref", Missing), ThrownFor(validator, A));
    }

    // Meta-schemas.

    public static TheoryData<string> BuiltInMetaSchemas()
    {
        return new TheoryData<string>
        {
            Draft202012,
            Draft201909,
            "http://json-schema.org/draft-07/schema#",
            "http://json-schema.org/draft-06/schema#",
            "http://json-schema.org/draft-04/schema#",
            "http://json-schema.org/draft-03/schema#",
        };
    }

    [Theory]
    [MemberData(nameof(BuiltInMetaSchemas))]
    public void A_built_in_meta_schema_is_not_listed(string metaSchemaUri)
    {
        Validator validator = NewValidator((A, $$"""{ "$schema": "{{metaSchemaUri}}", "properties": { "x": { "$ref": "{{metaSchemaUri}}" } } }"""));

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void A_schema_keyword_that_names_a_meta_schema_that_was_not_added_is_listed_and_what_is_behind_it_is_listed_after_adding()
    {
        const string metaSchemaUri = "https://example.com/meta";
        Validator validator = NewValidator((A, $$"""{ "$schema": "{{metaSchemaUri}}", "$ref": "missing.json" }"""));

        Assert.Equal([(A + "#/$schema", metaSchemaUri)], List(validator));

        validator.AddSchema(new Uri(metaSchemaUri), $$"""{ "$schema": "{{Draft202012}}", "$ref": "other-missing.json" }""");

        Assert.Equal([(A + "#/$ref", Missing), (metaSchemaUri + "#/$ref", OtherMissing)], List(validator));

        validator.AddSchema(new Uri(Missing), "true");
        validator.AddSchema(new Uri(OtherMissing), "true");

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void The_references_of_a_document_are_read_with_the_dialect_of_its_meta_schema_once_that_is_added()
    {
        // In draft-04 the identifier is id, so the base URI of the reference is known only with the meta-schema.
        const string metaSchemaUri = "https://example.com/meta";
        Validator validator = NewValidator((A, $$"""{ "$schema": "{{metaSchemaUri}}", "id": "https://example.org/folder/", "items": { "$ref": "item.json" } }"""));

        Assert.Equal([(A + "#/$schema", metaSchemaUri)], List(validator));

        validator.AddSchema(new Uri(metaSchemaUri), $$"""{ "$schema": "http://json-schema.org/draft-04/schema#", "id": "{{metaSchemaUri}}" }""");

        Assert.Equal([("https://example.org/folder/#/items/$ref", "https://example.org/folder/item.json")], List(validator));
        Assert.Equal(("https://example.org/folder/#/items/$ref", "https://example.org/folder/item.json"), ThrownFor(validator, A));
    }

    [Fact]
    public void The_missing_meta_schema_of_a_schema_inside_a_document_is_listed_and_the_rest_of_the_document_is_still_read()
    {
        Validator validator = NewValidator((A, """
            {
              "$ref": "missing.json",
              "properties": { "x": { "$id": "https://example.com/inner", "$schema": "https://example.com/meta", "$ref": "other-missing.json" } }
            }
            """));

        Assert.Equal([(A + "#/$ref", Missing), ("https://example.com/inner#/$schema", "https://example.com/meta")], List(validator));
    }

    // What evaluation does not reach.

    [Theory]
    [InlineData("""{ "$defs": { "x": { "$ref": "missing.json" } } }""")]
    [InlineData("""{ "then": { "$ref": "missing.json" } }""")]
    [InlineData("""{ "unknown": { "$ref": "missing.json" } }""")]
    [InlineData("""{ "enum": [ 1, { "$ref": "missing.json" } ] }""")]
    [InlineData("""{ "contentSchema": { "$ref": "missing.json" } }""")]
    [InlineData("""{ "$recursiveRef": "missing.json" }""")]
    [InlineData("""{ "$schema": "https://json-schema.org/draft/2019-09/schema", "items": true, "additionalItems": { "$ref": "missing.json" } }""")]
    [InlineData("""{ "$schema": "http://json-schema.org/draft-07/schema#", "definitions": { "x": true }, "$ref": "#/definitions/x", "properties": { "y": { "$ref": "missing.json" } } }""")]
    [InlineData("""{ "$schema": "http://json-schema.org/draft-04/schema#", "if": { "$ref": "missing.json" } }""")]
    public void A_reference_under_a_keyword_that_is_not_in_effect_is_not_listed(string schemaText)
    {
        Validator validator = NewValidator((A, schemaText));

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void A_reference_in_a_schema_with_a_uri_of_its_own_is_listed_though_the_document_root_does_not_reach_it()
    {
        const string inner = "https://example.com/inner";
        Validator validator = NewValidator((A, $$"""{ "$defs": { "x": { "$id": "{{inner}}", "$ref": "missing.json" }, "y": { "$ref": "other-missing.json" } } }"""));

        Assert.Equal([(inner + "#/$ref", Missing)], List(validator));
        Assert.Equal((inner + "#/$ref", Missing), ThrownFor(validator, inner));
        Assert.Null(ThrownFor(validator, A));
    }

    // $dynamicRef and $recursiveRef.

    [Fact]
    public void A_dynamic_ref_that_names_nothing_is_listed()
    {
        Validator validator = NewValidator((A, """{ "items": { "$dynamicRef": "#none" }, "not": { "$dynamicRef": "missing.json#node" } }"""));

        Assert.Equal([(A + "#/items/$dynamicRef", A + "#none"), (A + "#/not/$dynamicRef", Missing + "#node")], List(validator));
    }

    [Fact]
    public void A_reference_reached_only_through_the_dynamic_scope_is_listed()
    {
        // Section 8.2.3.2 of the Core standard for 2020-12: evaluation from A resolves the $dynamicRef in B to the schema in A.
        Validator validator = NewValidator(
            (A, """{ "$ref": "b.json", "$defs": { "node": { "$dynamicAnchor": "node", "$ref": "missing.json" } } }"""),
            (B, """{ "$dynamicAnchor": "node", "properties": { "child": { "$dynamicRef": "#node" } } }"""));

        Assert.Equal([(A + "#/$defs/node/$ref", Missing)], List(validator));
        Assert.Equal((A + "#/$defs/node/$ref", Missing), ThrownFor(validator, A));
    }

    [Fact]
    public void A_dynamic_anchor_in_a_document_that_no_evaluation_meets_together_with_the_dynamic_ref_is_not_listed()
    {
        // No reference connects A and B, so a $dynamicRef in B never resolves to the schema in A. C has a missing schema of its own.
        Validator validator = NewValidator(
            (A, """{ "$defs": { "node": { "$dynamicAnchor": "node", "$ref": "missing.json" } } }"""),
            (B, """{ "$dynamicAnchor": "node", "properties": { "child": { "$dynamicRef": "#node" } } }"""),
            (C, """{ "$ref": "other-missing.json" }"""));

        Assert.Equal([(C + "#/$ref", OtherMissing)], List(validator));
        Assert.Null(ThrownFor(validator, A));
        Assert.Null(ThrownFor(validator, B));
    }

    [Fact]
    public void A_recursive_ref_is_followed_and_what_it_reaches_is_listed()
    {
        // Section 8.2.4.2 of the 2019-09 Core standard.
        Validator validator = NewValidator(
            (A, $$"""{ "$schema": "{{Draft201909}}", "$recursiveAnchor": true, "$ref": "b.json", "properties": { "x": { "$ref": "missing.json" } } }"""),
            (B, $$"""{ "$schema": "{{Draft201909}}", "$recursiveAnchor": true, "properties": { "child": { "$recursiveRef": "#" }, "y": { "$ref": "other-missing.json" } } }"""));

        Assert.Equal([(A + "#/properties/x/$ref", Missing), (B + "#/properties/y/$ref", OtherMissing)], List(validator));
    }

    [Fact]
    public void A_reference_reached_only_through_a_recursive_ref_is_listed()
    {
        // Section 8.2.4.2 of the 2019-09 Core standard. A reaches a schema inside B, and its $recursiveRef can then resolve to the root
        // of B. Only that brings the $dynamicRef of Q together with the $dynamicAnchor of T in one walk.
        (string, string)[] documents =
        [
            (A, $$"""{ "$schema": "{{Draft201909}}", "$recursiveAnchor": true, "items": { "$recursiveRef": "#" }, "allOf": [ { "$ref": "b.json#/$defs/x" }, { "$ref": "t.json" } ] }"""),
            (B, $$"""{ "$schema": "{{Draft201909}}", "$recursiveAnchor": true, "not": { "$ref": "q.json" }, "$defs": { "x": {} } }"""),
            ("https://example.com/q.json", """{ "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" } }"""),
            ("https://example.com/t.json", """{ "$defs": { "n": { "$dynamicAnchor": "n", "$ref": "missing.json" } } }"""),
        ];
        (string, string) expected = ("https://example.com/t.json#/$defs/n/$ref", Missing);

        Assert.Equal([expected], List(NewValidator(documents)));
        Assert.Equal(expected, ThrownFor(NewValidator(documents), A));
        Assert.All(documents[1..], document => Assert.Null(ThrownFor(NewValidator(documents), document.Item1)));
    }

    [Fact]
    public void A_document_embedded_in_another_has_the_schema_around_it_in_its_dynamic_scope()
    {
        const string b = """{ "$id": "https://example.com/b.json", "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" } }""";
        const string x = """ "x": { "$dynamicAnchor": "n", "$ref": "missing.json" } """;

        Validator apart = NewValidator((A, $$"""{ "$defs": { {{x}} } }"""), (B, b));
        Assert.Empty(apart.GetUnresolvableReferences());
        Assert.Null(ThrownFor(apart, B));

        Validator embedded = NewValidator((A, $$"""{ "$defs": { {{x}}, "y": {{b}} } }"""));
        Assert.Equal([(A + "#/$defs/x/$ref", Missing)], List(embedded));
        Assert.Equal((A + "#/$defs/x/$ref", Missing), ThrownFor(embedded, B));
    }

    // Only what one evaluation can reach is read.

    [Fact]
    public void Data_that_only_two_unconnected_documents_together_would_make_a_schema_is_not_read()
    {
        // The $dynamicRef in B would lead to the $dynamicAnchor in A only if one evaluation reached both, and none does. The value it
        // leads to from there is nested too deep to be read as a schema on this stack.
        const int depth = 1200;
        string nested = string.Concat(Enumerable.Repeat("""{"items":""", depth)) + "{}" + new string('}', depth);
        Validator validator = NewValidator(
            (A, $$"""{ "$defs": { "x": { "$dynamicAnchor": "n", "$ref": "#/unknown" } }, "unknown": {{nested}} }"""),
            (B, """{ "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" } }"""),
            (C, """{ "$ref": "missing.json" }"""));
        (string, string)[] list = [];
        string[] results = [];
        Exception? fault = null;
        Thread thread = new(
            () =>
            {
                try
                {
                    list = List(validator);
                    results = [Evaluate(validator, A), Evaluate(validator, B)];
                }
                catch (Exception exception)
                {
                    fault = exception;
                }
            },
            512 * 1024);
        thread.Start();
        thread.Join();

        Assert.Null(fault);
        Assert.Equal([(C + "#/$ref", Missing)], list);
        Assert.Equal(["True", "True"], results);
    }

    [Theory]
    [InlineData("""{ "$ref": "not a uri", "type": 42 }""")]
    [InlineData("""{ "$id": "https://example.com/b.json", "$schema": "relative" }""")]
    [InlineData("""{ "$ref": "other-missing.json" }""")]
    public void A_broken_value_that_only_two_unconnected_documents_together_would_make_a_schema_changes_nothing(string unknown)
    {
        Validator validator = NewValidator(
            (A, $$"""{ "$defs": { "x": { "$dynamicAnchor": "n", "$ref": "#/unknown" } }, "unknown": {{unknown}} }"""),
            (B, """{ "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" } }"""),
            (C, """{ "$ref": "missing.json" }"""));

        Assert.Equal([(C + "#/$ref", Missing)], List(validator));
        Assert.Equal("True", Evaluate(validator, A));
        Assert.Equal("True", Evaluate(validator, B));
    }

    /// <summary>Documents to add to a set in which nothing refers to them, or that change its first document, with a use of the dynamic scope.</summary>
    public static TheoryData<string, string?, string[]> UsesOfTheDynamicScope()
    {
        const string dynamicDocument = """{ "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" } }""";
        return new TheoryData<string, string?, string[]>
        {
            { "ring", null, [B, dynamicDocument] },
            { "ring", null, [B, dynamicDocument, C, """{ "$ref": "b.json", "$defs": { "x": { "$dynamicAnchor": "n", "type": "string" } } }"""] },
            { "ring", $$""", "items": { "$ref": "{{Draft202012}}" }""", [] },
            { "ring", """, "$dynamicAnchor": "n", "items": { "$dynamicRef": "#n" }""", [] },
            { "ring", """, "$ref": "b.json", "$defs": { "x": { "$dynamicAnchor": "n" } }""", [B, dynamicDocument] },
            { "star", null, [B, dynamicDocument, C, """{ "$ref": "b.json", "$defs": { "x": { "$dynamicAnchor": "n", "type": "string" } } }"""] },
        };
    }

    [Theory]
    [MemberData(nameof(UsesOfTheDynamicScope))]
    public void One_use_of_the_dynamic_scope_does_not_make_every_schema_be_read_again_for_each_document(string shape, string? addedToFirst, string[] addedDocuments)
    {
        // The star needs more documents before walks from each of them would show.
        int count = shape == "ring" ? 600 : 4000;
        Validator without = NewValidator(Documents(shape, count, null));
        Validator with = NewValidator([.. Documents(shape, count, addedToFirst), .. addedDocuments.Chunk(2).Select(pair => (pair[0], pair[1]))]);
        (string, string)[] expected = [("https://example.com/0#/not/$ref", Missing)];

        // The first call of the process also indexes the built-in meta-schemas.
        Assert.Equal(expected, List(without));
        Assert.Equal(expected, List(with));

        // Memory is counted and not time, so that other work on the machine changes nothing.
        Assert.InRange(AllocatedBytes(with), 1, 2 * AllocatedBytes(without));

        static long AllocatedBytes(Validator validator)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            validator.GetUnresolvableReferences();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        // In the ring each document refers to the next. In the star, half of the documents refer to the first of a chain of the others.
        static (string, string)[] Documents(string shape, int count, string? addedToFirst)
        {
            return Enumerable.Range(0, count).Select(number =>
            {
                int next = shape == "ring" ? (number + 1) % count : number >= count / 2 ? 0 : Math.Min(number + 1, (count / 2) - 1);
                string first = number == 0 ? $$""", "not": { "$ref": "missing.json" }{{addedToFirst}}""" : "";
                return ($"https://example.com/{number}", $$"""{ "properties": { "a": { "$ref": "{{next}}" }, "b": { "type": "string" } }{{first}} }""");
            }).ToArray();
        }
    }

    // What adding a schema can change.

    [Fact]
    public void A_fragment_can_name_something_once_the_meta_schema_of_its_document_is_added()
    {
        // Section 8.2.3 of the draft-07 Core standard makes an $id that is only a fragment a plain name. In 2020-12 it is not one.
        const string metaSchemaUri = "https://example.com/meta";
        Validator validator = NewValidator(
            (A, """{ "$ref": "b.json#foo" }"""),
            (B, $$"""{ "$schema": "{{metaSchemaUri}}", "definitions": { "x": { "$id": "#foo", "type": "integer" } } }"""));

        Assert.Equal([(A + "#/$ref", B + "#foo"), (B + "#/$schema", metaSchemaUri)], List(validator));

        validator.AddSchema(new Uri(metaSchemaUri), $$"""{ "$id": "{{metaSchemaUri}}", "$schema": "http://json-schema.org/draft-07/schema#" }""");

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(validator, A));
    }

    [Fact]
    public void The_base_uri_of_a_value_that_two_references_make_a_schema_comes_from_the_one_that_reaches_it_first()
    {
        // In R, "properties" has a property named "dependencies". One reference reads the object under it as a value inside the
        // schema with the id e.json, the other reads "properties" itself as a schema. The value under "foo" is a schema for both,
        // with the base URI of e.json for the first and of r.json for the second. The standard leaves a reference to such a value
        // undefined, in section 9.4.2 of the Core standard for 2020-12.
        const string draft03 = "http://json-schema.org/draft-03/schema#";
        const string zero = "https://example.com/0.json";
        (string, string)[] documents =
        [
            (A, $$"""{ "$schema": "{{draft03}}", "extends": { "$ref": "https://example.com/sub/e.json#/foo" } }"""),
            (zero, $$"""{ "$schema": "{{draft03}}", "extends": { "$ref": "https://example.com/r.json#/properties" } }"""),
            ("https://example.com/r.json", $$"""{ "$schema": "{{draft03}}", "properties": { "dependencies": { "id": "https://example.com/sub/e.json", "foo": { "$ref": "t.json" } } } }"""),
            ("https://example.com/t.json", "{}"),
        ];

        // Evaluate of A alone reaches the value through e.json, and after Evaluate of the other document it does not.
        Assert.Equal(("https://example.com/sub/e.json#/foo/$ref", "https://example.com/sub/t.json"), ThrownFor(NewValidator(documents), A));
        Validator evaluated = NewValidator(documents);
        Assert.Equal("True", Evaluate(evaluated, zero));
        Assert.Equal("True", Evaluate(evaluated, A));

        // The list reads the documents in the order of their URIs, so there the other document reaches the value first.
        Assert.Empty(NewValidator(documents).GetUnresolvableReferences());
    }

    // Older dialects.

    [Fact]
    public void A_draft_07_document_is_read_by_the_rules_of_draft_07()
    {
        // Section 8.3 of the draft-07 Core standard: the keywords next to $ref are ignored, so its $id is not an identifier.
        Validator validator = NewValidator((A, """
            {
              "$schema": "http://json-schema.org/draft-07/schema#",
              "$id": "https://example.org/base/",
              "dependencies": { "a": { "$ref": "one.json" } },
              "additionalProperties": { "$id": "https://example.net/", "$ref": "two.json", "not": { "$ref": "three.json" } }
            }
            """));

        Assert.Equal(
            [
                ("https://example.org/base/#/additionalProperties/$ref", "https://example.org/base/two.json"),
                ("https://example.org/base/#/dependencies/a/$ref", "https://example.org/base/one.json"),
            ],
            List(validator));
        Assert.NotNull(ThrownFor(validator, A));
    }

    [Fact]
    public void A_draft_04_document_is_read_by_the_rules_of_draft_04()
    {
        Validator validator = NewValidator((A, """
            {
              "$schema": "http://json-schema.org/draft-04/schema#",
              "id": "https://example.org/base/",
              "$id": "https://example.net/",
              "additionalItems": { "$ref": "ignored.json" },
              "items": [ { "id": "inner/", "properties": { "a": { "$ref": "one.json#/definitions/x" } } } ],
              "contains": { "$ref": "ignored.json" }
            }
            """));

        Assert.Equal(
            [
                ("https://example.org/base/#/additionalItems/$ref", "https://example.org/base/ignored.json"),
                ("https://example.org/base/inner/#/properties/a/$ref", "https://example.org/base/inner/one.json#/definitions/x"),
            ],
            List(validator));
        Assert.NotNull(ThrownFor(validator, A));
    }

    [Fact]
    public void The_default_dialect_of_the_options_is_used()
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft07 });
        validator.AddSchema(new Uri(A), """{ "items": [ { "$ref": "missing.json" } ], "prefixItems": [ { "$ref": "other-missing.json" } ] }""");

        Assert.Equal([(A + "#/items/0/$ref", Missing)], List(validator));
    }

    // Broken schemas.

    [Theory]
    [InlineData("""{ "$ref": "not a uri", "not": { "$ref": "missing.json" } }""", A + "#/not/$ref")]
    [InlineData("""{ "$ref": "#/$defs/Option<Path>", "not": { "$ref": "missing.json" } }""", A + "#/not/$ref")]
    [InlineData("""{ "$schema": "https://json-schema.org/draft/2019-09/schema", "$recursiveRef": "missing.json", "not": { "$ref": "missing.json" } }""", A + "#/not/$ref")]
    [InlineData("""{ "$ref": 42, "not": { "$ref": "missing.json" } }""", A + "#/not/$ref")]
    [InlineData("""{ "$schema": "relative", "not": { "$ref": "missing.json" } }""", null)]
    [InlineData("""{ "$schema": "HTTPS://json-schema.org/draft/2020-12/schema", "not": { "$ref": "missing.json" } }""", null)]
    [InlineData("""{ "$schema": "https://json-schema.org/draft/2020-12/meta/core#/$defs/anchorString", "not": { "$ref": "missing.json" } }""", null)]
    public void A_reference_that_is_not_one_the_keyword_allows_is_not_listed_and_does_not_throw(string schemaText, string? expectedKeywordLocation)
    {
        Validator validator = NewValidator((A, schemaText));

        // Evaluate refuses a $schema it cannot use before it follows a reference of that schema, so nothing is listed then.
        (string, string)[] expected = expectedKeywordLocation is null ? [] : [(expectedKeywordLocation, Missing)];
        Assert.Equal(expected, List(validator));
        if (expectedKeywordLocation is null)
        {
            Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(A), Parse("1")));
        }
    }

    [Fact]
    public void Two_documents_that_claim_one_uri_throw_the_exception_evaluate_throws()
    {
        Validator validator = NewValidator(
            (B, """{ "$id": "https://example.com/claimed", "$ref": "missing.json" }"""),
            (A, """{ "$id": "https://example.com/claimed" }"""));

        InvalidSchemaException listed = Assert.Throws<InvalidSchemaException>(validator.GetUnresolvableReferences);
        InvalidSchemaException listedAgain = Assert.Throws<InvalidSchemaException>(validator.GetUnresolvableReferences);

        // The exception of a listing closes nothing.
        validator.AddSchema(new Uri(C), "true");
        InvalidSchemaException evaluated = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri(A), Parse("1")));

        Assert.Equal(evaluated.Message, listed.Message);
        Assert.Equal(evaluated.Message, listedAgain.Message);
        Assert.Equal(evaluated.RetrievalUri, listed.RetrievalUri);
        Assert.Empty(listed.Errors);
    }

    [Fact]
    public void An_option_value_the_library_does_not_have_throws_as_evaluate_does()
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = (Dialect)99 });
        validator.AddSchema(new Uri(A), "true");

        Assert.Throws<ArgumentOutOfRangeException>(validator.GetUnresolvableReferences);
        Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(new Uri(A), Parse("1")));
    }

    // It changes nothing.

    [Fact]
    public void It_does_not_close_add_schema()
    {
        Validator validator = NewValidator((A, """{ "$ref": "missing.json" }"""));

        Assert.Single(validator.GetUnresolvableReferences());
        Assert.Single(validator.GetUnresolvableReferences());
        validator.AddSchema(new Uri(Missing), """{ "type": "string" }""");

        Assert.Empty(validator.GetUnresolvableReferences());
        Assert.False(validator.Evaluate(new Uri(A), Parse("1")).Valid);
    }

    [Fact]
    public void After_evaluate_it_gives_the_list_it_gave_before_and_add_schema_stays_closed()
    {
        (string, string)[] documents =
        [
            (A, """{ "$ref": "#/unknown", "unknown": { "$ref": "missing.json" } }"""),
            (B, """{ "type": "integer", "$defs": { "x": { "$ref": "other-missing.json" } } }"""),
        ];
        Validator validator = NewValidator(documents);
        (string, string)[] before = List(validator);

        Assert.Equal("True", Evaluate(validator, B));
        Assert.Equal(Evaluate(NewValidator(documents), A), Evaluate(validator, A));

        // Evaluate with this URI makes the value a schema for itself. The list does not cover it, before or after.
        Assert.NotNull(ThrownFor(validator, B + "#/$defs/x"));

        Assert.Equal([(A + "#/unknown/$ref", Missing)], before);
        Assert.Equal(before, List(validator));
        Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri(C), "true"));
        Assert.Equal(before, List(validator));
    }

    [Fact]
    public void A_reference_to_a_value_inside_a_built_in_meta_schema_changes_nothing_for_other_validators()
    {
        // The value of $vocabulary is not at a schema location. Reading it as a schema needs an index of the meta-schemas that is not shared.
        string insideMetaSchema = Draft202012 + "#/$vocabulary";
        (string, string)[] documents = [(A, $$"""{ "$ref": "{{insideMetaSchema}}", "not": { "$ref": "missing.json" } }""")];
        Validator validator = NewValidator(documents);

        Assert.Equal([(A + "#/not/$ref", Missing)], List(validator));
        Assert.Equal([(A + "#/not/$ref", Missing)], List(validator));
        Assert.Equal(Evaluate(NewValidator(documents), A), Evaluate(validator, A));

        Validator other = NewValidator((B, $$"""{ "$ref": "{{Draft202012}}" }"""));
        Assert.Empty(other.GetUnresolvableReferences());
        Assert.Equal("True", Evaluate(other, B, """{ "type": "string" }"""));
        Assert.StartsWith("False", Evaluate(other, B, """{ "type": 42 }"""), StringComparison.Ordinal);
    }

    [Fact]
    public void Calls_from_sixteen_threads_give_one_list_and_change_no_result()
    {
        const int threadCount = 16;
        (string, string)[] documents =
        [
            (A, """{ "$ref": "b.json", "$defs": { "node": { "$dynamicAnchor": "node", "$ref": "missing.json" } } }"""),
            (B, """{ "$dynamicAnchor": "node", "properties": { "child": { "$dynamicRef": "#node" } } }"""),
            (C, """{ "$ref": "#/unknown", "unknown": { "type": "string" } }"""),
        ];
        (string, string)[] expectedList = [(A + "#/$defs/node/$ref", Missing)];
        string[] expectedResults = new[] { A, B, C }.Select(uri => Evaluate(NewValidator(documents), uri, """{ "child": 1 }""")).ToArray();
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

                    // Every other thread evaluates too, on the same validator.
                    int document = (number + round) % 3;
                    if (number % 2 == 0 && Evaluate(validator, new[] { A, B, C }[document], """{ "child": 1 }""") != expectedResults[document])
                    {
                        found.Add("another result");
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
        Assert.Equal(expectedResults, new[] { A, B, C }.Select(uri => Evaluate(validator, uri, """{ "child": 1 }""")));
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
                    validator.AddSchema(new Uri($"https://example.com/{number:D4}"), $$"""{ "$ref": "missing-{{number:D4}}" }""");
                }
            }
            catch (Exception exception)
            {
                fault = exception;
            }
        });

        adding.Start();
        int last;
        do
        {
            // The documents are added in the order of their URIs, so the list is always the first ones, with no gap.
            (string, string)[] list = List(validator);
            last = list.Length;
            Assert.Equal(Enumerable.Range(0, last).Select(number => ($"https://example.com/{number:D4}#/$ref", $"https://example.com/missing-{number:D4}")), list);
        }
        while (adding.IsAlive);
        adding.Join();

        Assert.Null(fault);
        Assert.Equal(documentCount, validator.GetUnresolvableReferences().Count);
    }

    // Agreement with Evaluate.

    /// <summary>Sets of documents, each with the number of entries its list has.</summary>
    public static TheoryData<int, string[]> DocumentSets()
    {
        // Each set is a list of retrieval URI, schema text, retrieval URI, schema text and so on.
        return new TheoryData<int, string[]>
        {
            { 0, [A, "true"] },
            { 0, [A, """{ "$ref": "b.json", "$defs": { "x": true } }""", B, """{ "$ref": "a.json#/$defs/x" }""", C, """{ "$ref": "b.json" }"""] },
            { 2, [A, """{ "$defs": { "x": true }, "allOf": [ { "$ref": "b.json" }, { "$ref": "m1.json" } ] }""", B, """{ "$ref": "m2.json" }"""] },
            { 3, [A, """{ "$ref": "c.json", "properties": { "x": { "$ref": "m1.json" } } }""", B, """{ "$ref": "a.json#/$defs/no" }""", C, """{ "items": { "$ref": "b.json#no" } }"""] },
            { 1, [A, """{ "$schema": "https://example.com/c.json" }""", B, """{ "$ref": "a.json" }""", C, """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": "m1.json" }"""] },
            { 1, [A, """{ "$schema": "https://example.com/m-schema", "$ref": "m1.json" }""", B, """{ "$ref": "a.json" }"""] },
            { 2, [A, """{ "$schema": "https://example.com/m-schema", "$defs": { "x": { "$id": "inner", "$schema": "https://example.com/m-inner", "$ref": "m1.json" } } }""", B, """{ "$ref": "inner" }"""] },
            { 1, [A, """{ "$defs": { "x": { "$id": "inner", "$schema": "https://example.com/meta" } } }""", B, """{ "$id": "https://example.com/meta", "$schema": "https://json-schema.org/draft/2019-09/schema", "$ref": "m1.json" }"""] },
            { 1, [A, """{ "$schema": "https://example.com/meta" }""", B, """{ "$schema": "https://example.com/m-schema", "$defs": { "x": { "$id": "https://example.com/meta" } } }"""] },
            { 2, [A, """{ "$ref": "b.json", "$defs": { "n": { "$dynamicAnchor": "node", "$ref": "m1.json" } } }""", B, """{ "$dynamicAnchor": "node", "properties": { "c": { "$dynamicRef": "#node" } } }""", C, """{ "$defs": { "n": { "$dynamicAnchor": "node", "$ref": "m2.json" } }, "$ref": "m3.json" }"""] },
            { 2, [A, """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "$recursiveAnchor": true, "$ref": "b.json#/$defs/x" }""", B, """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "$recursiveAnchor": true, "$ref": "m1.json", "$defs": { "x": { "not": { "$recursiveRef": "#" }, "items": { "$ref": "m2.json" } } } }"""] },
            { 1, [A, """{ "$schema": "http://json-schema.org/draft-07/schema#", "definitions": { "x": { "$id": "#x", "$ref": "m0.json" }, "y": { "$id": "y.json", "items": { "$ref": "m1.json" } } }, "items": { "$ref": "#/definitions/y" } }"""] },
            { 2, [A, """{ "$schema": "http://json-schema.org/draft-04/schema#", "id": "https://example.org/r/", "items": { "$ref": "m1.json" } }""", B, """{ "$schema": "http://json-schema.org/draft-03/schema#", "extends": { "$ref": "m2.json" }, "type": [ "string", { "$ref": "https://example.org/r/" } ] }"""] },
            { 2, [A, """{ "$ref": "not a uri", "items": { "$ref": "m1.json" } }""", B, """{ "allOf": [ { "$ref": "a.json" }, { "$ref": "m2.json" } ] }"""] },
            { 1, [A, """{ "$schema": "HTTP://example.com/m-schema", "$ref": "m1.json" }""", B, """{ "$ref": "m2.json", "items": { "$ref": "a.json" } }"""] },
            { 1, [A, """{ "type": 42, "$ref": "m1.json" }""", B, """{ "$ref": "a.json" }"""] },
        };
    }

    [Theory]
    [MemberData(nameof(DocumentSets))]
    public void The_list_agrees_with_evaluate_and_does_not_depend_on_the_order_schemas_are_added_in(int expectedCount, string[] urisAndTexts)
    {
        (string RetrievalUri, string SchemaText)[] documents = urisAndTexts.Chunk(2).Select(pair => (pair[0], pair[1])).ToArray();
        (string, string)[] expected = List(NewValidator(documents));
        Assert.Equal(expectedCount, expected.Length);

        foreach ((string RetrievalUri, string SchemaText)[] ordered in Orders(documents))
        {
            Validator listing = NewValidator(ordered);
            Assert.Equal(expected, List(listing));

            foreach ((string retrievalUri, _) in documents)
            {
                // A validator that evaluates only this, one that listed first, and one that listed and evaluated the others first.
                (string, string)? thrown = ThrownFor(NewValidator(ordered), retrievalUri);
                if (thrown is not null)
                {
                    Assert.Contains(thrown.Value, expected);
                }

                Assert.Equal(Evaluate(NewValidator(ordered), retrievalUri), Evaluate(listing, retrievalUri));
                Assert.Equal(expected, List(listing));
            }
        }
    }

    private static IEnumerable<(string, string)[]> Orders((string, string)[] documents)
    {
        if (documents.Length < 2)
        {
            yield return documents;
            yield break;
        }

        for (int first = 0; first < documents.Length; first++)
        {
            foreach ((string, string)[] rest in Orders([.. documents[..first], .. documents[(first + 1)..]]))
            {
                yield return [documents[first], .. rest];
            }
        }
    }

    /// <summary>
    /// Finds by Evaluate alone what the list should be, for generated documents. Evaluate names one reference at a time, so each one it
    /// names is changed to name a schema that is there, and Evaluate is called again, until it names none. A changed reference
    /// reaches nothing else, so what is collected is every reference Evaluate can complain about, and only those.
    /// </summary>
    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    [InlineData(Dialect.Draft07)]
    [InlineData(Dialect.Draft04)]
    public void For_generated_documents_the_list_is_exactly_what_evaluate_complains_about(Dialect dialect)
    {
        Random random = new(20 + (int)dialect);
        int listed = 0;
        int emptyLists = 0;
        for (int set = 0; set < 150; set++)
        {
            Dictionary<string, JsonObject> documents = [];
            Dictionary<string, JsonObject> resources = [];
            int documentCount = random.Next(1, 5);
            for (int number = 0; number < documentCount; number++)
            {
                string uri = $"https://example.com/{number}";
                documents.Add(uri, NewDocument(random, dialect, uri, documentCount, resources));
            }

            ValidatorOptions options = new() { DefaultDialect = dialect };
            Validator NewGeneratedValidator()
            {
                Validator validator = new(options);
                foreach ((string uri, JsonObject document) in documents)
                {
                    validator.AddSchema(new Uri(uri), document.ToJsonString());
                }

                return validator;
            }

            string text = string.Join("\n", documents.Select(document => $"{document.Key} {document.Value.ToJsonString()}"));
            (string, string)[] actual = List(NewGeneratedValidator());

            HashSet<(string AbsoluteKeywordLocation, string Reference)> complaints = [];
            foreach (string uri in resources.Keys)
            {
                while (ThrownFor(NewGeneratedValidator(), uri) is (string AbsoluteKeywordLocation, string Reference) thrown)
                {
                    Assert.True(complaints.Add(thrown), $"Evaluate still names {thrown} after it was changed.\n{text}");
                    PointAtSchemaThatIsThere(resources, thrown.AbsoluteKeywordLocation, dialect);
                }
            }

            (string, string)[] expected = complaints
                .OrderBy(entry => entry.AbsoluteKeywordLocation, StringComparer.Ordinal)
                .ThenBy(entry => entry.Reference, StringComparer.Ordinal)
                .ToArray();
            Assert.True(expected.SequenceEqual(actual), $"Evaluate: {string.Join(", ", expected)}\nList: {string.Join(", ", actual)}\n{text}");
            listed += actual.Length;
            emptyLists += actual.Length == 0 ? 1 : 0;
        }

        // The sets are of both kinds, so the comparison is not of empty lists only.
        Assert.InRange(listed, 100, int.MaxValue);
        Assert.InRange(emptyLists, 1, 149);
    }

    private static string DefinitionsKeyword(Dialect dialect)
    {
        return dialect is Dialect.Draft202012 or Dialect.Draft201909 ? "$defs" : "definitions";
    }

    /// <summary>A document with a definition "there" that is always valid, and definitions and properties with references.</summary>
    private static JsonObject NewDocument(Random random, Dialect dialect, string uri, int documentCount, Dictionary<string, JsonObject> resources)
    {
        JsonObject document = NewSchema(random, dialect, documentCount);
        JsonObject definitions = new() { ["there"] = new JsonObject() };

        // Section 8.3 of the draft-07 Core standard: definitions next to $ref is ignored, so an identifier in it gives no URI.
        bool definitionsAreRead = dialect is Dialect.Draft202012 or Dialect.Draft201909 || !document.ContainsKey("$ref");
        foreach (string name in new[] { "p", "q" })
        {
            JsonObject definition = NewSchema(random, dialect, documentCount);
            if (definitionsAreRead && random.Next(3) == 0 && !definition.ContainsKey("$ref"))
            {
                // A schema with a URI of its own, with its own definition "there".
                string innerUri = $"{uri}{name}";
                definition[dialect == Dialect.Draft04 ? "id" : "$id"] = innerUri;
                definition[DefinitionsKeyword(dialect)] = new JsonObject { ["there"] = new JsonObject() };
                resources.Add(innerUri, definition);
            }
            else if (dialect == Dialect.Draft202012 && random.Next(2) == 0)
            {
                definition["$dynamicAnchor"] = name == "p" ? "node" : "leaf";
            }

            definitions[name] = definition;
        }

        document[DefinitionsKeyword(dialect)] = definitions;
        if (dialect == Dialect.Draft201909 && random.Next(2) == 0)
        {
            document["$recursiveAnchor"] = true;
        }

        resources.Add(uri, document);
        return document;
    }

    private static JsonObject NewSchema(Random random, Dialect dialect, int documentCount)
    {
        JsonObject schema = [];
        foreach (string keyword in new[] { "not", "additionalProperties", "unknown", "then" })
        {
            if (random.Next(4) == 0)
            {
                schema[keyword] = new JsonObject { ["$ref"] = NewReference(random, dialect, documentCount) };
            }
        }

        if (random.Next(3) == 0)
        {
            schema["$ref"] = NewReference(random, dialect, documentCount);
        }

        if (dialect == Dialect.Draft202012 && random.Next(3) == 0)
        {
            schema["$dynamicRef"] = random.Next(2) == 0 ? "#node" : $"https://example.com/{random.Next(documentCount)}#leaf";
        }

        if (dialect == Dialect.Draft201909 && random.Next(3) == 0)
        {
            schema["$recursiveRef"] = "#";
        }

        return schema;
    }

    private static string NewReference(Random random, Dialect dialect, int documentCount)
    {
        string document = $"https://example.com/{random.Next(documentCount)}";
        string definitions = DefinitionsKeyword(dialect);
        return random.Next(8) switch
        {
            0 => $"https://example.com/missing-{random.Next(3)}",
            1 => $"{document}#/{definitions}/none",
            2 => $"{document}#/unknown",
            3 => $"{document}p",
            4 => document,
            5 => $"{document}#/{definitions}/p",
            6 => $"{document}#/{definitions}/q",
            _ => $"#/{definitions}/there",
        };
    }

    private static void PointAtSchemaThatIsThere(Dictionary<string, JsonObject> resources, string absoluteKeywordLocation, Dialect dialect)
    {
        string[] parts = absoluteKeywordLocation.Split('#');
        string[] tokens = parts[1].Split('/')[1..];
        JsonObject holder = resources[parts[0]];
        foreach (string token in tokens[..^1])
        {
            holder = holder[token]!.AsObject();
        }

        Assert.True(holder.ContainsKey(tokens[^1]));
        holder[tokens[^1]] = $"#/{DefinitionsKeyword(dialect)}/there";
    }

    // The public members.

    [Fact]
    public void The_public_members_have_the_expected_types_and_a_program_cannot_make_an_entry()
    {
        Assert.Equal(typeof(IReadOnlyList<UnresolvableReference>), typeof(Validator).GetMethod("GetUnresolvableReferences", Type.EmptyTypes)?.ReturnType);

        Type type = typeof(UnresolvableReference);
        Assert.True(type.IsPublic);
        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors());
        PropertyInfo[] properties = type.GetProperties();
        Assert.Equal(["AbsoluteKeywordLocation", "Reference", "ReferenceWithoutFragment"], properties.Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.All(properties, property =>
        {
            Assert.Equal(typeof(string), property.PropertyType);
            Assert.False(property.CanWrite);
        });
    }
}
