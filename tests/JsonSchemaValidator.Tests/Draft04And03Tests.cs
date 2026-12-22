using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The draft-04 and draft-03 dialects, through the public API only. Each expected result comes from the draft-04
/// texts (draft-zyp-json-schema-04, "Core", and draft-fge-json-schema-validation-00, "Validation"), the draft-03
/// text (draft-zyp-json-schema-03, "Draft-03"), JSON Reference (draft-pbryan-zyp-json-ref-03), the draft-04 and
/// draft-03 meta-schemas, or the required official tests. Where these leave a choice open, the comment on the test
/// says what the library does. No test depends on the order of units or reads exception message text.
/// </summary>
public class Draft04And03Tests
{
    private const string Draft04 = "http://json-schema.org/draft-04/schema#";

    private const string Draft03 = "http://json-schema.org/draft-03/schema#";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(Dialect defaultDialect, bool assertFormat, params (string RetrievalUri, string SchemaText)[] documents)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = defaultDialect, AssertFormat = assertFormat });
        foreach ((string retrievalUri, string schemaText) in documents)
        {
            validator.AddSchema(new Uri(retrievalUri), schemaText);
        }

        return validator;
    }

    private static EvaluationResult Evaluate(Dialect defaultDialect, string schemaText, string instanceJson)
    {
        return NewValidator(defaultDialect, false, (Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static EvaluationResult EvaluateWithFormat(Dialect defaultDialect, string schemaText, string instanceJson)
    {
        return NewValidator(defaultDialect, true, (Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static InvalidSchemaException AssertRefused(Dialect defaultDialect, string schemaText)
    {
        Validator validator = NewValidator(defaultDialect, false, (Base, schemaText));
        return Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    private static void AssertValid(EvaluationResult result)
    {
        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    private static void AssertNotValid(EvaluationResult result)
    {
        Assert.False(result.Valid);
        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));
    }

    /// <summary>
    /// Asserts that the result is not valid and that its units are exactly the given pairs of keyword location and
    /// instance location, in any order.
    /// </summary>
    private static void AssertUnits(EvaluationResult result, params (string KeywordLocation, string InstanceLocation)[] expected)
    {
        AssertNotValid(result);

        List<(string, string)> expectedSorted = expected.Select(pair => (pair.KeywordLocation, pair.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();
        List<(string, string)> actualSorted = result.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();

        Assert.Equal(expectedSorted, actualSorted);
    }

    private static void AssertHasUnit(EvaluationResult result, string keywordLocation, string instanceLocation)
    {
        AssertNotValid(result);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation == instanceLocation);
    }

    /// <summary>
    /// Asserts that the result is not valid and that every unit is under the given keyword location.
    /// </summary>
    private static void AssertAllUnder(EvaluationResult result, string keywordLocation)
    {
        AssertNotValid(result);
        Assert.All(result.Errors, unit => Assert.True(
            unit.KeywordLocation == keywordLocation || unit.KeywordLocation.StartsWith(keywordLocation + "/", StringComparison.Ordinal),
            unit.KeywordLocation));
    }

    public static TheoryData<Dialect> OldDialects => new() { Dialect.Draft04, Dialect.Draft03 };

    // The identifier keyword is "id". Core 7.2.2: "When an id is encountered, an implementation MUST resolve this id
    // against the most immediate parent scope. The resolved URI will be the new resolution scope for this subschema
    // and all its children, until another id is encountered." Draft-03 5.27: "If the URI is relative it is resolved
    // against the current URI of the parent schema it is contained in." The required tests ask for the same in both
    // dialects (anchor-legacy and id-legacy are shared by draft-03 and draft-04).

    private static (string RetrievalUri, string SchemaText)[] NestedIdDocuments(string identifierKeyword) =>
    [
        (Base, "{ \"properties\": { \"x\": { \"" + identifierKeyword + "\": \"https://example.com/folder/\", \"items\": { \"$ref\": \"item.json\" } } } }"),
        ("https://example.com/item.json", """{ "type": "integer" }"""),
        ("https://example.com/folder/item.json", """{ "type": "string" }"""),
    ];

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_nested_id_changes_the_base_uri_for_ref(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, NestedIdDocuments("id"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": [ "a" ] }""")));
        AssertUnits(
            validator.Evaluate(SchemaUri, Parse("""{ "x": [ 1 ] }""")),
            ("/properties", ""),
            ("/properties/x/items", "/x"),
            ("/properties/x/items/$ref", "/x/0"),
            ("/properties/x/items/$ref/type", "/x/0"));
    }

    // "$id" is not a draft-04 keyword. Core 5.6: "Implementations SHOULD ignore keywords they do not support."
    [Fact]
    public void A_nested_dollar_id_does_not_change_the_base_uri_in_draft_04()
    {
        Validator validator = NewValidator(Dialect.Draft04, false, NestedIdDocuments("$id"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": [ 1 ] }""")));
        AssertHasUnit(validator.Evaluate(SchemaUri, Parse("""{ "x": [ "a" ] }""")), "/properties/x/items/$ref/type", "/x/0");
    }

    [Fact]
    public void A_dollar_id_names_nothing_in_draft_04()
    {
        const string schemaText = """{ "definitions": { "a": { "$id": "https://example.com/a.json", "type": "integer" } } }""";
        Validator validator = NewValidator(Dialect.Draft04, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/a.json"), Parse("1")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_id_inside_definitions_names_a_schema(Dialect dialect)
    {
        const string schemaText = """
            { "id": "https://example.com/root.json", "definitions": { "a": { "id": "folder/a.json", "type": "integer" } } }
            """;
        Validator validator = NewValidator(dialect, false, (Base, schemaText));
        Uri nested = new("https://example.com/folder/a.json");

        AssertValid(validator.Evaluate(nested, Parse("1")));
        AssertUnits(validator.Evaluate(nested, Parse("\"a\"")), ("/type", ""));
    }

    // Core 7.2.2, the example: "#/schema1" with "id": "#foo" has the scope http://x.y.z/rootschema.json#foo.
    private const string PlainNameSchema = """
        { "definitions": { "a": { "id": "#foo", "type": "integer" } }, "properties": { "x": { "$ref": "#foo" } } }
        """;

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_id_that_is_a_plain_name_names_its_schema_for_ref(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, PlainNameSchema, """{ "x": 1 }"""));
        AssertUnits(
            Evaluate(dialect, PlainNameSchema, """{ "x": "a" }"""),
            ("/properties", ""),
            ("/properties/x/$ref", "/x"),
            ("/properties/x/$ref/type", "/x"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_id_that_is_a_plain_name_names_its_schema_for_the_schema_uri(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, (Base, PlainNameSchema));
        Uri anchorUri = new(Base + "#foo");

        AssertValid(validator.Evaluate(anchorUri, Parse("1")));
        AssertUnits(validator.Evaluate(anchorUri, Parse("\"a\"")), ("/type", ""));
    }

    // A schema is reached by its retrieval URI, and by every identifier its dialect defines.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_document_is_found_by_its_root_id(Dialect dialect)
    {
        Validator validator = NewValidator(
            dialect,
            false,
            ("https://example.com/retrieved.json", """{ "id": "https://example.com/named.json", "type": "integer" }"""),
            (Base, """{ "properties": { "x": { "$ref": "named.json" } } }"""));
        Uri named = new("https://example.com/named.json");

        AssertValid(validator.Evaluate(named, Parse("1")));
        AssertUnits(validator.Evaluate(named, Parse("\"a\"")), ("/type", ""));
        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": 1 }""")));
        AssertHasUnit(validator.Evaluate(SchemaUri, Parse("""{ "x": "a" }""")), "/properties/x/$ref/type", "/x");
    }

    // $ref and the other keywords in its object. Core 7.1: "JSON Schema uses JSON Reference [json-reference] as a
    // mechanism for schema addressing." JSON Reference 3: "Any members other than "$ref" in a JSON Reference object
    // SHALL be ignored." Draft-03 5.28: "it SHOULD replace the current schema with the schema referenced by the
    // value's URI". The required tests "ref overrides any sibling keywords" and "$ref prevents a sibling id from
    // changing the base uri" are shared by draft-03 and draft-04.

    private const string RefWithSiblingMaxItems = """
        { "properties": { "x": { "$ref": "#/definitions/reffed", "maxItems": 2 } }, "definitions": { "reffed": { "type": "array" } } }
        """;

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_keyword_of_ref_is_ignored(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, RefWithSiblingMaxItems, """{ "x": [ 1, 2, 3 ] }"""));
        AssertUnits(
            Evaluate(dialect, RefWithSiblingMaxItems, """{ "x": "a" }"""),
            ("/properties", ""),
            ("/properties/x/$ref", "/x"),
            ("/properties/x/$ref/type", "/x"));
    }

    private static (string RetrievalUri, string SchemaText)[] SiblingIdDocuments() =>
    [
        (Base, """{ "properties": { "x": { "$ref": "#/definitions/a" } }, "definitions": { "a": { "id": "https://example.com/other/", "$ref": "item.json" } } }"""),
        ("https://example.com/item.json", """{ "type": "integer" }"""),
        ("https://example.com/other/item.json", """{ "type": "string" }"""),
    ];

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_id_of_ref_does_not_change_the_base_uri(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, SiblingIdDocuments());

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": 1 }""")));
        AssertHasUnit(validator.Evaluate(SchemaUri, Parse("""{ "x": "a" }""")), "/properties/x/$ref/$ref/type", "/x");
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_id_of_ref_names_nothing(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, SiblingIdDocuments());

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/other/"), Parse("1")));
    }

    // $schema. Core 6.1: "This keyword MUST be located at the root of a JSON Schema." The library refuses a
    // schema that breaks this rule, which a meta-schema cannot check.

    [Fact]
    public void Schema_in_a_subschema_is_refused_in_draft_04()
    {
        AssertRefused(Dialect.Draft04, "{ \"definitions\": { \"a\": { \"$schema\": \"" + Draft04 + "\" } } }");
    }

    [Fact]
    public void Schema_in_a_subschema_with_an_id_is_refused_in_draft_04()
    {
        AssertRefused(Dialect.Draft04, "{ \"definitions\": { \"a\": { \"id\": \"https://example.com/a.json\", \"$schema\": \"" + Draft04 + "\" } } }");
    }

    [Fact]
    public void Schema_at_the_root_of_a_draft_04_document_is_allowed()
    {
        string schemaText = "{ \"$schema\": \"" + Draft04 + "\", \"id\": \"https://example.com/root.json\", \"type\": \"integer\" }";

        AssertValid(Evaluate(Dialect.Draft04, schemaText, "1"));
        AssertUnits(Evaluate(Dialect.Draft04, schemaText, "\"a\""), ("/type", ""));
    }

    // A 2020-12 document may embed a resource with "$id" and its own "$schema" (2020-12 Core 8.1.1). That resource
    // is read as draft-04, where "exclusiveMinimum": true makes "minimum" strict. Under 2020-12 a boolean
    // "exclusiveMinimum" is refused by the meta-schema, so a result at all shows the resource is draft-04.
    private const string EmbeddedDraft04 = $$"""
        {
          "$schema": "{{Draft202012}}",
          "properties": { "n": { "$ref": "old.json" } },
          "$defs": {
            "old": { "$id": "old.json", "$schema": "{{Draft04}}", "minimum": 5, "exclusiveMinimum": true }
          }
        }
        """;

    [Fact]
    public void A_2020_12_document_embeds_a_draft_04_resource_and_it_is_read_as_draft_04()
    {
        AssertValid(Evaluate(Dialect.Draft202012, EmbeddedDraft04, """{ "n": 6 }"""));
        EvaluationResult result = Evaluate(Dialect.Draft202012, EmbeddedDraft04, """{ "n": 5 }""");
        AssertHasUnit(result, "/properties/n/$ref", "/n");
        Assert.All(result.Errors, unit => Assert.StartsWith("/properties", unit.KeywordLocation, StringComparison.Ordinal));
    }

    // The same resource with a draft-04 "id" beside its "$id", so it is named under either reading of which
    // keyword identifies it.
    [Fact]
    public void A_2020_12_document_embeds_a_draft_04_resource_with_both_identifiers()
    {
        string schemaText = EmbeddedDraft04.Replace("\"$id\": \"old.json\",", "\"$id\": \"old.json\", \"id\": \"old.json\",", StringComparison.Ordinal);

        AssertValid(Evaluate(Dialect.Draft202012, schemaText, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(Dialect.Draft202012, schemaText, """{ "n": 5 }"""), "/properties/n/$ref", "/n");
    }

    // 2020-12 Core 9.3.1: "Each embedded JSON Schema Resource MUST identify itself with a URI using the "$id"
    // keyword, and SHOULD make use of the "$schema" keyword to identify the dialect it is using".
    [Fact]
    public void The_embedded_draft_04_resource_is_found_by_its_dollar_id()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, EmbeddedDraft04));
        Uri old = new("https://example.com/old.json");

        AssertValid(validator.Evaluate(old, Parse("6")));
        AssertNotValid(validator.Evaluate(old, Parse("5")));
    }

    // exclusiveMinimum and exclusiveMaximum. Validation 5.1.2.1: "The value of "exclusiveMaximum" MUST be a boolean.
    // If "exclusiveMaximum" is present, "maximum" MUST also be present." 5.1.2.2: "if "exclusiveMaximum" has boolean
    // value true, the instance is valid if it is strictly lower than the value of "maximum"." 5.1.3 says the same
    // for "minimum". Draft-03 5.11 and 5.12: "can not equal the number defined by the "minimum" attribute. This is
    // false by default". The output does not fix whether the unit is "/minimum" or "/exclusiveMinimum", so only the
    // instance location and the keyword names are asserted.

    private static void AssertLimitFailure(EvaluationResult result, string limitKeyword, string exclusiveKeyword)
    {
        AssertNotValid(result);
        Assert.All(result.Errors, unit =>
        {
            Assert.Contains(unit.KeywordLocation, new[] { "/" + limitKeyword, "/" + exclusiveKeyword });
            Assert.Equal("", unit.InstanceLocation);
        });
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Exclusive_minimum_true_makes_the_boundary_value_not_valid(Dialect dialect)
    {
        const string schemaText = """{ "minimum": 5, "exclusiveMinimum": true }""";

        AssertValid(Evaluate(dialect, schemaText, "5.5"));
        AssertValid(Evaluate(dialect, schemaText, "\"not a number\""));
        AssertLimitFailure(Evaluate(dialect, schemaText, "5"), "minimum", "exclusiveMinimum");
        AssertLimitFailure(Evaluate(dialect, schemaText, "4"), "minimum", "exclusiveMinimum");
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Exclusive_maximum_true_makes_the_boundary_value_not_valid(Dialect dialect)
    {
        const string schemaText = """{ "maximum": 5, "exclusiveMaximum": true }""";

        AssertValid(Evaluate(dialect, schemaText, "4.5"));
        AssertLimitFailure(Evaluate(dialect, schemaText, "5"), "maximum", "exclusiveMaximum");
        AssertLimitFailure(Evaluate(dialect, schemaText, "6"), "maximum", "exclusiveMaximum");
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Exclusive_limits_false_or_absent_keep_the_boundary_value_valid(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "minimum": 5, "exclusiveMinimum": false }""", "5"));
        AssertValid(Evaluate(dialect, """{ "maximum": 5, "exclusiveMaximum": false }""", "5"));
        AssertValid(Evaluate(dialect, """{ "minimum": 5 }""", "5"));
        AssertValid(Evaluate(dialect, """{ "maximum": 5 }""", "5"));
        AssertUnits(Evaluate(dialect, """{ "minimum": 5 }""", "4"), ("/minimum", ""));
        AssertUnits(Evaluate(dialect, """{ "maximum": 5 }""", "6"), ("/maximum", ""));
    }

    // The draft-04 meta-schema has "dependencies": { "exclusiveMaximum": [ "maximum" ], "exclusiveMinimum":
    // [ "minimum" ] }. The draft-03 meta-schema has the string form of the same. So an exclusive limit without its
    // limit is refused, with a unit at the schema that holds it.
    [Theory]
    [InlineData(Dialect.Draft04, "exclusiveMinimum")]
    [InlineData(Dialect.Draft04, "exclusiveMaximum")]
    [InlineData(Dialect.Draft03, "exclusiveMinimum")]
    [InlineData(Dialect.Draft03, "exclusiveMaximum")]
    public void An_exclusive_limit_without_its_limit_is_refused(Dialect dialect, string exclusiveKeyword)
    {
        InvalidSchemaException exception = AssertRefused(dialect, "{ \"properties\": { \"a\": { \"" + exclusiveKeyword + "\": true } } }");

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/properties/a");
    }

    [Theory]
    [InlineData(Dialect.Draft04, """{ "minimum": 1, "exclusiveMinimum": 1 }""", "/exclusiveMinimum")]
    [InlineData(Dialect.Draft04, """{ "maximum": 1, "exclusiveMaximum": 0 }""", "/exclusiveMaximum")]
    [InlineData(Dialect.Draft03, """{ "minimum": 1, "exclusiveMinimum": 1 }""", "/exclusiveMinimum")]
    [InlineData(Dialect.Draft03, """{ "maximum": 1, "exclusiveMaximum": 0 }""", "/exclusiveMaximum")]
    public void An_exclusive_limit_that_is_a_number_is_refused(Dialect dialect, string schemaText, string badValuePointer)
    {
        InvalidSchemaException exception = AssertRefused(dialect, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    // No boolean schemas. Core 3.2: "A JSON Schema is a JSON document, and that document MUST be an object."
    // Validation 5.4.4.1: "The value of "additionalProperties" MUST be a boolean or an object." Validation 5.3.1.1:
    // "The value of "additionalItems" MUST be either a boolean or an object." The draft-04 meta-schema has
    // "type": "object" at the root, and so in every place that refers to "#".

    [Theory]
    [InlineData("""{ "properties": { "a": false } }""", "/properties/a")]
    [InlineData("""{ "properties": { "a": true } }""", "/properties/a")]
    [InlineData("""{ "items": true }""", "/items")]
    [InlineData("""{ "not": false }""", "/not")]
    [InlineData("""{ "allOf": [ true ] }""", "/allOf/0")]
    public void A_boolean_where_a_schema_must_be_is_refused_in_draft_04(string schemaText, string badValuePointer)
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void A_boolean_root_schema_is_refused_in_draft_04(string schemaText)
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "");
    }

    // "additionalProperties": false gives one unit for each property it rejects.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Additional_properties_false_rejects_each_property_not_named(Dialect dialect)
    {
        const string schemaText = """{ "properties": { "a": {} }, "additionalProperties": false }""";

        AssertValid(Evaluate(dialect, schemaText, """{ "a": 1 }"""));
        AssertUnits(Evaluate(dialect, schemaText, """{ "a": 1, "b": 2, "c": 3 }"""), ("/additionalProperties", "/b"), ("/additionalProperties", "/c"));
    }

    // items as an array, and additionalItems. Validation 5.3.1.2: "if the value of "additionalItems" is boolean
    // value false and the value of "items" is an array, the instance is valid if its size is less than, or equal
    // to, the size of "items"." 8.2.3.2: "If items is an array, then the child instance must be valid against the
    // corresponding schema in the items array". Draft-03 5.5 and 5.6 say the same. Output units use the
    // keyword names of the dialect: "/items/0" and "/additionalItems".

    private const string ItemsArraySchema = """{ "items": [ { "type": "integer" }, { "type": "string" } ], "additionalItems": false }""";

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Items_as_an_array_checks_each_position(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, ItemsArraySchema, "[ 1, \"a\" ]"));
        AssertValid(Evaluate(dialect, ItemsArraySchema, "[ 1 ]"));
        AssertValid(Evaluate(dialect, ItemsArraySchema, "[]"));
        AssertUnits(Evaluate(dialect, ItemsArraySchema, "[ \"a\", 1 ]"), ("/items", ""), ("/items/0/type", "/0"), ("/items/1/type", "/1"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Additional_items_false_rejects_each_item_past_the_array(Dialect dialect)
    {
        AssertUnits(Evaluate(dialect, ItemsArraySchema, "[ 1, \"a\", null, 2 ]"), ("/additionalItems", "/2"), ("/additionalItems", "/3"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Additional_items_as_a_schema_checks_each_item_past_the_array(Dialect dialect)
    {
        const string schemaText = """{ "items": [ {} ], "additionalItems": { "type": "integer" } }""";

        AssertValid(Evaluate(dialect, schemaText, "[ null, 1, 2 ]"));
        AssertUnits(Evaluate(dialect, schemaText, "[ null, \"x\", 2, \"y\" ]"),
            ("/additionalItems", ""), ("/additionalItems/type", "/1"), ("/additionalItems/type", "/3"));
    }

    // Validation 5.3.1.2: "if "items" is not present, or its value is an object, validation of the instance always
    // succeeds, regardless of the value of "additionalItems"".
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Additional_items_is_ignored_when_items_is_one_schema_or_absent(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "items": { "type": "integer" }, "additionalItems": false }""", "[ 1, 2, 3 ]"));
        AssertValid(Evaluate(dialect, """{ "additionalItems": false }""", "[ 1, 2, 3 ]"));
        AssertUnits(Evaluate(dialect, """{ "items": { "type": "integer" } }""", "[ 1, \"x\" ]"), ("/items", ""), ("/items/type", "/1"));
    }

    // Keywords that are not in draft-04. Core 5.6: "Implementations SHOULD ignore keywords they do not support."
    // Validation Appendix A lists what draft-04 changed against draft-03, and none of these names is in it. Each row
    // would make the instance not valid if the keyword applied. The draft-04 meta-schema allows any other property.

    [Theory]
    [InlineData("""{ "const": 1 }""", "2")]
    [InlineData("""{ "const": "anything" }""", "{}")]
    [InlineData("""{ "contains": { "type": "string" } }""", "[ 1 ]")]
    [InlineData("""{ "contains": 5 }""", "[ 1 ]")]
    [InlineData("""{ "propertyNames": { "maxLength": 1 } }""", """{ "ab": 1 }""")]
    [InlineData("""{ "propertyNames": "x" }""", """{ "ab": 1 }""")]
    [InlineData("""{ "if": { "type": "integer" }, "then": { "minimum": 10 }, "else": { "type": "integer" } }""", "5")]
    [InlineData("""{ "if": { "type": "integer" }, "then": { "minimum": 10 }, "else": { "type": "integer" } }""", "\"x\"")]
    [InlineData("""{ "if": [], "then": 5, "else": "x" }""", "1")]
    [InlineData("""{ "$id": 5 }""", "1")]
    [InlineData("""{ "$id": "#not a name" }""", "1")]
    public void Keywords_that_are_not_in_draft_04_are_ignored(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft04, schemaText, instanceJson));
    }

    // required. Validation 5.4.3.1: "The value of this keyword MUST be an array. This array MUST have at least one
    // element. Elements of this array MUST be strings, and MUST be unique." The keyword has one unit for the
    // object, however many names are missing.

    [Fact]
    public void Required_as_an_array_fails_once_for_the_object()
    {
        const string schemaText = """{ "required": [ "a", "b" ] }""";

        AssertValid(Evaluate(Dialect.Draft04, schemaText, """{ "a": 1, "b": 2 }"""));
        AssertValid(Evaluate(Dialect.Draft04, schemaText, "\"not an object\""));
        AssertUnits(Evaluate(Dialect.Draft04, schemaText, "{}"), ("/required", ""));
    }

    [Theory]
    [InlineData("""{ "required": [] }""")]
    [InlineData("""{ "required": true }""")]
    [InlineData("""{ "required": [ "a", "a" ] }""")]
    public void Required_that_is_empty_or_not_an_array_is_refused_in_draft_04(string schemaText)
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/required");
    }

    // type integer. Draft-04 Core 3.5: "integer A JSON number without a fraction or exponent part." Draft-03 5.1:
    // "integer Value MUST be an integer, no floating point numbers are allowed." The optional test
    // zero-terminated-floats.json says 1.0 is not an integer in draft-04 and draft-03. Draft-06 Validation 6.25 and
    // the draft-07 text: "integer" matches any number with a zero fractional part.

    [Theory]
    [InlineData(Dialect.Draft04, "1.0")]
    [InlineData(Dialect.Draft04, "1e2")]
    [InlineData(Dialect.Draft04, "1E2")]
    [InlineData(Dialect.Draft04, "1.5")]
    [InlineData(Dialect.Draft03, "1.0")]
    [InlineData(Dialect.Draft03, "1e2")]
    [InlineData(Dialect.Draft03, "1.5")]
    public void A_number_written_with_a_fraction_or_an_exponent_is_not_an_integer(Dialect dialect, string instanceJson)
    {
        AssertUnits(Evaluate(dialect, """{ "type": "integer" }""", instanceJson), ("/type", ""));
        AssertValid(Evaluate(dialect, """{ "type": "number" }""", instanceJson));
    }

    [Theory]
    [InlineData(Dialect.Draft04, "1")]
    [InlineData(Dialect.Draft04, "-12")]
    [InlineData(Dialect.Draft03, "1")]
    [InlineData(Dialect.Draft03, "-12")]
    public void A_number_written_without_a_fraction_or_an_exponent_is_an_integer(Dialect dialect, string instanceJson)
    {
        AssertValid(Evaluate(dialect, """{ "type": "integer" }""", instanceJson));
    }

    [Theory]
    [InlineData(Dialect.Draft06, "1.0")]
    [InlineData(Dialect.Draft06, "1e2")]
    [InlineData(Dialect.Draft07, "1.0")]
    [InlineData(Dialect.Draft07, "1e2")]
    [InlineData(Dialect.Draft202012, "1.0")]
    [InlineData(Dialect.Draft202012, "1e2")]
    public void A_whole_number_with_a_fraction_or_an_exponent_is_an_integer_from_draft_06(Dialect dialect, string instanceJson)
    {
        AssertValid(Evaluate(dialect, """{ "type": "integer" }""", instanceJson));
    }

    // Draft-04 Core 3.6: two numbers are equal when they "have the same mathematical value". The shared required
    // tests in enum.json say the same for draft-03.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Enum_compares_numbers_by_value(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "enum": [ 1 ] }""", "1.0"));
        AssertValid(Evaluate(dialect, """{ "enum": [ 1.0 ] }""", "1"));
        AssertValid(Evaluate(dialect, """{ "enum": [ 100 ] }""", "1e2"));
        AssertUnits(Evaluate(dialect, """{ "enum": [ 1 ] }""", "1.5"), ("/enum", ""));
    }

    // definitions. Validation 5.5.7.1: "Each member value of this object MUST be a valid JSON Schema." 5.5.7.2:
    // "This keyword plays no role in validation per se."
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_ref_finds_a_schema_in_definitions(Dialect dialect)
    {
        const string schemaText = """
            { "definitions": { "positive": { "type": "integer", "minimum": 1 } }, "items": { "$ref": "#/definitions/positive" } }
            """;

        AssertValid(Evaluate(dialect, schemaText, "[ 1, 2 ]"));
        AssertUnits(Evaluate(dialect, schemaText, "[ 1, 0 ]"), ("/items", ""), ("/items/$ref", "/1"), ("/items/$ref/minimum", "/1"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Definitions_are_not_applied(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "definitions": { "a": { "type": "string" } } }""", "1"));
    }

    // dependencies. Validation 5.4.5.1: "Each value of this object MUST be either an object or an array. If the value
    // is an object, it MUST be a valid JSON Schema. This is called a schema dependency. If the value is an array, it
    // MUST have at least one element." 5.4.5.2.1: "Note that this is the instance itself which must validate
    // successfully, not the value associated with the property name." Draft-03 5.8 has the same two forms.

    private const string DependenciesSchema = """{ "dependencies": { "a": [ "b", "c" ], "d": { "properties": { "e": { "type": "integer" } } } } }""";

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_pass_when_each_dependency_is_met(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, DependenciesSchema, "{}"));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "a": 1, "b": 2, "c": 3 }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "d": 1, "e": 2 }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "b": 1, "e": "x" }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, "\"not an object\""));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_an_array_member_fails_when_a_named_property_is_missing(Dialect dialect)
    {
        EvaluationResult result = Evaluate(dialect, DependenciesSchema, """{ "a": 1, "b": 2 }""");

        AssertAllUnder(result, "/dependencies");
        Assert.All(result.Errors, unit => Assert.Equal("", unit.InstanceLocation));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_a_schema_member_applies_the_schema_to_the_whole_instance(Dialect dialect)
    {
        EvaluationResult result = Evaluate(dialect, DependenciesSchema, """{ "d": 1, "e": "x" }""");

        AssertHasUnit(result, "/dependencies/d/properties/e/type", "/e");
        AssertAllUnder(result, "/dependencies");
    }

    [Fact]
    public void Dependencies_with_an_empty_array_is_refused_in_draft_04()
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, """{ "dependencies": { "a": [] } }""");

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/dependencies/a");
    }

    // Draft-03 5.8: "If the dependency value is a string, then the instance object MUST have a property with the same
    // name as the dependency value."
    [Fact]
    public void Dependencies_with_a_string_member_in_draft_03()
    {
        const string schemaText = """{ "dependencies": { "a": "b" } }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, """{ "a": 1, "b": 2 }"""));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, """{ "b": 2 }"""));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "{}"));
        EvaluationResult result = Evaluate(Dialect.Draft03, schemaText, """{ "a": 1 }""");
        AssertAllUnder(result, "/dependencies");
        Assert.All(result.Errors, unit => Assert.Equal("", unit.InstanceLocation));
    }

    // Draft-04 Validation Appendix A: ""dependencies" member values can no longer be single strings". The draft-04
    // meta-schema allows only a schema or a string array there.
    [Fact]
    public void Dependencies_with_a_string_member_is_refused_in_draft_04()
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, """{ "dependencies": { "a": "b" } }""");

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/dependencies/a");
    }

    // format in draft-04. Validation 7.2: "Implementations MAY support the "format" keyword. Should they choose to do
    // so: they SHOULD implement validation for attributes defined below; they SHOULD offer an option to disable
    // validation for this keyword." The names are those of Validation 7.3: date-time, email, hostname, ipv4, ipv6 and
    // uri. In the library a name outside the dialect's own list never fails.

    [Theory]
    [InlineData(Dialect.Draft04, "ipv4")]
    [InlineData(Dialect.Draft04, "date-time")]
    [InlineData(Dialect.Draft03, "ip-address")]
    [InlineData(Dialect.Draft03, "time")]
    [InlineData(Dialect.Draft03, "color")]
    public void Format_is_not_checked_by_default(Dialect dialect, string formatName)
    {
        AssertValid(Evaluate(dialect, "{ \"format\": \"" + formatName + "\" }", "\"not a value of the format\""));
    }

    [Theory]
    [InlineData("date-time", "\"2020-01-31T10:00:00Z\"", "\"2020-01-31\"")]
    [InlineData("email", "\"a@example.com\"", "\"no at sign\"")]
    [InlineData("hostname", "\"example.com\"", "\"-bad.example.com\"")]
    [InlineData("hostname", "\"ab--cd.example\"", "\"a..b\"")]
    [InlineData("ipv4", "\"192.168.0.1\"", "\"192.168.0\"")]
    [InlineData("ipv6", "\"::1\"", "\"12345::\"")]
    [InlineData("uri", "\"https://example.com/a\"", "\"no scheme\"")]
    public void A_draft_04_format_is_checked_when_assert_format_is_on(string formatName, string goodJson, string badJson)
    {
        string schemaText = "{ \"format\": \"" + formatName + "\" }";

        AssertValid(EvaluateWithFormat(Dialect.Draft04, schemaText, goodJson));
        AssertUnits(EvaluateWithFormat(Dialect.Draft04, schemaText, badJson), ("/format", ""));
        AssertValid(EvaluateWithFormat(Dialect.Draft04, schemaText, "12"));
    }

    [Theory]
    [InlineData("date", "\"2020-13-01\"")]
    [InlineData("time", "\"not a time\"")]
    [InlineData("regex", "\"(\"")]
    [InlineData("uuid", "\"not a uuid\"")]
    [InlineData("uri-reference", "\"\\\\\\\\\"")]
    [InlineData("ip-address", "\"256.256.256.256\"")]
    [InlineData("host-name", "\"-bad\"")]
    [InlineData("no-such-format", "\"x\"")]
    public void A_format_outside_draft_04_never_fails(string formatName, string instanceJson)
    {
        AssertValid(EvaluateWithFormat(Dialect.Draft04, "{ \"format\": \"" + formatName + "\" }", instanceJson));
    }

    // Draft-03 type. 5.1: "any Value MAY be of any type including null." "Union Types An array of two or more simple
    // type definitions. Each item in the array MUST be a simple type definition or a schema. The instance value is
    // valid if it is of the same type as one of the simple type definitions, or valid by one of the schemas, in the
    // array." The required tests also use one-element arrays. The standard leaves open which units the schemas
    // inside "type" give, so only the keyword above them is asserted.

    private const string UnionTypeSchema = """{ "type": [ "integer", { "type": "string", "minLength": 2 } ] }""";

    [Theory]
    [InlineData("1")]
    [InlineData("\"ab\"")]
    public void Type_with_a_schema_in_the_array_accepts_a_named_type_or_a_value_the_schema_accepts(string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft03, UnionTypeSchema, instanceJson));
    }

    [Theory]
    [InlineData("\"a\"")]
    [InlineData("null")]
    [InlineData("1.5")]
    [InlineData("{}")]
    public void Type_with_a_schema_in_the_array_refuses_a_value_that_matches_neither(string instanceJson)
    {
        EvaluationResult result = Evaluate(Dialect.Draft03, UnionTypeSchema, instanceJson);

        AssertHasUnit(result, "/type", "");
        AssertAllUnder(result, "/type");
    }

    [Fact]
    public void Type_with_only_schemas_in_the_array()
    {
        const string schemaText = """{ "type": [ { "type": [ "string" ] }, { "type": [ "array", "null" ] } ] }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "\"a\""));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "[]"));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "null"));
        AssertHasUnit(Evaluate(Dialect.Draft03, schemaText, "1"), "/type", "");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("1.5")]
    [InlineData("\"a\"")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void Type_any_accepts_every_value(string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft03, """{ "type": "any" }""", instanceJson));
        AssertValid(Evaluate(Dialect.Draft03, """{ "type": [ "any" ] }""", instanceJson));
    }

    // Draft-04 Validation Appendix A: ""type" arrays can no longer have schemas; remove "any" as a possible value."
    [Theory]
    [InlineData("""{ "type": "any" }""")]
    [InlineData("""{ "type": [ "integer", { "type": "string" } ] }""")]
    public void Type_any_and_type_with_a_schema_are_refused_in_draft_04(string schemaText)
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft04, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/type");
    }

    // Draft-03 5.25: "This attribute takes the same values as the "type" attribute, however if the instance matches
    // the type or if this value is an array and the instance matches any type or schema in the array, then this
    // instance is not valid." As for "not", the keyword fails because something under it passed, so nothing under it
    // has a unit.

    [Fact]
    public void Disallow_with_one_name()
    {
        const string schemaText = """{ "disallow": "string" }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "1"));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "\"a\""), ("/disallow", ""));
    }

    [Fact]
    public void Disallow_with_names_and_a_schema()
    {
        const string schemaText = """{ "disallow": [ "string", { "type": "integer", "minimum": 5 } ] }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "4"));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "null"));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "\"a\""), ("/disallow", ""));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "6"), ("/disallow", ""));
    }

    [Fact]
    public void Disallow_any_refuses_every_value()
    {
        AssertUnits(Evaluate(Dialect.Draft03, """{ "disallow": "any" }""", "null"), ("/disallow", ""));
    }

    // Draft-03 5.26: "The value of this property MUST be another schema which will provide a base schema which the
    // current schema will inherit from." "This MAY also be an array, in which case, the instance MUST be valid for
    // all the schemas in the array." A keyword that holds schemas has a unit of its own, and so does each
    // failed keyword under it.

    [Fact]
    public void Extends_with_one_schema()
    {
        const string schemaText = """{ "extends": { "minimum": 5 }, "maximum": 10 }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "6"));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "4"), ("/extends", ""), ("/extends/minimum", ""));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "11"), ("/maximum", ""));
    }

    [Fact]
    public void Extends_with_an_array_of_schemas()
    {
        const string schemaText = """{ "extends": [ { "minimum": 5 }, { "maximum": 10 } ] }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "6"));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "4"), ("/extends", ""), ("/extends/0/minimum", ""));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "11"), ("/extends", ""), ("/extends/1/maximum", ""));
    }

    // Draft-04 Validation Appendix A: "Remove "extends", "disallow"". Core 5.6 says unknown keywords are ignored.
    [Theory]
    [InlineData("""{ "extends": { "minimum": 5 } }""", "4")]
    [InlineData("""{ "disallow": "string" }""", "\"a\"")]
    [InlineData("""{ "divisibleBy": 2 }""", "3")]
    public void Draft_03_keywords_are_ignored_in_draft_04(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft04, schemaText, instanceJson));
    }

    // Draft-03 5.24: "This attribute defines what value the number instance must be divisible by with no remainder
    // (the result of the division must be an integer.)" Draft-04 Validation Appendix A: "Rename "divisibleBy" to
    // "multipleOf"."

    [Fact]
    public void Divisible_by_in_draft_03()
    {
        const string schemaText = """{ "divisibleBy": 1.5 }""";

        AssertValid(Evaluate(Dialect.Draft03, schemaText, "4.5"));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "0"));
        AssertValid(Evaluate(Dialect.Draft03, schemaText, "\"not a number\""));
        AssertUnits(Evaluate(Dialect.Draft03, schemaText, "4"), ("/divisibleBy", ""));
    }

    [Fact]
    public void Multiple_of_in_draft_04()
    {
        AssertValid(Evaluate(Dialect.Draft04, """{ "multipleOf": 2 }""", "4"));
        AssertUnits(Evaluate(Dialect.Draft04, """{ "multipleOf": 2 }""", "3"), ("/multipleOf", ""));
    }

    // Draft-03 required. 5.7: "This attribute indicates if the instance must have a value, and not be undefined.
    // This is false by default, making the instance optional." The required tests put the check on the "properties"
    // of the object around the property. No text says which unit names the missing property, so only the
    // keyword above it is asserted.

    private const string BooleanRequiredSchema = """
        { "properties": { "a": { "required": true }, "b": { "required": false }, "c": {} } }
        """;

    [Fact]
    public void Required_true_in_a_property_schema_makes_the_property_required()
    {
        AssertValid(Evaluate(Dialect.Draft03, BooleanRequiredSchema, """{ "a": 1 }"""));
        AssertValid(Evaluate(Dialect.Draft03, BooleanRequiredSchema, """{ "a": 1, "b": 2, "c": 3 }"""));
        AssertValid(Evaluate(Dialect.Draft03, BooleanRequiredSchema, "\"not an object\""));
        AssertAllUnder(Evaluate(Dialect.Draft03, BooleanRequiredSchema, """{ "b": 2, "c": 3 }"""), "/properties");
        AssertAllUnder(Evaluate(Dialect.Draft03, BooleanRequiredSchema, "{}"), "/properties");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("1")]
    [InlineData("null")]
    public void Required_true_at_the_top_level_is_ignored(string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft03, """{ "required": true }""", instanceJson));
    }

    [Theory]
    [InlineData("""{ "required": [ "a" ] }""", "/required")]
    [InlineData("""{ "properties": { "a": { "required": [ "b" ] } } }""", "/properties/a/required")]
    [InlineData("""{ "required": "a" }""", "/required")]
    public void Required_that_is_not_a_boolean_is_refused_in_draft_03(string schemaText, string badValuePointer)
    {
        InvalidSchemaException exception = AssertRefused(Dialect.Draft03, schemaText);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    // Keywords that are not in draft-03. Draft-04 Validation Appendix A: "Add "anyOf", "allOf", "oneOf", "not",
    // "definitions", "minProperties", "maxProperties"." and "Rename "divisibleBy" to "multipleOf"." The draft-03
    // meta-schema allows any other property.
    [Theory]
    [InlineData("""{ "allOf": [ { "type": "string" } ] }""", "1")]
    [InlineData("""{ "allOf": 5 }""", "1")]
    [InlineData("""{ "anyOf": [ { "type": "string" } ] }""", "1")]
    [InlineData("""{ "oneOf": [ { "type": "string" } ] }""", "1")]
    [InlineData("""{ "not": {} }""", "1")]
    [InlineData("""{ "minProperties": 2 }""", "{}")]
    [InlineData("""{ "maxProperties": 0 }""", """{ "a": 1 }""")]
    [InlineData("""{ "multipleOf": 2 }""", "3")]
    [InlineData("""{ "multipleOf": "x" }""", "3")]
    public void Keywords_that_are_not_in_draft_03_are_ignored(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft03, schemaText, instanceJson));
    }

    // format in draft-03. 5.23: "Validators MAY (but are not required to) validate that the instance values conform
    // to a format." "time This SHOULD be a time in the format of hh:mm:ss." "color This is a CSS color (like
    // "#FF0000" or "red"), based on CSS 2.1". "host-name This SHOULD be a host-name." "ip-address This SHOULD be an
    // ip version 4 address." "date This SHOULD be a date in the format of YYYY-MM-DD." In the library "time" is
    // hh:mm:ss only, and style, phone and utc-millisec never fail, because the text does not define them clearly. The
    // colour names below are in the 16 names of HTML 4 that CSS 2.1 section 4.3.6 lists.

    [Theory]
    [InlineData("time", "\"08:30:06\"")]
    [InlineData("time", "\"23:59:59\"")]
    [InlineData("time", "\"00:00:00\"")]
    [InlineData("color", "\"red\"")]
    [InlineData("color", "\"fuchsia\"")]
    [InlineData("color", "\"#fff\"")]
    [InlineData("color", "\"#ffffff\"")]
    [InlineData("color", "\"#CC8899\"")]
    [InlineData("color", "\"#C89\"")]
    [InlineData("host-name", "\"www.example.com\"")]
    [InlineData("ip-address", "\"192.168.0.1\"")]
    [InlineData("date", "\"2020-01-31\"")]
    [InlineData("date", "\"2020-02-29\"")]
    public void A_draft_03_format_accepts_a_value_of_the_format(string formatName, string instanceJson)
    {
        AssertValid(EvaluateWithFormat(Dialect.Draft03, "{ \"format\": \"" + formatName + "\" }", instanceJson));
    }

    [Theory]
    [InlineData("time", "\"8:30:06\"")]
    [InlineData("time", "\"08:30\"")]
    [InlineData("time", "\"08:30:06Z\"")]
    [InlineData("time", "\"08:30:06+01:00\"")]
    [InlineData("time", "\"08:30:06.5\"")]
    [InlineData("time", "\"8:30 AM\"")]
    [InlineData("time", "\"2020-01-31T08:30:06Z\"")]
    [InlineData("color", "\"#ggg\"")]
    [InlineData("color", "\"#ffff\"")]
    [InlineData("color", "\"puce\"")]
    [InlineData("color", "\"light_grayish_red-violet\"")]
    [InlineData("host-name", "\"-bad.example.com\"")]
    [InlineData("host-name", "\"a..b\"")]
    [InlineData("ip-address", "\"256.1.1.1\"")]
    [InlineData("ip-address", "\"192.168.0\"")]
    [InlineData("date", "\"2020-13-01\"")]
    [InlineData("date", "\"2021-02-29\"")]
    public void A_draft_03_format_refuses_a_value_that_is_not_of_the_format(string formatName, string instanceJson)
    {
        AssertUnits(EvaluateWithFormat(Dialect.Draft03, "{ \"format\": \"" + formatName + "\" }", instanceJson), ("/format", ""));
    }

    [Theory]
    [InlineData("style", "\"not ; a ; style {\"")]
    [InlineData("phone", "\"not a phone number\"")]
    [InlineData("utc-millisec", "\"not a number\"")]
    [InlineData("utc-millisec", "1.5")]
    [InlineData("utc-millisec", "-1")]
    [InlineData("no-such-format", "\"x\"")]
    public void A_draft_03_format_that_is_never_checked_never_fails(string formatName, string instanceJson)
    {
        AssertValid(EvaluateWithFormat(Dialect.Draft03, "{ \"format\": \"" + formatName + "\" }", instanceJson));
    }

    // $schema. Draft-04 Core 6.1 lists "http://json-schema.org/draft-04/schema#" and
    // "http://json-schema.org/draft-03/schema#" among its values. The form without "#" names the same document, as
    // in draft-07 and draft-06. A document whose root has $schema uses the dialect it names.

    [Theory]
    [InlineData("http://json-schema.org/draft-04/schema#")]
    [InlineData("http://json-schema.org/draft-04/schema")]
    public void Schema_draft_04_with_or_without_the_trailing_number_sign_names_the_dialect(string metaSchemaUri)
    {
        // Under 2020-12 a boolean exclusiveMinimum is refused, so a result shows the draft-04 rules were used.
        string schemaText = "{ \"$schema\": \"" + metaSchemaUri + "\", \"minimum\": 5, \"exclusiveMinimum\": true, \"const\": 5 }";

        AssertValid(Evaluate(Dialect.Draft202012, schemaText, "6"));
        AssertLimitFailure(Evaluate(Dialect.Draft202012, schemaText, "5"), "minimum", "exclusiveMinimum");
    }

    [Theory]
    [InlineData("http://json-schema.org/draft-03/schema#")]
    [InlineData("http://json-schema.org/draft-03/schema")]
    public void Schema_draft_03_with_or_without_the_trailing_number_sign_names_the_dialect(string metaSchemaUri)
    {
        // divisibleBy is unknown in 2020-12 and draft-04, and allOf is unknown in draft-03.
        string schemaText = "{ \"$schema\": \"" + metaSchemaUri + "\", \"divisibleBy\": 2, \"allOf\": [ { \"type\": \"string\" } ] }";

        AssertValid(Evaluate(Dialect.Draft04, schemaText, "4"));
        AssertUnits(Evaluate(Dialect.Draft04, schemaText, "3"), ("/divisibleBy", ""));
    }

    [Theory]
    [InlineData("https://json-schema.org/draft-04/schema")]
    [InlineData("https://json-schema.org/draft-04/schema#")]
    [InlineData("https://json-schema.org/draft-03/schema")]
    [InlineData("https://json-schema.org/draft-03/schema#")]
    public void Schema_with_https_names_nothing(string metaSchemaUri)
    {
        Validator validator = NewValidator(Dialect.Draft04, false, (Base, "{ \"$schema\": \"" + metaSchemaUri + "\" }"));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    [Fact]
    public void Schema_wins_over_the_default_dialect()
    {
        string draft202012Schema = "{ \"$schema\": \"" + Draft202012 + "\", \"const\": 1 }";
        string draft04Schema = "{ \"$schema\": \"" + Draft04 + "\", \"const\": 1 }";
        string draft03Schema = "{ \"$schema\": \"" + Draft03 + "\", \"divisibleBy\": 2 }";

        AssertNotValid(Evaluate(Dialect.Draft04, draft202012Schema, "2"));
        AssertNotValid(Evaluate(Dialect.Draft03, draft202012Schema, "2"));
        AssertValid(Evaluate(Dialect.Draft202012, draft04Schema, "2"));
        AssertNotValid(Evaluate(Dialect.Draft04, draft03Schema, "3"));
    }

    // Documents that mix dialects. Each schema resource is read with its own dialect, and a document of any
    // dialect may refer to a resource of another.

    private static (string RetrievalUri, string SchemaText)[] MixedFourAndTwenty() =>
    [
        ("https://example.com/four.json", $$"""
            {
              "$schema": "{{Draft04}}",
              "properties": {
                "x": { "$ref": "twenty.json" },
                "n": { "minimum": 5, "exclusiveMinimum": true }
              },
              "dependentRequired": { "a": [ "b" ] }
            }
            """),
        ("https://example.com/twenty.json", $$"""
            {
              "$schema": "{{Draft202012}}",
              "properties": { "back": { "$ref": "four.json" } },
              "dependentRequired": { "c": [ "d" ] }
            }
            """),
    ];

    [Fact]
    public void A_draft_04_document_refers_to_a_2020_12_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedFourAndTwenty());
        Uri four = new("https://example.com/four.json");

        AssertValid(validator.Evaluate(four, Parse("""{ "a": 1, "n": 6, "x": { "d": 1 } }""")));
        AssertUnits(
            validator.Evaluate(four, Parse("""{ "x": { "c": 1 } }""")),
            ("/properties", ""),
            ("/properties/x/$ref", "/x"),
            ("/properties/x/$ref/dependentRequired", "/x"));
        AssertHasUnit(validator.Evaluate(four, Parse("""{ "n": 5 }""")), "/properties", "");
    }

    [Fact]
    public void A_2020_12_document_refers_to_a_draft_04_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedFourAndTwenty());
        Uri twenty = new("https://example.com/twenty.json");

        AssertValid(validator.Evaluate(twenty, Parse("""{ "back": { "a": 1, "n": 5.5 } }""")));
        AssertHasUnit(validator.Evaluate(twenty, Parse("""{ "back": { "n": 5 } }""")), "/properties/back/$ref/properties", "/back");
        AssertUnits(validator.Evaluate(twenty, Parse("""{ "c": 1 }""")), ("/dependentRequired", ""));
    }

    private static (string RetrievalUri, string SchemaText)[] MixedThreeAndNineteen() =>
    [
        ("https://example.com/three.json", $$"""
            {
              "$schema": "{{Draft03}}",
              "properties": {
                "x": { "$ref": "nineteen.json" },
                "n": { "divisibleBy": 2 }
              },
              "allOf": [ { "type": "string" } ]
            }
            """),
        ("https://example.com/nineteen.json", $$"""
            {
              "$schema": "{{Draft201909}}",
              "properties": { "back": { "$ref": "three.json" }, "n": { "divisibleBy": 2 } },
              "allOf": [ { "required": [ "z" ] } ]
            }
            """),
    ];

    [Fact]
    public void A_draft_03_document_refers_to_a_2019_09_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedThreeAndNineteen());
        Uri three = new("https://example.com/three.json");

        AssertValid(validator.Evaluate(three, Parse("""{ "n": 4, "x": { "z": 1, "n": 3 } }""")));
        AssertHasUnit(validator.Evaluate(three, Parse("""{ "n": 3 }""")), "/properties/n/divisibleBy", "/n");
        AssertHasUnit(validator.Evaluate(three, Parse("""{ "x": {} }""")), "/properties/x/$ref/allOf/0/required", "/x");
    }

    [Fact]
    public void A_2019_09_document_refers_to_a_draft_03_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedThreeAndNineteen());
        Uri nineteen = new("https://example.com/nineteen.json");

        AssertValid(validator.Evaluate(nineteen, Parse("""{ "z": 1, "n": 3, "back": { "n": 4 } }""")));
        AssertHasUnit(validator.Evaluate(nineteen, Parse("""{ "z": 1, "back": { "n": 3 } }""")), "/properties/back/$ref/properties/n/divisibleBy", "/back/n");
        AssertHasUnit(validator.Evaluate(nineteen, Parse("{}")), "/allOf/0/required", "");
    }

    [Fact]
    public void A_draft_03_document_and_a_draft_04_document_refer_to_each_other()
    {
        Validator validator = NewValidator(
            Dialect.Draft202012,
            false,
            ("https://example.com/three.json", "{ \"$schema\": \"" + Draft03 + "\", \"divisibleBy\": 2, \"items\": { \"$ref\": \"four.json\" } }"),
            ("https://example.com/four.json", "{ \"$schema\": \"" + Draft04 + "\", \"divisibleBy\": 2, \"multipleOf\": 3, \"items\": { \"$ref\": \"three.json\" } }"));
        Uri three = new("https://example.com/three.json");

        AssertValid(validator.Evaluate(three, Parse("[ 3, [ 4 ] ]")));
        AssertUnits(validator.Evaluate(three, Parse("3")), ("/divisibleBy", ""));
        AssertHasUnit(validator.Evaluate(three, Parse("[ 2 ]")), "/items/$ref/multipleOf", "/0");
        AssertHasUnit(validator.Evaluate(three, Parse("[ [ 3 ] ]")), "/items/$ref/items/$ref/divisibleBy", "/0/0");
    }

    // Broken schemas. Draft-04 Core 6.1: "The resource located at this URI MUST successfully describe itself." Each
    // row breaks a rule of the dialect's own meta-schema. Errors holds the failures with the schema as
    // the instance, so a unit is at the pointer of the bad value.

    public static TheoryData<Dialect, string, string> BrokenSchemaRows => new()
    {
        { Dialect.Draft04, """{ "type": "text" }""", "/type" },
        { Dialect.Draft04, """{ "required": [] }""", "/required" },
        { Dialect.Draft04, """{ "definitions": { "a": { "maxLength": -1 } } }""", "/definitions/a/maxLength" },
        { Dialect.Draft04, """{ "dependencies": { "a": 5 } }""", "/dependencies/a" },
        { Dialect.Draft04, """{ "items": [ { "enum": [] } ] }""", "/items/0/enum" },
        { Dialect.Draft04, """{ "multipleOf": 0 }""", "/multipleOf" },
        { Dialect.Draft03, """{ "type": 5 }""", "/type" },
        { Dialect.Draft03, """{ "divisibleBy": 0 }""", "/divisibleBy" },
        { Dialect.Draft03, """{ "extends": "person" }""", "/extends" },
        { Dialect.Draft03, """{ "dependencies": { "a": 5 } }""", "/dependencies/a" },
        { Dialect.Draft03, """{ "properties": { "a": { "minItems": -1 } } }""", "/properties/a/minItems" },
        { Dialect.Draft03, """{ "disallow": 5 }""", "/disallow" },
    };

    [Theory]
    [MemberData(nameof(BrokenSchemaRows))]
    public void A_schema_that_breaks_the_meta_schema_of_its_dialect_is_refused(Dialect dialect, string schemaText, string badValuePointer)
    {
        InvalidSchemaException exception = AssertRefused(dialect, schemaText);

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    [Theory]
    [MemberData(nameof(BrokenSchemaRows))]
    public void A_broken_schema_named_by_schema_is_refused_whatever_the_default_dialect(Dialect dialect, string schemaText, string badValuePointer)
    {
        string metaSchemaUri = dialect == Dialect.Draft04 ? Draft04 : Draft03;
        string withSchema = "{ \"$schema\": \"" + metaSchemaUri + "\", " + schemaText.TrimStart()[1..];

        InvalidSchemaException exception = AssertRefused(Dialect.Draft202012, withSchema);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    // In draft-03 "required": true in a property's schema is also read through "$ref" and "extends". The standard leaves open what
    // happens when that leads through a resource of another dialect. In the library the search stops there.
    [Fact]
    public void Required_true_in_draft_03_is_not_read_through_a_resource_of_another_dialect()
    {
        const string Bridge = "https://example.com/bridge";
        string schemaText = $$"""{ "$schema": "{{Draft03}}", "properties": { "a": { "$ref": "{{Bridge}}" } }, "definitions": { "need": { "required": true } } }""";

        EvaluationResult EvaluateThrough(string bridgeMetaSchema)
        {
            string bridgeText = $$"""{ "$schema": "{{bridgeMetaSchema}}", "$ref": "{{Base}}#/definitions/need" }""";
            return NewValidator(Dialect.Draft202012, false, (Base, schemaText), (Bridge, bridgeText)).Evaluate(SchemaUri, Parse("{}"));
        }

        AssertValid(EvaluateThrough("http://json-schema.org/draft-07/schema#"));

        EvaluationResult throughDraft03 = EvaluateThrough(Draft03);
        AssertNotValid(throughDraft03);
        Assert.Equal(["/properties"], throughDraft03.Errors.Select(unit => unit.KeywordLocation));
    }
}
