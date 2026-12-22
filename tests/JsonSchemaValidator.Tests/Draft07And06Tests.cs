using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The draft-07 and draft-06 dialects, through the public API only. Each expected result comes from the draft-07
/// texts (draft-handrews-json-schema-01 and draft-handrews-json-schema-validation-01), the draft-06 texts
/// (draft-wright-json-schema-01 and draft-wright-json-schema-validation-01), or the draft-07 and draft-06
/// meta-schemas. Where these leave a choice open, the comment on the test says what the library does. "Core" and
/// "Validation" name the draft-07 texts unless a test says otherwise. No test depends on the order of units or reads
/// exception message text.
/// </summary>
public class Draft07And06Tests
{
    private const string Draft07 = "http://json-schema.org/draft-07/schema#";

    private const string Draft06 = "http://json-schema.org/draft-06/schema#";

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

    public static TheoryData<Dialect> OldDialects => new() { Dialect.Draft07, Dialect.Draft06 };

    public static TheoryData<Dialect> NewDialects => new() { Dialect.Draft201909, Dialect.Draft202012 };

    // $ref and the other keywords in its object.
    //
    // Core 8.3: "An object schema with a "$ref" property MUST be interpreted as a "$ref" reference. The value of the
    // "$ref" property MUST be a URI Reference. Resolved against the current URI base, it identifies the URI of a
    // schema to use. All other properties in a "$ref" object MUST be ignored." Draft-06 Core 8 has the same words.

    private const string RefWithSiblingType = """
        { "properties": { "x": { "$ref": "#/definitions/number", "type": "string" } }, "definitions": { "number": { "type": "integer" } } }
        """;

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_type_of_ref_is_ignored(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, RefWithSiblingType, """{ "x": 1 }"""));
        AssertUnits(
            Evaluate(dialect, RefWithSiblingType, """{ "x": "a" }"""),
            ("/properties", ""),
            ("/properties/x/$ref", "/x"),
            ("/properties/x/$ref/type", "/x"));
    }

    // 2019-09 Core 8.2.4.1 and 2020-12 Core 8.2.3.1 allow other keywords next to "$ref", and they apply.
    [Theory]
    [MemberData(nameof(NewDialects))]
    public void A_sibling_type_of_ref_applies_in_2019_09_and_2020_12(Dialect dialect)
    {
        AssertHasUnit(Evaluate(dialect, RefWithSiblingType, """{ "x": 1 }"""), "/properties/x/type", "/x");
    }

    // The sibling "$id" is ignored, so "item.json" resolves against the base URI of the document, not against
    // https://example.com/other/. The draft-07 suite test "$ref prevents a sibling $id from changing the base uri"
    // has the same shape.
    // In 2019-09 and 2020-12 the container is "$defs", so that the "$id" is at a schema location in every dialect.
    private static (string RetrievalUri, string SchemaText)[] SiblingIdDocuments(string container) =>
    [
        (Base, "{ \"properties\": { \"x\": { \"$ref\": \"#/" + container + "/a\" } }, \"" + container + "\": { \"a\": { \"$id\": \"https://example.com/other/\", \"$ref\": \"item.json\" } } }"),
        ("https://example.com/item.json", """{ "type": "integer" }"""),
        ("https://example.com/other/item.json", """{ "type": "string" }"""),
    ];

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_id_of_ref_does_not_change_the_base_uri(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, SiblingIdDocuments("definitions"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": 1 }""")));
        AssertHasUnit(validator.Evaluate(SchemaUri, Parse("""{ "x": "a" }""")), "/properties/x/$ref/$ref/type", "/x");
    }

    [Theory]
    [MemberData(nameof(NewDialects))]
    public void A_sibling_id_of_ref_changes_the_base_uri_in_2019_09_and_2020_12(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, SiblingIdDocuments("$defs"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "x": "a" }""")));
        AssertNotValid(validator.Evaluate(SchemaUri, Parse("""{ "x": 1 }""")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_id_of_ref_names_nothing(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, SiblingIdDocuments("definitions"));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/other/"), Parse("1")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_plain_name_id_of_ref_names_nothing(Dialect dialect)
    {
        const string schemaText = """
            { "definitions": { "a": { "$id": "#foo", "$ref": "#/definitions/b" }, "b": { "type": "integer" } }, "properties": { "x": { "$ref": "#foo" } } }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("{}")));
    }

    // A "definitions" next to "$ref" is ignored as a keyword, so it holds no schemas and its "$id" values name
    // nothing. A JSON Pointer still finds a value in it, which the library reads as a schema when a reached
    // "$ref" names it.
    private const string RefWithSiblingDefinitions = """
        {
          "properties": { "x": { "$ref": "#/definitions/holder/definitions/inner" } },
          "definitions": {
            "holder": { "$ref": "#/definitions/empty", "definitions": { "inner": { "$id": "#num", "type": "integer" } } },
            "empty": {}
          }
        }
        """;

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_sibling_definitions_of_ref_is_still_reached_by_a_json_pointer(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, RefWithSiblingDefinitions, """{ "x": 1 }"""));
        AssertHasUnit(Evaluate(dialect, RefWithSiblingDefinitions, """{ "x": "a" }"""), "/properties/x/$ref/type", "/x");
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_id_inside_a_sibling_definitions_of_ref_names_nothing(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, (Base, RefWithSiblingDefinitions));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "#num"), Parse("1")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_ref_to_an_id_inside_a_sibling_definitions_of_ref_names_nothing(Dialect dialect)
    {
        const string schemaText = """
            {
              "properties": { "y": { "$ref": "#num" } },
              "definitions": {
                "holder": { "$ref": "#/definitions/empty", "definitions": { "inner": { "$id": "#num", "type": "integer" } } },
                "empty": {}
              }
            }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("{}")));
    }

    // $id with a plain-name fragment, Core 8.2.3: "To specify such a subschema identifier, the "$id" keyword is set
    // to a URI reference with a plain name fragment (not a JSON Pointer fragment). This value MUST begin with the
    // number sign that specifies a fragment ("#"), then a letter ([A-Za-z]), followed by any number of letters,
    // digits ([0-9]), hyphens ("-"), underscores ("_"), colons (":"), or periods (".")." Draft-06 Core 9.2 has the
    // same name syntax.

    private const string PlainNameSchema = """
        { "definitions": { "a": { "$id": "#foo", "type": "integer" } }, "properties": { "x": { "$ref": "#foo" } } }
        """;

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_plain_name_id_is_found_by_ref(Dialect dialect)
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
    public void A_plain_name_id_is_found_by_the_schema_uri(Dialect dialect)
    {
        Validator validator = NewValidator(dialect, false, (Base, PlainNameSchema));
        Uri anchorUri = new(Base + "#foo");

        AssertValid(validator.Evaluate(anchorUri, Parse("1")));
        AssertUnits(validator.Evaluate(anchorUri, Parse("\"a\"")), ("/type", ""));
    }

    // The example of Core 8.2.4: "#/definitions/B/definitions/X" with "$id": "#bar" under "$id": "other.json" is
    // http://example.com/other.json#bar. Here the host is example.com over https.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_plain_name_id_uses_the_base_uri_of_the_schema_around_it(Dialect dialect)
    {
        const string schemaText = """
            {
              "$id": "https://example.com/root.json",
              "definitions": {
                "A": { "$id": "#foo", "type": "integer" },
                "B": { "$id": "other.json", "definitions": { "X": { "$id": "#bar", "type": "string" } } }
              }
            }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        AssertValid(validator.Evaluate(new Uri("https://example.com/root.json#foo"), Parse("1")));
        AssertNotValid(validator.Evaluate(new Uri("https://example.com/root.json#foo"), Parse("\"a\"")));
        AssertValid(validator.Evaluate(new Uri("https://example.com/other.json#bar"), Parse("\"a\"")));
        AssertNotValid(validator.Evaluate(new Uri("https://example.com/other.json#bar"), Parse("1")));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/root.json#bar"), Parse("1")));
    }

    // The name syntax of Core 8.2.3 allows colons and periods after the first letter.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_plain_name_id_may_hold_a_colon_and_a_period(Dialect dialect)
    {
        const string schemaText = """
            { "definitions": { "a": { "$id": "#a:b.c", "type": "integer" } }, "properties": { "x": { "$ref": "#a:b.c" } } }
            """;

        AssertValid(Evaluate(dialect, schemaText, """{ "x": 1 }"""));
        AssertNotValid(Evaluate(dialect, schemaText, """{ "x": "a" }"""));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void The_same_plain_name_twice_is_refused(Dialect dialect)
    {
        const string schemaText = """
            { "definitions": { "a": { "$id": "#foo", "type": "integer" }, "b": { "$id": "#foo", "type": "string" } }, "properties": { "x": { "$ref": "#foo" } } }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("{}")));
    }

    // "$anchor" and "$defs" arrived in 2019-09. In draft-07 and draft-06 they are unknown properties. Core 4.3.1:
    // "Unknown keywords SHOULD be ignored."

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_anchor_keyword_names_nothing(Dialect dialect)
    {
        const string schemaText = """{ "definitions": { "a": { "$anchor": "foo", "type": "integer" } } }""";

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "#foo"), Parse("1")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_ref_to_an_anchor_keyword_names_nothing(Dialect dialect)
    {
        const string schemaText = """
            { "definitions": { "a": { "$anchor": "foo", "type": "integer" } }, "properties": { "x": { "$ref": "#foo" } } }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("{}")));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_anchor_with_a_value_that_is_not_a_name_is_plain_data(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "$anchor": "1 not a name", "type": "integer" }""", "1"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void An_id_inside_defs_names_nothing(Dialect dialect)
    {
        const string schemaText = """
            { "$defs": { "a": { "$id": "#foo", "type": "integer" }, "b": { "$id": "https://example.com/b.json", "type": "integer" } } }
            """;

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri(Base + "#foo"), Parse("1")));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/b.json"), Parse("1")));
    }

    // "$defs" is not checked as a keyword, so a value there that would be a broken schema is plain data. The
    // draft-07 and draft-06 meta-schemas allow any other property.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void A_broken_value_inside_defs_is_plain_data(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "$defs": { "a": { "type": 5 } }, "type": "integer" }""", "1"));
    }

    // definitions, Validation 9: "This keyword's value MUST be an object. Each member value of this object MUST be
    // a valid JSON Schema." Draft-06 Validation 7.1 says the same.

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
    public void An_id_inside_definitions_names_a_schema(Dialect dialect)
    {
        const string schemaText = """{ "definitions": { "a": { "$id": "https://example.com/a.json", "type": "integer" } } }""";

        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        AssertValid(validator.Evaluate(new Uri("https://example.com/a.json"), Parse("1")));
        AssertUnits(validator.Evaluate(new Uri("https://example.com/a.json"), Parse("\"a\"")), ("/type", ""));
    }

    // dependencies, Validation 6.5.7: "Each dependency value MUST be an array or a valid JSON Schema. If the
    // dependency value is a subschema, and the dependency key is a property in the instance, the entire instance must
    // validate against the dependency value. If the dependency value is an array, each element in the array, if any,
    // MUST be a string, and MUST be unique. If the dependency key is a property in the instance, each of the items in
    // the dependency value must be a property that exists in the instance." Draft-06 Validation 6.21 says the same.

    private const string DependenciesSchema = """{ "dependencies": { "a": [ "b", "c" ], "d": { "required": [ "e" ] } } }""";

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_both_forms_pass_when_each_dependency_is_met(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, DependenciesSchema, "{}"));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "a": 1, "b": 2, "c": 3 }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "d": 1, "e": 2 }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, """{ "b": 1, "e": 2 }"""));
        AssertValid(Evaluate(dialect, DependenciesSchema, "\"not an object\""));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_an_array_member_fails_when_a_named_property_is_missing(Dialect dialect)
    {
        EvaluationResult result = Evaluate(dialect, DependenciesSchema, """{ "a": 1, "b": 2 }""");

        AssertNotValid(result);
        Assert.All(result.Errors, unit =>
        {
            Assert.StartsWith("/dependencies", unit.KeywordLocation, StringComparison.Ordinal);
            Assert.Equal("", unit.InstanceLocation);
        });
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_a_schema_member_fails_when_the_instance_fails_the_schema(Dialect dialect)
    {
        EvaluationResult result = Evaluate(dialect, DependenciesSchema, """{ "d": 1 }""");

        AssertHasUnit(result, "/dependencies/d/required", "");
        Assert.All(result.Errors, unit => Assert.StartsWith("/dependencies", unit.KeywordLocation, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Dependencies_with_an_empty_array_and_a_false_schema(Dialect dialect)
    {
        const string schemaText = """{ "dependencies": { "a": [], "b": false } }""";

        AssertValid(Evaluate(dialect, schemaText, """{ "a": 1 }"""));
        AssertValid(Evaluate(dialect, schemaText, "{}"));
        EvaluationResult result = Evaluate(dialect, schemaText, """{ "b": 1 }""");
        AssertNotValid(result);
        Assert.All(result.Errors, unit => Assert.StartsWith("/dependencies", unit.KeywordLocation, StringComparison.Ordinal));
    }

    // items as an array, and additionalItems. Validation 6.4.1: "If "items" is an array of schemas, validation
    // succeeds if each element of the instance validates against the schema at the same position, if any."
    // Validation 6.4.2: "If "items" is an array of schemas, validation succeeds if every instance element at a
    // position greater than the size of "items" validates against "additionalItems". Otherwise, "additionalItems"
    // MUST be ignored". Draft-06 Validation 6.9 and 6.10 say the same. Output units use the keyword names of
    // the dialect: "/items/0" and "/additionalItems".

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
        const string schemaText = """{ "items": [ true ], "additionalItems": { "type": "integer" } }""";

        AssertValid(Evaluate(dialect, schemaText, "[ null, 1, 2 ]"));
        AssertUnits(Evaluate(dialect, schemaText, "[ null, \"x\", 2, \"y\" ]"),
            ("/additionalItems", ""), ("/additionalItems/type", "/1"), ("/additionalItems/type", "/3"));
    }

    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Additional_items_is_ignored_when_items_is_one_schema_or_absent(Dialect dialect)
    {
        AssertValid(Evaluate(dialect, """{ "items": { "type": "integer" }, "additionalItems": false }""", "[ 1, 2, 3 ]"));
        AssertValid(Evaluate(dialect, """{ "additionalItems": false }""", "[ 1, 2, 3 ]"));
        AssertUnits(Evaluate(dialect, """{ "items": { "type": "integer" } }""", "[ 1, \"x\" ]"), ("/items", ""), ("/items/type", "/1"));
    }

    // Keywords that do not exist in a dialect are ignored there. Core 4.3.1: "Unknown keywords SHOULD be ignored."
    // Draft-06 Core 4.4 says the same. Draft-07 Validation Appendix B, under draft-handrews-json-schema-validation-00,
    // lists "Added "if"/"then"/"else"" and "Added string-encoded media section", and Draft-07 Core Appendix B,
    // under draft-handrews-json-schema-00, lists "Reserve "$comment"". So none of these is a draft-06 keyword.

    private const string IfThenElseSchema = """{ "if": { "type": "integer" }, "then": { "minimum": 10 }, "else": false }""";

    [Fact]
    public void If_then_and_else_are_ignored_in_draft_06()
    {
        AssertValid(Evaluate(Dialect.Draft06, IfThenElseSchema, "5"));
        AssertValid(Evaluate(Dialect.Draft06, IfThenElseSchema, "\"x\""));
        AssertValid(Evaluate(Dialect.Draft06, """{ "if": 5, "then": "x", "else": [] }""", "1"));
    }

    // Validation 6.6.
    [Fact]
    public void If_then_and_else_apply_in_draft_07()
    {
        AssertValid(Evaluate(Dialect.Draft07, IfThenElseSchema, "10"));
        AssertUnits(Evaluate(Dialect.Draft07, IfThenElseSchema, "5"), ("/then", ""), ("/then/minimum", ""));
        AssertUnits(Evaluate(Dialect.Draft07, IfThenElseSchema, "\"x\""), ("/else", ""));
    }

    [Theory]
    [InlineData("5")]
    [InlineData("{ \"a\": 1 }")]
    [InlineData("[ 1 ]")]
    [InlineData("\"text\"")]
    public void A_comment_with_any_value_is_ignored_in_draft_06(string commentJson)
    {
        AssertValid(Evaluate(Dialect.Draft06, "{ \"$comment\": " + commentJson + ", \"type\": \"integer\" }", "1"));
    }

    // Draft-07 Core 9: "The value of this keyword MUST be a string." The draft-07 meta-schema has
    // "$comment": { "type": "string" }.
    [Fact]
    public void A_comment_must_be_a_string_in_draft_07()
    {
        AssertValid(Evaluate(Dialect.Draft07, """{ "$comment": "text", "type": "integer" }""", "1"));

        Validator validator = NewValidator(Dialect.Draft07, false, (Base, """{ "$comment": 5 }"""));
        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$comment");
    }

    [Fact]
    public void Content_media_type_is_unknown_in_draft_06()
    {
        AssertValid(Evaluate(Dialect.Draft06, """{ "contentMediaType": 5, "contentEncoding": [] }""", "\"x\""));
    }

    // The draft-07 meta-schema has "contentMediaType": { "type": "string" }. Validation 8.2 makes asserting the
    // content optional, so only the check of the keyword's own value is tested.
    [Fact]
    public void Content_media_type_is_a_keyword_in_draft_07()
    {
        Validator validator = NewValidator(Dialect.Draft07, false, (Base, """{ "contentMediaType": 5 }"""));
        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("\"x\"")));
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/contentMediaType");
    }

    public static TheoryData<string, string> NewKeywordRows => new()
    {
        { """{ "dependentRequired": { "a": [ "b" ] } }""", """{ "a": 1 }""" },
        { """{ "contains": { "const": 1 }, "minContains": 2 }""", "[ 1 ]" },
        { """{ "unevaluatedProperties": false }""", """{ "a": 1 }""" },
        { """{ "prefixItems": [ { "type": "integer" } ] }""", "[ \"x\" ]" },
    };

    [Theory]
    [MemberData(nameof(NewKeywordRows))]
    public void Keywords_of_2019_09_and_2020_12_are_ignored_in_draft_07_and_draft_06(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft07, schemaText, instanceJson));
        AssertValid(Evaluate(Dialect.Draft06, schemaText, instanceJson));
    }

    [Theory]
    [MemberData(nameof(NewKeywordRows))]
    public void Keywords_of_2019_09_and_2020_12_apply_in_2020_12(string schemaText, string instanceJson)
    {
        AssertNotValid(Evaluate(Dialect.Draft202012, schemaText, instanceJson));
    }

    // prefixItems is a 2020-12 keyword only. The other three are also 2019-09 keywords.
    [Theory]
    [InlineData("""{ "dependentRequired": { "a": [ "b" ] } }""", """{ "a": 1 }""")]
    [InlineData("""{ "contains": { "const": 1 }, "minContains": 2 }""", "[ 1 ]")]
    [InlineData("""{ "unevaluatedProperties": false }""", """{ "a": 1 }""")]
    public void Keywords_of_2019_09_apply_in_2019_09(string schemaText, string instanceJson)
    {
        AssertNotValid(Evaluate(Dialect.Draft201909, schemaText, instanceJson));
    }

    // format. Validation 7.2: "Implementations MAY support the "format" keyword as a validation assertion. Should
    // they choose to do so: they SHOULD implement validation for attributes defined below; they SHOULD offer an
    // option to disable validation for this keyword. Implementations MAY add custom format attributes." The
    // draft-07 names are those of Validation 7.3. The draft-06 names are those of Draft-06 Validation 8.3:
    // date-time, email, hostname, ipv4, ipv6, uri, uri-reference, uri-template and json-pointer. In the
    // library a name outside the dialect's own list never fails.

    [Theory]
    [InlineData(Dialect.Draft07, "date")]
    [InlineData(Dialect.Draft07, "ipv4")]
    [InlineData(Dialect.Draft06, "date-time")]
    [InlineData(Dialect.Draft06, "ipv4")]
    public void Format_is_not_checked_by_default(Dialect dialect, string formatName)
    {
        AssertValid(Evaluate(dialect, "{ \"format\": \"" + formatName + "\" }", "\"not a value of the format\""));
    }

    [Theory]
    [InlineData(Dialect.Draft07, "date", "\"2020-01-31\"", "\"2020-13-01\"")]
    [InlineData(Dialect.Draft07, "relative-json-pointer", "\"1/a\"", "\"/a\"")]
    [InlineData(Dialect.Draft06, "date-time", "\"2020-01-31T10:00:00Z\"", "\"2020-01-31\"")]
    [InlineData(Dialect.Draft06, "ipv4", "\"192.168.0.1\"", "\"192.168.0\"")]
    public void A_format_of_the_dialect_is_checked_when_assert_format_is_on(Dialect dialect, string formatName, string goodJson, string badJson)
    {
        string schemaText = "{ \"format\": \"" + formatName + "\" }";

        AssertValid(EvaluateWithFormat(dialect, schemaText, goodJson));
        AssertUnits(EvaluateWithFormat(dialect, schemaText, badJson), ("/format", ""));
        AssertValid(EvaluateWithFormat(dialect, schemaText, "12"));
    }

    // duration and uuid arrived in 2019-09. date and regex arrived in draft-07 (Draft-07 Validation Appendix B:
    // "Added "date" and "time" formats" and "Restored "regex" format").
    [Theory]
    [InlineData(Dialect.Draft07, "duration", "\"not a duration\"")]
    [InlineData(Dialect.Draft07, "uuid", "\"not a uuid\"")]
    [InlineData(Dialect.Draft06, "date", "\"2020-13-01\"")]
    [InlineData(Dialect.Draft06, "regex", "\"(\"")]
    [InlineData(Dialect.Draft07, "no-such-format", "\"x\"")]
    [InlineData(Dialect.Draft06, "no-such-format", "\"x\"")]
    public void A_format_outside_the_dialect_never_fails(Dialect dialect, string formatName, string instanceJson)
    {
        AssertValid(EvaluateWithFormat(dialect, "{ \"format\": \"" + formatName + "\" }", instanceJson));
    }

    // $schema. Core 7: "The value of this keyword MUST be a URI [RFC3986] (containing a scheme) and this URI MUST be
    // normalized." Validation 5: "The current URI for the JSON Schema Validation is
    // <http://json-schema.org/draft-07/schema#>." Core 5: "fragment identifiers matching the JSON Pointer syntax,
    // including the empty string, MUST be interpreted as JSON Pointer fragment identifiers", so the form with "#"
    // and the form without it name the same schema.

    [Theory]
    [InlineData("http://json-schema.org/draft-07/schema#")]
    [InlineData("http://json-schema.org/draft-07/schema")]
    [InlineData("http://json-schema.org/draft-06/schema#")]
    [InlineData("http://json-schema.org/draft-06/schema")]
    public void Schema_with_or_without_the_trailing_number_sign_names_the_dialect(string metaSchemaUri)
    {
        // Under DefaultDialect 2020-12 this schema fails the instance. In draft-07 and draft-06 dependentRequired
        // is unknown, so the instance is valid only when $schema chose the old dialect.
        string schemaText = "{ \"$schema\": \"" + metaSchemaUri + "\", \"dependentRequired\": { \"a\": [ \"b\" ] }, \"items\": [ { \"type\": \"integer\" } ] }";

        AssertValid(Evaluate(Dialect.Draft202012, schemaText, """{ "a": 1 }"""));
        AssertUnits(Evaluate(Dialect.Draft202012, schemaText, "[ \"x\" ]"), ("/items", ""), ("/items/0/type", "/0"));
    }

    [Fact]
    public void Schema_draft_06_makes_if_unknown_and_schema_draft_07_makes_it_apply()
    {
        const string body = "\"if\": { \"const\": 1 }, \"then\": false";

        AssertValid(Evaluate(Dialect.Draft202012, "{ \"$schema\": \"" + Draft06 + "\", " + body + " }", "1"));
        AssertNotValid(Evaluate(Dialect.Draft202012, "{ \"$schema\": \"" + Draft07 + "\", " + body + " }", "1"));
    }

    [Theory]
    [InlineData("https://json-schema.org/draft-07/schema")]
    [InlineData("https://json-schema.org/draft-07/schema#")]
    [InlineData("https://json-schema.org/draft-06/schema")]
    [InlineData("https://json-schema.org/draft-06/schema#")]
    public void Schema_with_https_names_nothing(string metaSchemaUri)
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, "{ \"$schema\": \"" + metaSchemaUri + "\" }"));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    // A document whose root has $schema uses the dialect it names, whatever DefaultDialect says.
    [Fact]
    public void Schema_wins_over_the_default_dialect()
    {
        string newSchema = "{ \"$schema\": \"" + Draft202012 + "\", \"dependentRequired\": { \"a\": [ \"b\" ] } }";
        string oldSchema = "{ \"$schema\": \"" + Draft07 + "\", \"dependentRequired\": { \"a\": [ \"b\" ] } }";
        string draft06Schema = "{ \"$schema\": \"" + Draft06 + "\", \"if\": { \"const\": 1 }, \"then\": false }";

        AssertNotValid(Evaluate(Dialect.Draft07, newSchema, """{ "a": 1 }"""));
        AssertNotValid(Evaluate(Dialect.Draft06, newSchema, """{ "a": 1 }"""));
        AssertValid(Evaluate(Dialect.Draft201909, oldSchema, """{ "a": 1 }"""));
        AssertValid(Evaluate(Dialect.Draft07, draft06Schema, "1"));
    }

    // Documents that mix dialects. Each schema resource is read with its own dialect.

    private static (string RetrievalUri, string SchemaText)[] MixedByReference() =>
    [
        ("https://example.com/seven.json", $$"""
            {
              "$schema": "{{Draft07}}",
              "properties": {
                "x": { "$ref": "twenty.json" },
                "y": { "$ref": "#/definitions/text", "maxLength": 1 }
              },
              "definitions": { "text": { "type": "string" } },
              "dependentRequired": { "a": [ "b" ] }
            }
            """),
        ("https://example.com/twenty.json", $$"""
            {
              "$schema": "{{Draft202012}}",
              "properties": { "back": { "$ref": "seven.json" } },
              "dependentRequired": { "c": [ "d" ] }
            }
            """),
    ];

    [Fact]
    public void A_draft_07_document_refers_to_a_2020_12_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedByReference());
        Uri seven = new("https://example.com/seven.json");

        AssertValid(validator.Evaluate(seven, Parse("""{ "a": 1, "y": "long", "x": { "d": 1 } }""")));
        AssertUnits(
            validator.Evaluate(seven, Parse("""{ "x": { "c": 1 } }""")),
            ("/properties", ""),
            ("/properties/x/$ref", "/x"),
            ("/properties/x/$ref/dependentRequired", "/x"));
    }

    [Fact]
    public void A_2020_12_document_refers_to_a_draft_07_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, MixedByReference());
        Uri twenty = new("https://example.com/twenty.json");

        AssertValid(validator.Evaluate(twenty, Parse("""{ "back": { "a": 1, "y": "long" } }""")));
        AssertHasUnit(validator.Evaluate(twenty, Parse("""{ "back": { "y": 5 } }""")), "/properties/back/$ref/properties/y/$ref/type", "/back/y");
        AssertHasUnit(validator.Evaluate(twenty, Parse("""{ "c": 1 }""")), "/dependentRequired", "");
    }

    [Fact]
    public void A_draft_06_document_refers_to_a_2019_09_document_and_each_follows_its_own_dialect()
    {
        Validator validator = NewValidator(
            Dialect.Draft202012,
            false,
            ("https://example.com/six.json", "{ \"$schema\": \"" + Draft06 + "\", \"if\": { \"const\": 1 }, \"then\": false, \"items\": { \"$ref\": \"nineteen.json\" } }"),
            ("https://example.com/nineteen.json", "{ \"$schema\": \"" + Draft201909 + "\", \"if\": { \"const\": 1 }, \"then\": false }"));
        Uri six = new("https://example.com/six.json");

        AssertValid(validator.Evaluate(six, Parse("1")));
        AssertValid(validator.Evaluate(six, Parse("[ 2 ]")));
        AssertHasUnit(validator.Evaluate(six, Parse("[ 1 ]")), "/items/$ref/then", "/0");
    }

    private const string EmbeddedDraft07 = $$"""
        {
          "$schema": "{{Draft202012}}",
          "$ref": "old.json",
          "dependentRequired": { "c": [ "d" ] },
          "$defs": {
            "old": {
              "$id": "old.json",
              "$schema": "{{Draft07}}",
              "items": [ { "type": "integer" } ],
              "additionalItems": false,
              "dependentRequired": { "a": [ "b" ] }
            }
          }
        }
        """;

    [Fact]
    public void A_2020_12_document_embeds_a_draft_07_resource_and_each_part_follows_its_own_dialect()
    {
        AssertValid(Evaluate(Dialect.Draft202012, EmbeddedDraft07, "[ 1 ]"));
        AssertValid(Evaluate(Dialect.Draft202012, EmbeddedDraft07, """{ "a": 1 }"""));
        AssertHasUnit(Evaluate(Dialect.Draft202012, EmbeddedDraft07, "[ \"x\" ]"), "/$ref/items/0/type", "/0");
        AssertHasUnit(Evaluate(Dialect.Draft202012, EmbeddedDraft07, "[ 1, 2 ]"), "/$ref/additionalItems", "/1");
        AssertUnits(Evaluate(Dialect.Draft202012, EmbeddedDraft07, """{ "c": 1 }"""), ("/dependentRequired", ""));
    }

    [Fact]
    public void The_embedded_draft_07_resource_is_found_by_its_id()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, EmbeddedDraft07));
        Uri old = new("https://example.com/old.json");

        AssertValid(validator.Evaluate(old, Parse("""{ "a": 1 }""")));
        AssertUnits(validator.Evaluate(old, Parse("[ 1, 2 ]")), ("/additionalItems", "/1"));
    }

    // Core 7: "The "$schema" keyword SHOULD be used in a root schema. It MUST NOT appear in subschemas." Draft-06
    // Core 7 says the same. The library refuses a schema that breaks this rule.
    [Theory]
    [MemberData(nameof(OldDialects))]
    public void Schema_in_a_subschema_with_an_id_is_refused(Dialect dialect)
    {
        string schemaText = "{ \"definitions\": { \"a\": { \"$id\": \"https://example.com/a.json\", \"$schema\": \"" + Draft202012 + "\" } } }";
        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    // Broken schemas. Core 7: "The current schema MUST be valid against the meta-schema identified by this URI."
    // Each row breaks a rule of the dialect's own meta-schema. Errors holds the failures with the schema as
    // the instance, so a unit is at the pointer of the bad value.

    public static TheoryData<Dialect, string, string> BrokenSchemaRows => new()
    {
        { Dialect.Draft07, """{ "type": 5 }""", "/type" },
        { Dialect.Draft07, """{ "exclusiveMaximum": true }""", "/exclusiveMaximum" },
        { Dialect.Draft07, """{ "definitions": { "a": { "minimum": "x" } } }""", "/definitions/a/minimum" },
        { Dialect.Draft07, """{ "dependencies": { "a": 5 } }""", "/dependencies/a" },
        { Dialect.Draft07, """{ "items": [ { "minItems": -1 } ] }""", "/items/0/minItems" },
        { Dialect.Draft07, """{ "if": 5 }""", "/if" },
        { Dialect.Draft06, """{ "type": "text" }""", "/type" },
        { Dialect.Draft06, """{ "exclusiveMinimum": true }""", "/exclusiveMinimum" },
        { Dialect.Draft06, """{ "definitions": { "a": { "maxLength": -1 } } }""", "/definitions/a/maxLength" },
        { Dialect.Draft06, """{ "dependencies": { "a": 5 } }""", "/dependencies/a" },
        { Dialect.Draft06, """{ "items": [ { "required": "a" } ] }""", "/items/0/required" },
        { Dialect.Draft06, """{ "additionalItems": 5 }""", "/additionalItems" },
    };

    [Theory]
    [MemberData(nameof(BrokenSchemaRows))]
    public void A_schema_that_breaks_the_meta_schema_of_its_dialect_is_refused(Dialect dialect, string schemaText, string badValuePointer)
    {
        Validator validator = NewValidator(dialect, false, (Base, schemaText));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }

    [Theory]
    [MemberData(nameof(BrokenSchemaRows))]
    public void A_broken_schema_named_by_schema_is_refused_whatever_the_default_dialect(Dialect dialect, string schemaText, string badValuePointer)
    {
        string metaSchemaUri = dialect == Dialect.Draft07 ? Draft07 : Draft06;
        string withSchema = "{ \"$schema\": \"" + metaSchemaUri + "\", " + schemaText.TrimStart()[1..];
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, withSchema));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == badValuePointer);
    }
}
