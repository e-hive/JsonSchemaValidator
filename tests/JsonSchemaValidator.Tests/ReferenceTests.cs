using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// References and identifiers: $ref, $dynamicRef, $id, $anchor and $dynamicAnchor. Expected results come from
/// sections 8.2 and 9 of the JSON Schema Core standard for 2020-12. The order of units is not promised, so no test
/// depends on it.
/// </summary>
public class ReferenceTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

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

    private static EvaluationResult Evaluate(string schemaText, string instanceJson)
    {
        return NewValidator((Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static void AssertValid(EvaluationResult result)
    {
        Assert.True(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.Empty(result.Errors);
    }

    private static List<(string, string, string)> SortedUnits(IEnumerable<(string KeywordLocation, string InstanceLocation, string AbsoluteKeywordLocation)> units)
    {
        return units
            .Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation))
            .OrderBy(unit => unit.KeywordLocation, StringComparer.Ordinal)
            .ThenBy(unit => unit.InstanceLocation, StringComparer.Ordinal)
            .ThenBy(unit => unit.AbsoluteKeywordLocation, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Asserts that the result is not valid and that its units are exactly the given ones, in any order. Each unit
    /// is a keyword location, an instance location and an absolute keyword location.
    /// </summary>
    private static void AssertUnits(EvaluationResult result, params (string KeywordLocation, string InstanceLocation, string AbsoluteKeywordLocation)[] expected)
    {
        Assert.False(result.Valid);
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));

        List<(string, string, string)> actual = SortedUnits(result.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation)));

        Assert.Equal(SortedUnits(expected), actual);
    }

    // $ref to the root, to $defs and to a JSON Pointer with escaped and percent-encoded characters.

    [Fact]
    public void A_ref_to_the_root_applies_the_whole_schema_again()
    {
        const string schemaText = """{ "type": "object", "properties": { "child": { "$ref": "#" } } }""";

        AssertValid(Evaluate(schemaText, """{ "child": { "child": {} } }"""));
        AssertUnits(
            Evaluate(schemaText, """{ "child": 1 }"""),
            ("/properties", "", Base + "#/properties"),
            ("/properties/child/$ref", "/child", Base + "#/properties/child/$ref"),
            ("/properties/child/$ref/type", "/child", Base + "#/type"));
    }

    [Fact]
    public void A_ref_to_a_definition_applies_the_definition()
    {
        const string schemaText = """{ "$defs": { "positive": { "minimum": 0 } }, "$ref": "#/$defs/positive" }""";

        AssertValid(Evaluate(schemaText, "1"));
        AssertUnits(
            Evaluate(schemaText, "-1"),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/minimum", "", Base + "#/$defs/positive/minimum"));
    }

    // The key is written as JSON string content. The reference is the JSON Pointer in URI fragment form, as
    // RFC 6901 sections 3, 4 and 6 describe it: "~1" is "/", "~0" is "~", and a character the URI fragment does not
    // allow is percent-encoded. The absolute keyword location uses the same fragment form.
    [Theory]
    [InlineData("a/b", "#/$defs/a~1b", "#/$defs/a~1b/type")]
    [InlineData("t~d", "#/$defs/t~0d", "#/$defs/t~0d/type")]
    [InlineData("~1", "#/$defs/~01", "#/$defs/~01/type")]
    [InlineData("percent%field", "#/$defs/percent%25field", "#/$defs/percent%25field/type")]
    [InlineData("quote\\\"field", "#/$defs/quote%22field", "#/$defs/quote%22field/type")]
    [InlineData("with space", "#/$defs/with%20space", "#/$defs/with%20space/type")]
    public void A_ref_with_escaped_and_percent_encoded_pointer_tokens_finds_the_definition(string keyAsJsonContent, string reference, string expectedFragment)
    {
        string schemaText = "{ \"$defs\": { \"" + keyAsJsonContent + "\": { \"type\": \"integer\" } }, \"$ref\": \"" + reference + "\" }";

        AssertValid(Evaluate(schemaText, "1"));
        AssertUnits(
            Evaluate(schemaText, "\"text\""),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/type", "", Base + expectedFragment));
    }

    [Fact]
    public void A_ref_to_a_nested_pointer_into_an_items_schema_finds_it()
    {
        const string schemaText = """{ "properties": { "list": { "items": { "type": "integer" } } }, "$ref": "#/properties/list/items" }""";

        AssertValid(Evaluate(schemaText, "1"));
        AssertUnits(
            Evaluate(schemaText, "\"text\""),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/type", "", Base + "#/properties/list/items/type"));
    }

    // $ref with sibling keywords. In 2020-12 both apply (Core section 8.2.3.1).

    [Fact]
    public void A_ref_and_its_sibling_keywords_both_apply()
    {
        const string schemaText = """{ "$defs": { "atLeastFive": { "minimum": 5 } }, "$ref": "#/$defs/atLeastFive", "maximum": 10 }""";

        AssertValid(Evaluate(schemaText, "7"));
        AssertUnits(
            Evaluate(schemaText, "3"),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/minimum", "", Base + "#/$defs/atLeastFive/minimum"));
        AssertUnits(
            Evaluate(schemaText, "11"),
            ("/maximum", "", Base + "#/maximum"));
    }

    // $ref to an $anchor.

    [Fact]
    public void A_ref_to_an_anchor_finds_the_schema_with_that_anchor()
    {
        const string schemaText = """{ "$defs": { "a": { "$anchor": "positive", "minimum": 0 } }, "$ref": "#positive" }""";

        AssertValid(Evaluate(schemaText, "1"));
        AssertUnits(
            Evaluate(schemaText, "-1"),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/minimum", "", Base + "#/$defs/a/minimum"));
    }

    [Fact]
    public void A_ref_to_an_anchor_in_an_embedded_resource_uses_that_resource_as_the_base()
    {
        // The anchor "text" belongs to the resource https://example.com/folder/inner.json, not to the root resource.
        const string schemaText = """
            {
              "$defs": {
                "inner": { "$id": "folder/inner.json", "$defs": { "a": { "$anchor": "text", "type": "string" } } }
              },
              "$ref": "folder/inner.json#text"
            }
            """;

        AssertValid(Evaluate(schemaText, "\"text\""));
        AssertUnits(
            Evaluate(schemaText, "1"),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/type", "", "https://example.com/folder/inner.json#/$defs/a/type"));
    }

    // Relative $ref between documents, and absolute keyword locations in another document.

    private const string FirstDocumentUri = "https://example.com/schemas/a.json";

    private static readonly (string, string)[] DocumentsWithRelativeReferences =
    [
        (FirstDocumentUri, """{ "properties": { "b": { "$ref": "b.json" }, "c": { "$ref": "../shared/c.json#/$defs/text" } } }"""),
        ("https://example.com/schemas/b.json", """{ "type": "integer" }"""),
        ("https://example.com/shared/c.json", """{ "$defs": { "text": { "type": "string" } } }"""),
    ];

    [Fact]
    public void A_relative_ref_finds_another_added_document()
    {
        Validator validator = NewValidator(DocumentsWithRelativeReferences);
        Uri schemaUri = new(FirstDocumentUri);

        AssertValid(validator.Evaluate(schemaUri, Parse("""{ "b": 1, "c": "text" }""")));
        AssertUnits(
            validator.Evaluate(schemaUri, Parse("""{ "b": "text", "c": 1 }""")),
            ("/properties", "", FirstDocumentUri + "#/properties"),
            ("/properties/b/$ref", "/b", FirstDocumentUri + "#/properties/b/$ref"),
            ("/properties/b/$ref/type", "/b", "https://example.com/schemas/b.json#/type"),
            ("/properties/c/$ref", "/c", FirstDocumentUri + "#/properties/c/$ref"),
            ("/properties/c/$ref/type", "/c", "https://example.com/shared/c.json#/$defs/text/type"));
    }

    // $ref resolved against a nested $id. Each test also adds a decoy document at the URI the reference would
    // name if it were resolved against the wrong base, so a wrong base gives a different answer.

    [Fact]
    public void A_ref_is_resolved_against_a_nested_id_that_is_a_relative_path()
    {
        // "folder/inner.json" resolves against https://example.com/root.json to https://example.com/folder/inner.json.
        // "leaf.json" inside it resolves to https://example.com/folder/leaf.json (Core sections 8.2.1 and 9.1.1).
        const string root = "https://example.com/root.json";
        const string rootText = """
            {
              "$defs": {
                "inner": {
                  "$id": "folder/inner.json",
                  "$defs": { "leaf": { "$id": "leaf.json", "type": "string" } },
                  "$ref": "leaf.json"
                }
              },
              "$ref": "folder/inner.json"
            }
            """;
        Validator validator = NewValidator((root, rootText), ("https://example.com/leaf.json", """{ "type": "integer" }"""));

        AssertValid(validator.Evaluate(new Uri(root), Parse("\"text\"")));
        AssertUnits(
            validator.Evaluate(new Uri(root), Parse("1")),
            ("/$ref", "", root + "#/$ref"),
            ("/$ref/$ref", "", "https://example.com/folder/inner.json#/$ref"),
            ("/$ref/$ref/type", "", "https://example.com/folder/leaf.json#/type"));
    }

    [Fact]
    public void A_ref_is_resolved_against_a_nested_id_that_is_an_absolute_uri()
    {
        const string schemaText = """
            {
              "$defs": {
                "x": {
                  "$id": "https://other.example.org/schemas/x.json",
                  "$defs": { "y": { "$id": "y.json", "type": "string" } },
                  "$ref": "y.json"
                }
              },
              "$ref": "https://other.example.org/schemas/x.json"
            }
            """;
        Validator validator = NewValidator((Base, schemaText), ("https://example.com/y.json", """{ "type": "integer" }"""));

        AssertValid(validator.Evaluate(SchemaUri, Parse("\"text\"")));
        AssertUnits(
            validator.Evaluate(SchemaUri, Parse("1")),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/$ref", "", "https://other.example.org/schemas/x.json#/$ref"),
            ("/$ref/$ref/type", "", "https://other.example.org/schemas/y.json#/type"));
    }

    [Fact]
    public void A_ref_is_resolved_against_a_nested_id_that_is_a_urn()
    {
        // Inside the resource with the urn identifier, "#/$defs/text" is that resource's own definition.
        // The root has a definition with the same name and another type, so a wrong base gives another answer.
        const string urn = "urn:uuid:deadbeef-1234-ffff-ffff-4321feebdaed";
        const string schemaText = """
            {
              "$defs": {
                "text": { "type": "integer" },
                "x": {
                  "$id": "urn:uuid:deadbeef-1234-ffff-ffff-4321feebdaed",
                  "$defs": { "text": { "type": "string" } },
                  "$ref": "#/$defs/text"
                }
              },
              "$ref": "urn:uuid:deadbeef-1234-ffff-ffff-4321feebdaed"
            }
            """;

        AssertValid(Evaluate(schemaText, "\"text\""));
        AssertUnits(
            Evaluate(schemaText, "1"),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/$ref", "", urn + "#/$ref"),
            ("/$ref/$ref/type", "", urn + "#/$defs/text/type"));
    }

    [Fact]
    public void A_document_whose_root_id_is_a_urn_is_reached_by_that_urn()
    {
        const string urn = "urn:uuid:12345678-1234-ffff-ffff-4321feebdaed";
        Validator validator = NewValidator(
            ("https://example.com/urn-document.json", "{ \"$id\": \"" + urn + "\", \"type\": \"string\" }"),
            (Base, "{ \"properties\": { \"a\": { \"$ref\": \"" + urn + "\" } } }"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "a": "text" }""")));
        AssertUnits(
            validator.Evaluate(SchemaUri, Parse("""{ "a": 1 }""")),
            ("/properties", "", Base + "#/properties"),
            ("/properties/a/$ref", "/a", Base + "#/properties/a/$ref"),
            ("/properties/a/$ref/type", "/a", urn + "#/type"));
    }

    // A document reached by its $id when the retrieval URI is different.

    private const string CanonicalPersonUri = "https://example.com/canonical/person.json";

    private static readonly (string, string)[] DocumentsWithCanonicalIdentifiers =
    [
        ("https://example.com/retrieved/person.json", """{ "$id": "https://example.com/canonical/person.json", "properties": { "address": { "$ref": "address.json" } }, "required": [ "name" ] }"""),
        ("https://example.com/canonical/address.json", """{ "type": "object" }"""),
        ("https://example.com/retrieved/address.json", """{ "type": "string" }"""),
        (Base, """{ "$ref": "https://example.com/canonical/person.json" }"""),
    ];

    [Fact]
    public void A_document_is_reached_by_its_id_and_its_relative_refs_resolve_against_that_id()
    {
        // "address.json" inside person resolves against its $id, so it names the object schema, not the decoy that
        // sits next to the retrieval URI.
        Validator validator = NewValidator(DocumentsWithCanonicalIdentifiers);

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "name": "n", "address": {} }""")));
        AssertUnits(
            validator.Evaluate(SchemaUri, Parse("""{ "address": "street" }""")),
            ("/$ref", "", Base + "#/$ref"),
            ("/$ref/required", "", CanonicalPersonUri + "#/required"),
            ("/$ref/properties", "", CanonicalPersonUri + "#/properties"),
            ("/$ref/properties/address/$ref", "/address", CanonicalPersonUri + "#/properties/address/$ref"),
            ("/$ref/properties/address/$ref/type", "/address", "https://example.com/canonical/address.json#/type"));
    }

    // The schemaUri argument of Evaluate in every form it may have: the retrieval URI or the $id, each also with a fragment.

    private const string RetrievedUri = "https://example.com/retrieved.json";

    private const string CanonicalUri = "https://example.com/canonical.json";

    private const string SchemaWithIdentifiers = """
        {
          "$id": "https://example.com/canonical.json",
          "$defs": { "positive": { "$anchor": "positive", "minimum": 0 } },
          "type": "integer"
        }
        """;

    [Theory]
    [InlineData(RetrievedUri)]
    [InlineData(CanonicalUri)]
    [InlineData(RetrievedUri + "#")]
    [InlineData(CanonicalUri + "#")]
    public void Schema_uri_that_names_the_root_evaluates_the_root(string schemaUri)
    {
        Validator validator = NewValidator((RetrievedUri, SchemaWithIdentifiers));

        AssertValid(validator.Evaluate(new Uri(schemaUri), Parse("-1")));
        AssertUnits(
            validator.Evaluate(new Uri(schemaUri), Parse("\"text\"")),
            ("/type", "", CanonicalUri + "#/type"));
    }

    [Theory]
    [InlineData(RetrievedUri + "#/$defs/positive")]
    [InlineData(CanonicalUri + "#/$defs/positive")]
    [InlineData(RetrievedUri + "#positive")]
    [InlineData(CanonicalUri + "#positive")]
    public void Schema_uri_with_a_fragment_evaluates_only_the_schema_the_fragment_names(string schemaUri)
    {
        // The keyword location follows the path evaluation took, which starts at the named schema.
        // The absolute keyword location is in the resource, which is https://example.com/canonical.json.
        Validator validator = NewValidator((RetrievedUri, SchemaWithIdentifiers));

        AssertValid(validator.Evaluate(new Uri(schemaUri), Parse("\"text\"")));
        AssertValid(validator.Evaluate(new Uri(schemaUri), Parse("1")));
        AssertUnits(
            validator.Evaluate(new Uri(schemaUri), Parse("-1")),
            ("/minimum", "", CanonicalUri + "#/$defs/positive/minimum"));
    }

    // The order of AddSchema calls does not change any result.

    public static TheoryData<string> InstancesForTheOrderTest => new()
    {
        """{ "b": 1, "c": "text" }""",
        """{ "b": "text", "c": 1 }""",
        """{ "b": [], "c": {} }""",
        "5",
    };

    [Theory]
    [MemberData(nameof(InstancesForTheOrderTest))]
    public void The_order_of_add_schema_calls_does_not_change_the_result(string instanceJson)
    {
        (string, string)[] forwards = DocumentsWithRelativeReferences;
        (string, string)[] backwards = forwards.Reverse().ToArray();

        EvaluationResult first = NewValidator(forwards).Evaluate(new Uri(FirstDocumentUri), Parse(instanceJson));
        EvaluationResult second = NewValidator(backwards).Evaluate(new Uri(FirstDocumentUri), Parse(instanceJson));

        Assert.Equal(first.Valid, second.Valid);
        Assert.Equal(
            SortedUnits(first.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation))),
            SortedUnits(second.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation))));
    }

    [Theory]
    [InlineData("""{ "name": "n", "address": {} }""")]
    [InlineData("""{ "address": "street" }""")]
    public void The_order_of_add_schema_calls_does_not_change_the_result_when_documents_are_reached_by_id(string instanceJson)
    {
        (string, string)[] forwards = DocumentsWithCanonicalIdentifiers;
        (string, string)[] backwards = forwards.Reverse().ToArray();

        EvaluationResult first = NewValidator(forwards).Evaluate(SchemaUri, Parse(instanceJson));
        EvaluationResult second = NewValidator(backwards).Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(first.Valid, second.Valid);
        Assert.Equal(
            SortedUnits(first.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation))),
            SortedUnits(second.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation, unit.AbsoluteKeywordLocation))));
    }

    // A reference cycle between two documents that goes down into the instance evaluates normally.

    [Fact]
    public void A_reference_cycle_between_two_documents_evaluates()
    {
        const string first = "https://example.com/first.json";
        const string second = "https://example.com/second.json";
        Validator validator = NewValidator(
            (first, """{ "type": "object", "properties": { "b": { "$ref": "second.json" } } }"""),
            (second, """{ "type": "object", "properties": { "a": { "$ref": "first.json" } } }"""));

        AssertValid(validator.Evaluate(new Uri(first), Parse("""{ "b": { "a": { "b": {} } } }""")));
        AssertUnits(
            validator.Evaluate(new Uri(first), Parse("""{ "b": { "a": 1 } }""")),
            ("/properties", "", first + "#/properties"),
            ("/properties/b/$ref", "/b", first + "#/properties/b/$ref"),
            ("/properties/b/$ref/properties", "/b", second + "#/properties"),
            ("/properties/b/$ref/properties/a/$ref", "/b/a", second + "#/properties/a/$ref"),
            ("/properties/b/$ref/properties/a/$ref/type", "/b/a", first + "#/type"));
    }

    // A recursive schema on an instance nested 500 levels deep. This runs in a separate process, because a library
    // that recurses too deeply would overflow the stack and end the test run. See IsolatedEvaluation.

    private static string NestedInstance(int levels, string innermost)
    {
        StringBuilder builder = new();
        for (int level = 0; level < levels; level++)
        {
            builder.Append("{\"child\":");
        }

        builder.Append(innermost);
        builder.Append('}', levels);
        return builder.ToString();
    }

    [Fact]
    public void A_recursive_schema_evaluates_an_instance_nested_500_levels_deep()
    {
        const string schemaText = """{ "type": "object", "properties": { "child": { "$ref": "#" } } }""";

        string validInstance = NestedInstance(500, "{}");
        string instanceThatIsNotValid = NestedInstance(500, "1");

        // The nesting must fit the parser limit that the child program uses.
        using (JsonDocument.Parse(validInstance, new JsonDocumentOptions { MaxDepth = 1000 }))
        {
        }

        Assert.Equal(IsolatedOutcomeKind.Valid, IsolatedEvaluation.Run([ (Base, schemaText) ], Base, validInstance).Kind);
        Assert.Equal(IsolatedOutcomeKind.NotValid, IsolatedEvaluation.Run([ (Base, schemaText) ], Base, instanceThatIsNotValid).Kind);
    }

    // Keyword locations through one and through two references.

    [Fact]
    public void Keyword_location_goes_through_two_references()
    {
        const string schemaText = """
            {
              "$defs": {
                "list": { "items": { "$ref": "#/$defs/text" } },
                "text": { "type": "string" }
              },
              "properties": { "a": { "$ref": "#/$defs/list" } }
            }
            """;

        AssertValid(Evaluate(schemaText, """{ "a": [ "x", "y" ] }"""));
        AssertUnits(
            Evaluate(schemaText, """{ "a": [ "x", 1 ] }"""),
            ("/properties", "", Base + "#/properties"),
            ("/properties/a/$ref", "/a", Base + "#/properties/a/$ref"),
            ("/properties/a/$ref/items", "/a", Base + "#/$defs/list/items"),
            ("/properties/a/$ref/items/$ref", "/a/1", Base + "#/$defs/list/items/$ref"),
            ("/properties/a/$ref/items/$ref/type", "/a/1", Base + "#/$defs/text/type"));
    }

    [Fact]
    public void Keyword_location_goes_through_a_reference_inside_items_and_a_false_schema_shares_the_unit()
    {
        const string schemaText = """{ "$defs": { "closed": { "additionalProperties": false } }, "items": { "$ref": "#/$defs/closed" } }""";

        AssertUnits(
            Evaluate(schemaText, """[ {}, { "z": 1 } ]"""),
            ("/items", "", Base + "#/items"),
            ("/items/$ref", "/1", Base + "#/items/$ref"),
            ("/items/$ref/additionalProperties", "/1/z", Base + "#/$defs/closed/additionalProperties"));
    }

    // $dynamicRef and $dynamicAnchor.

    private const string TreeUri = "https://example.com/tree";

    private const string StrictTreeUri = "https://example.com/strict-tree";

    private const string LooseTreeUri = "https://example.com/loose-tree";

    // The tree schema of Core section 8.2.3.2 and its example in appendix C, unchanged.
    private const string TreeText = """
        {
          "$id": "https://example.com/tree",
          "$dynamicAnchor": "node",
          "type": "object",
          "properties": {
            "data": true,
            "children": { "type": "array", "items": { "$dynamicRef": "#node" } }
          }
        }
        """;

    // The extension of the standard's example uses unevaluatedProperties. This one uses
    // required instead: every node of a strict tree must have "data".
    private const string StrictTreeText = """
        {
          "$id": "https://example.com/strict-tree",
          "$dynamicAnchor": "node",
          "$ref": "tree",
          "required": [ "data" ]
        }
        """;

    // The same extension without "$dynamicAnchor". It does not take part in the dynamic resolution.
    private const string LooseTreeText = """
        {
          "$id": "https://example.com/loose-tree",
          "$ref": "tree",
          "required": [ "data" ]
        }
        """;

    private const string ChildWithoutData = """{ "data": 1, "children": [ { "children": [] } ] }""";

    private static Validator TreeValidator() => NewValidator((TreeUri, TreeText), (StrictTreeUri, StrictTreeText), (LooseTreeUri, LooseTreeText));

    [Fact]
    public void Dynamic_ref_resolves_to_the_outermost_dynamic_anchor_in_the_dynamic_scope()
    {
        // The steps of Core section 8.2.3.2 for the instance { "data": 1, "children": [ { "children": [] } ] }
        // evaluated against https://example.com/strict-tree.
        // 1. Evaluation enters the resource strict-tree. The dynamic scope is [strict-tree].
        // 2. "$ref": "tree" enters the resource tree. The dynamic scope is [strict-tree, tree].
        // 3. At /children/0, "$dynamicRef": "#node" first resolves against the base URI of tree, to
        //    https://example.com/tree#node.
        // 4. That fragment was made by "$dynamicAnchor" in tree, so the URI is replaced by the one of the outermost
        //    resource in the dynamic scope that has a "$dynamicAnchor" named "node". That is strict-tree.
        // 5. So the child { "children": [] } is evaluated against strict-tree. It has no "data", so "required" in
        //    strict-tree fails at /children/0. Its own "$ref" to tree passes, because "children" is an empty array.
        // 6. The root has "data", so "required" at the root passes.
        Validator validator = TreeValidator();

        AssertUnits(
            validator.Evaluate(new Uri(StrictTreeUri), Parse(ChildWithoutData)),
            ("/$ref", "", StrictTreeUri + "#/$ref"),
            ("/$ref/properties", "", TreeUri + "#/properties"),
            ("/$ref/properties/children/items", "/children", TreeUri + "#/properties/children/items"),
            ("/$ref/properties/children/items/$dynamicRef", "/children/0", TreeUri + "#/properties/children/items/$dynamicRef"),
            ("/$ref/properties/children/items/$dynamicRef/required", "/children/0", StrictTreeUri + "#/required"));

        AssertValid(validator.Evaluate(new Uri(StrictTreeUri), Parse("""{ "data": 1, "children": [ { "data": 2, "children": [ { "data": 3 } ] } ] }""")));
    }

    [Fact]
    public void Dynamic_ref_in_the_base_tree_alone_resolves_to_the_base_tree()
    {
        // Evaluated against tree alone, the dynamic scope is [tree], so "#node" names tree itself, which has no
        // "required".
        AssertValid(TreeValidator().Evaluate(new Uri(TreeUri), Parse(ChildWithoutData)));
    }

    [Fact]
    public void Dynamic_ref_with_no_matching_dynamic_anchor_further_out_behaves_like_ref()
    {
        // The steps of Core section 8.2.3.2 against https://example.com/loose-tree.
        // 1. The dynamic scope at /children/0 is [loose-tree, tree].
        // 2. "#node" first resolves to https://example.com/tree#node, made by "$dynamicAnchor".
        // 3. loose-tree has no "$dynamicAnchor" named "node", so the outermost resource that has one is tree.
        // 4. The child is evaluated against tree, which does not require "data". The instance is valid.
        Validator validator = TreeValidator();

        AssertValid(validator.Evaluate(new Uri(LooseTreeUri), Parse(ChildWithoutData)));
        AssertUnits(
            validator.Evaluate(new Uri(LooseTreeUri), Parse("""{ "children": [] }""")),
            ("/required", "", LooseTreeUri + "#/required"));
    }

    [Fact]
    public void Dynamic_ref_with_a_json_pointer_fragment_behaves_like_ref()
    {
        // Core section 8.2.3.2: when the first resolved URI has a fragment that "$dynamicAnchor" did not make, the
        // keyword behaves like "$ref". The extension has a "$dynamicAnchor" named "text" at its root. If the library
        // wrongly resolved dynamically, the item would be evaluated against the extension root, which wants an array.
        Validator validator = NewValidator(
            ("https://example.com/pointer-base", """
                {
                  "$id": "https://example.com/pointer-base",
                  "$defs": { "text": { "$dynamicAnchor": "text", "type": "string" } },
                  "items": { "$dynamicRef": "#/$defs/text" }
                }
                """),
            ("https://example.com/pointer-extension", """
                { "$id": "https://example.com/pointer-extension", "$dynamicAnchor": "text", "type": "array", "$ref": "pointer-base" }
                """));

        AssertValid(validator.Evaluate(new Uri("https://example.com/pointer-extension"), Parse("""[ "x" ]""")));
        AssertUnits(
            validator.Evaluate(new Uri("https://example.com/pointer-extension"), Parse("[ 1 ]")),
            ("/$ref", "", "https://example.com/pointer-extension#/$ref"),
            ("/$ref/items", "", "https://example.com/pointer-base#/items"),
            ("/$ref/items/$dynamicRef", "/0", "https://example.com/pointer-base#/items/$dynamicRef"),
            ("/$ref/items/$dynamicRef/type", "/0", "https://example.com/pointer-base#/$defs/text/type"));
    }

    [Fact]
    public void Dynamic_ref_to_a_plain_anchor_behaves_like_ref()
    {
        // The fragment "text" in the base was made by "$anchor", not "$dynamicAnchor", so the keyword behaves like
        // "$ref" (Core section 8.2.3.2), even though the extension has a "$dynamicAnchor" with the same name.
        Validator validator = NewValidator(
            ("https://example.com/anchor-base", """
                {
                  "$id": "https://example.com/anchor-base",
                  "$defs": { "text": { "$anchor": "text", "type": "string" } },
                  "items": { "$dynamicRef": "#text" }
                }
                """),
            ("https://example.com/anchor-extension", """
                { "$id": "https://example.com/anchor-extension", "$dynamicAnchor": "text", "type": "array", "$ref": "anchor-base" }
                """));

        AssertValid(validator.Evaluate(new Uri("https://example.com/anchor-extension"), Parse("""[ "x" ]""")));
        Assert.False(validator.Evaluate(new Uri("https://example.com/anchor-extension"), Parse("[ 1 ]")).Valid);
    }
}
