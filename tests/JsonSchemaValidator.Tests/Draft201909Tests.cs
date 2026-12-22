using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The 2019-09 dialect, through the public API only. Each expected result comes from the 2019-09 Core and Validation
/// texts (draft-handrews-json-schema-02 and draft-handrews-json-schema-validation-02), or from the 2020-12 texts where a
/// test sets the two dialects side by side. Where the texts leave a choice open, the comment on the test says what the
/// library does. Section numbers name the 2019-09 Core text unless a test says otherwise. No test depends on the order
/// of units or reads exception message text.
/// </summary>
public class Draft201909Tests
{
    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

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

    private static EvaluationResult Evaluate201909(string schemaText, string instanceJson)
    {
        return Evaluate(Dialect.Draft201909, schemaText, instanceJson);
    }

    private static void AssertValid(EvaluationResult result)
    {
        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    /// <summary>
    /// Asserts that the result is not valid and that its units are exactly the given pairs of keyword location and
    /// instance location, in any order.
    /// </summary>
    private static void AssertUnits(EvaluationResult result, params (string KeywordLocation, string InstanceLocation)[] expected)
    {
        Assert.False(result.Valid);
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));

        List<(string, string)> expectedSorted = expected.Select(pair => (pair.KeywordLocation, pair.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();
        List<(string, string)> actualSorted = result.Errors.Select(unit => (unit.KeywordLocation, unit.InstanceLocation))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal).ThenBy(pair => pair.Item2, StringComparer.Ordinal).ToList();

        Assert.Equal(expectedSorted, actualSorted);
    }

    private static void AssertHasUnit(EvaluationResult result, string keywordLocation, string instanceLocation)
    {
        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation == instanceLocation);
    }

    // $recursiveRef and $recursiveAnchor, section 8.2.4.2.
    //
    // Three documents. https://e/a refers to https://e/b, which refers to https://e/c. Only c holds the $recursiveRef,
    // and it applies to each item of a nested array. a forbids an array with an item equal to 2 and b forbids an
    // array with an item equal to 3, each through "not", "type" and "contains". "type" keeps "not" from failing on an
    // integer, because "contains" passes for a value that is not an array. So the schema a nested array is checked against shows in the result:
    // [[1,2]] fails only when the recursion lands on a, and [[1,3]] fails only when it lands on b.

    private static (string RetrievalUri, string SchemaText)[] RecursiveChain(string anchorOfA, string anchorOfB, string anchorOfC)
    {
        return
        [
            ("https://e/a", "{ " + anchorOfA + "\"$ref\": \"b\", \"not\": { \"type\": \"array\", \"contains\": { \"const\": 2 } } }"),
            ("https://e/b", "{ " + anchorOfB + "\"$ref\": \"c\", \"not\": { \"type\": \"array\", \"contains\": { \"const\": 3 } } }"),
            ("https://e/c", "{ " + anchorOfC + "\"anyOf\": [ { \"type\": \"integer\" }, { \"type\": \"array\", \"items\": { \"$recursiveRef\": \"#\" } } ] }"),
        ];
    }

    private const string AnchorTrue = "\"$recursiveAnchor\": true, ";

    private const string AnchorFalse = "\"$recursiveAnchor\": false, ";

    private const string NoAnchor = "";

    public static TheoryData<string, string, string, bool, bool> RecursiveChainRows => new()
    {
        // The target c has no $recursiveAnchor, or has it with false. "Omitting this keyword has the same behavior
        // as a value of false", and "If this keyword is set to false, the base URI is unchanged" (8.2.4.2.2). So
        // $recursiveRef behaves as $ref to c, and neither 2 nor 3 is forbidden in the nested array.
        { AnchorTrue, AnchorTrue, NoAnchor, true, true },
        { AnchorTrue, AnchorTrue, AnchorFalse, true, true },
        { NoAnchor, NoAnchor, NoAnchor, true, true },
        // c has true, and so do a and b. The outermost schema in the dynamic scope with true is a (8.2.4.2.2), so
        // the nested array is checked against a, which forbids 2 and refers to b, which forbids 3.
        { AnchorTrue, AnchorTrue, AnchorTrue, false, false },
        // c and b have true, and a has none or false. The outermost with true is b, which forbids 3.
        { NoAnchor, AnchorTrue, AnchorTrue, true, false },
        { AnchorFalse, AnchorTrue, AnchorTrue, true, false },
        // Only c has true. The outermost with true is c itself, so the base URI does not change.
        { NoAnchor, NoAnchor, AnchorTrue, true, true },
    };

    [Theory]
    [MemberData(nameof(RecursiveChainRows))]
    public void Recursive_ref_lands_on_the_outermost_schema_with_recursive_anchor_true_or_acts_as_ref(
        string anchorOfA, string anchorOfB, string anchorOfC, bool validWithTwo, bool validWithThree)
    {
        Validator validator = NewValidator(Dialect.Draft201909, false, RecursiveChain(anchorOfA, anchorOfB, anchorOfC));

        Assert.Equal(validWithTwo, validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 2 ] ]")).Valid);
        Assert.Equal(validWithThree, validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 3 ] ]")).Valid);
        Assert.True(validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 4 ] ]")).Valid);
    }

    [Fact]
    public void Recursive_ref_is_in_the_keyword_location_of_the_failures_under_it()
    {
        // Section 10.3.1: the keyword location "MUST include any by-reference applicators such as "$ref" or
        // "$recursiveRef"". The nested array [1,2] is at /0 and the recursion lands on a, whose "not" fails there.
        Validator validator = NewValidator(Dialect.Draft201909, false, RecursiveChain(AnchorTrue, AnchorTrue, AnchorTrue));

        EvaluationResult result = validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 2 ] ]"));

        AssertHasUnit(result, "/$ref/$ref/anyOf/1/items/$recursiveRef", "/0");
        AssertHasUnit(result, "/$ref/$ref/anyOf/1/items/$recursiveRef/not", "/0");
    }

    // The example of Appendix C. "tree" allows any property. "strict-tree" refers to "tree" and forbids properties
    // "tree" did not evaluate.
    //
    // The steps, from the appendix, for strict-tree against { "children": [ { "daat": 1 } ] }.
    // 1. strict-tree has $recursiveAnchor true. Its $ref goes to tree, which also has it.
    // 2. tree's "properties" applies "children", whose "items" holds { "$recursiveRef": "#" }. The dynamic path is
    //    #/$ref/properties/children/items/$recursiveRef.
    // 3. The base URI there is https://example.com/tree, so "#" first resolves to https://example.com/tree#.
    // 4. That target has $recursiveAnchor true, so the dynamic scope is searched. Both strict-tree (at "#") and tree
    //    (at "#/$ref") have true. The outermost is strict-tree.
    // 5. "#" resolves against https://example.com/strict-tree, so the item { "daat": 1 } is checked against
    //    strict-tree. "daat" is not evaluated by tree's "properties", so "unevaluatedProperties": false fails.

    private const string TreeSchema = """
        {
            "$schema": "https://json-schema.org/draft/2019-09/schema",
            "$id": "https://example.com/tree",
            "$recursiveAnchor": true,

            "type": "object",
            "properties": {
                "data": true,
                "children": {
                    "type": "array",
                    "items": {
                        "$recursiveRef": "#"
                    }
                }
            }
        }
        """;

    private const string StrictTreeSchema = """
        {
            "$schema": "https://json-schema.org/draft/2019-09/schema",
            "$id": "https://example.com/strict-tree",
            "$recursiveAnchor": true,

            "$ref": "tree",
            "unevaluatedProperties": false
        }
        """;

    private static Validator TreeValidator()
    {
        return NewValidator(Dialect.Draft202012, false, ("https://example.com/tree", TreeSchema), ("https://example.com/strict-tree", StrictTreeSchema));
    }

    [Fact]
    public void Appendix_c_strict_tree_rejects_a_misspelled_property_in_a_child()
    {
        EvaluationResult result = TreeValidator().Evaluate(new Uri("https://example.com/strict-tree"), Parse("""{ "children": [ { "daat": 1 } ] }"""));

        Assert.False(result.Valid);
        AssertHasUnit(result, "/$ref/properties/children/items/$recursiveRef", "/children/0");
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/$ref/properties/children/items/$recursiveRef/unevaluatedProperties"
            && unit.InstanceLocation.StartsWith("/children/0", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "children": [ { "data": 1 } ] }""")]
    [InlineData("""{ "data": 1, "children": [ { "data": 2, "children": [] } ] }""")]
    public void Appendix_c_strict_tree_accepts_children_with_only_known_properties(string instanceJson)
    {
        AssertValid(TreeValidator().Evaluate(new Uri("https://example.com/strict-tree"), Parse(instanceJson)));
    }

    [Fact]
    public void Appendix_c_tree_alone_accepts_the_misspelled_property()
    {
        AssertValid(TreeValidator().Evaluate(new Uri("https://example.com/tree"), Parse("""{ "children": [ { "daat": 1 } ] }""")));
    }

    [Fact]
    public void Appendix_c_strict_tree_rejects_a_misspelled_property_at_the_root()
    {
        EvaluationResult result = TreeValidator().Evaluate(new Uri("https://example.com/strict-tree"), Parse("""{ "daat": 1 }"""));

        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == "/unevaluatedProperties");
    }

    [Theory]
    // Section 8.2.4.2.1: "The behavior of this keyword is defined only for the value "#". Implementations MAY choose
    // to consider other values to be errors." The library refuses them.
    [InlineData("""{ "$recursiveRef": "#/$defs/a", "$defs": { "a": true } }""")]
    [InlineData("""{ "$recursiveRef": "https://example.com/schema.json" }""")]
    [InlineData("""{ "properties": { "x": { "$recursiveRef": "#/$defs/a" } }, "$defs": { "a": true } }""")]
    public void A_recursive_ref_value_other_than_the_empty_fragment_is_refused(string schemaText)
    {
        Validator validator = NewValidator(Dialect.Draft201909, false, (Base, schemaText));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("null")));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
    }

    [Fact]
    public void A_recursive_anchor_does_not_change_where_a_plain_ref_goes()
    {
        // Section 7.4: "$recursiveAnchor" "limits its URI resolution effects to the matching "$recursiveRef" keyword,
        // leaving "$ref" undisturbed". Here c uses "$ref": "#" instead, so the nested array is checked against c even
        // though a, b and c all have $recursiveAnchor true.
        (string RetrievalUri, string SchemaText)[] documents = RecursiveChain(AnchorTrue, AnchorTrue, AnchorTrue);
        documents[2] = (documents[2].RetrievalUri, documents[2].SchemaText.Replace("$recursiveRef", "$ref", StringComparison.Ordinal));
        Validator validator = NewValidator(Dialect.Draft201909, false, documents);

        Assert.True(validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 2 ] ]")).Valid);
        Assert.True(validator.Evaluate(new Uri("https://e/a"), Parse("[ [ 1, 3 ] ]")).Valid);
    }

    // items as an array, and additionalItems, sections 9.3.1.1 and 9.3.1.2.

    private const string IntegerThenString = """{ "items": [ { "type": "integer" }, { "type": "string" } ] }""";

    [Theory]
    [InlineData("[ 1, \"a\" ]")]
    // "if any": an item past the end of the array of schemas is not checked by "items".
    [InlineData("[ 1, \"a\", null, {} ]")]
    // Fewer items than schemas.
    [InlineData("[ 1 ]")]
    [InlineData("[]")]
    // Not an array.
    [InlineData("\"not an array\"")]
    public void Items_as_an_array_checks_each_position_and_nothing_past_it(string instanceJson)
    {
        AssertValid(Evaluate201909(IntegerThenString, instanceJson));
    }

    [Fact]
    public void Items_as_an_array_reports_each_position_under_items()
    {
        EvaluationResult result = Evaluate201909(IntegerThenString, "[ \"a\", 1 ]");

        AssertUnits(result, ("/items", ""), ("/items/0/type", "/0"), ("/items/1/type", "/1"));
    }

    [Fact]
    public void Additional_items_false_rejects_each_item_past_the_array_of_items()
    {
        const string schemaText = """{ "items": [ { "type": "integer" }, { "type": "string" } ], "additionalItems": false }""";

        AssertValid(Evaluate201909(schemaText, "[ 1, \"a\" ]"));
        AssertUnits(Evaluate201909(schemaText, "[ 1, \"a\", null, 2 ]"), ("/additionalItems", "/2"), ("/additionalItems", "/3"));
    }

    [Fact]
    public void Additional_items_as_a_schema_checks_only_the_items_past_the_array_of_items()
    {
        const string schemaText = """{ "items": [ true ], "additionalItems": { "type": "integer" } }""";

        AssertValid(Evaluate201909(schemaText, "[ \"x\", 1, 2 ]"));
        AssertUnits(Evaluate201909(schemaText, "[ null, \"x\", 2, \"y\" ]"),
            ("/additionalItems", ""), ("/additionalItems/type", "/1"), ("/additionalItems/type", "/3"));
    }

    [Theory]
    // Section 9.3.1.2: "if "items" is absent or its annotation result is the boolean true, "additionalItems" MUST be
    // ignored."
    [InlineData("""{ "items": { "type": "integer" }, "additionalItems": false }""", "[ 1, 2, 3 ]")]
    [InlineData("""{ "additionalItems": false }""", "[ 1, 2, 3 ]")]
    [InlineData("""{ "additionalItems": { "type": "string" } }""", "[ 1, 2, 3 ]")]
    // It looks only at "items" in the same schema object, not inside an applicator.
    [InlineData("""{ "allOf": [ { "items": [ true ] } ], "additionalItems": false }""", "[ 1, 2, 3 ]")]
    public void Additional_items_is_ignored_when_items_is_one_schema_or_absent(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate201909(schemaText, instanceJson));
    }

    [Fact]
    public void Items_as_one_schema_reports_each_failed_item()
    {
        AssertUnits(Evaluate201909("""{ "items": { "type": "integer" } }""", "[ 1, \"x\" ]"), ("/items", ""), ("/items/type", "/1"));
    }

    [Theory]
    [InlineData("""{ "prefixItems": [ { "type": "integer" } ] }""", "[ \"x\" ]")]
    [InlineData("""{ "prefixItems": [ false ], "items": { "type": "string" } }""", "[ \"x\", \"y\" ]")]
    public void Prefix_items_is_not_a_keyword_in_2019_09(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate201909(schemaText, instanceJson));
    }

    [Fact]
    public void Prefix_items_is_a_keyword_in_2020_12_as_a_control()
    {
        Assert.False(Evaluate(Dialect.Draft202012, """{ "prefixItems": [ { "type": "integer" } ] }""", "[ \"x\" ]").Valid);
    }

    [Theory]
    // In 2020-12 "additionalItems" was replaced by "items" (2020-12 Core section 10.3.1.2), so it is unknown there.
    [InlineData("""{ "prefixItems": [ true ], "additionalItems": false }""", "[ 1, 2, 3 ]")]
    [InlineData("""{ "additionalItems": false }""", "[ 1, 2, 3 ]")]
    public void Additional_items_is_not_a_keyword_in_2020_12(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft202012, schemaText, instanceJson));
    }

    [Fact]
    public void Items_as_an_array_is_refused_by_the_2020_12_meta_schema()
    {
        // 2020-12 Core section 10.3.1.2: the value of "items" "MUST be a valid JSON Schema". An array is not one.
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, IntegerThenString));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("[]")));

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/items");
    }

    // unevaluatedItems, section 9.3.1.3, and contains, section 9.3.1.4.
    //
    // Section 9.3.1.3 names the annotations unevaluatedItems reads: "Specifically, the annotations from "items" and
    // "additionalItems", which can come from those keywords when they are adjacent to the "unevaluatedItems"
    // keyword. Those two annotations, as well as "unevaluatedItems", can also result from any and all adjacent
    // in-place applicator keywords." Section 9.3.1.4 gives "contains" no annotation: "An array instance is valid
    // against "contains" if at least one of its elements is valid against the given schema." So in 2019-09
    // "contains" does not count as evaluating an item. 2020-12 Core section 11.2 adds it: "Specifically, the
    // annotations from "prefixItems", "items", and "contains"".

    [Theory]
    [InlineData("""{ "items": [ { "type": "integer" } ], "unevaluatedItems": false }""", "[ 1 ]")]
    [InlineData("""{ "items": [ true ], "additionalItems": { "type": "integer" }, "unevaluatedItems": false }""", "[ \"x\", 1, 2 ]")]
    [InlineData("""{ "items": { "type": "integer" }, "unevaluatedItems": false }""", "[ 1, 2 ]")]
    [InlineData("""{ "allOf": [ { "items": [ true, true ] } ], "unevaluatedItems": false }""", "[ 1, 2 ]")]
    [InlineData("""{ "allOf": [ { "items": [ true ], "additionalItems": true } ], "unevaluatedItems": false }""", "[ 1, 2, 3 ]")]
    [InlineData("""{ "items": [ true ], "unevaluatedItems": { "type": "string" } }""", "[ 1, \"x\", \"y\" ]")]
    public void Unevaluated_items_sees_items_and_additional_items(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate201909(schemaText, instanceJson));
    }

    [Fact]
    public void Unevaluated_items_rejects_what_an_array_of_items_did_not_reach()
    {
        AssertUnits(Evaluate201909("""{ "items": [ { "type": "integer" } ], "unevaluatedItems": false }""", "[ 1, 2 ]"), ("/unevaluatedItems", "/1"));
    }

    [Fact]
    public void Unevaluated_items_rejects_what_an_array_of_items_in_an_applicator_did_not_reach()
    {
        AssertUnits(Evaluate201909("""{ "allOf": [ { "items": [ true ] } ], "unevaluatedItems": false }""", "[ 1, 2 ]"), ("/unevaluatedItems", "/1"));
    }

    [Fact]
    public void Contains_does_not_evaluate_items_in_2019_09()
    {
        AssertUnits(Evaluate201909("""{ "contains": { "type": "string" }, "unevaluatedItems": false }""", "[ \"x\" ]"), ("/unevaluatedItems", "/0"));
        AssertUnits(Evaluate201909("""{ "items": [ true ], "contains": { "type": "string" }, "unevaluatedItems": false }""", "[ 1, \"x\" ]"), ("/unevaluatedItems", "/1"));
        AssertUnits(Evaluate201909("""{ "allOf": [ { "contains": { "type": "string" } } ], "unevaluatedItems": false }""", "[ \"x\" ]"), ("/unevaluatedItems", "/0"));
    }

    [Theory]
    [InlineData("""{ "contains": { "type": "string" }, "unevaluatedItems": false }""", "[ \"x\" ]")]
    [InlineData("""{ "prefixItems": [ true ], "contains": { "type": "string" }, "unevaluatedItems": false }""", "[ 1, \"x\" ]")]
    [InlineData("""{ "allOf": [ { "contains": { "type": "string" } } ], "unevaluatedItems": false }""", "[ \"x\" ]")]
    public void Contains_evaluates_the_items_it_matched_in_2020_12(string schemaText, string instanceJson)
    {
        AssertValid(Evaluate(Dialect.Draft202012, schemaText, instanceJson));
    }

    // Anchor names. 2019-09 section 8.2.3: the value "MUST start with a letter ([A-Za-z]), followed by any number of
    // letters, digits ([0-9]), hyphens ("-"), underscores ("_"), colons (":"), or periods (".")." 2020-12 Core
    // section 8.2.2: it "MUST start with a letter ([A-Za-z]) or underscore ("_"), followed by any number of letters,
    // digits ([0-9]), hyphens ("-"), underscores ("_"), and periods (".")." A colon is allowed only in 2019-09, and a
    // leading underscore only in 2020-12.

    [Theory]
    [InlineData("a:b")]
    [InlineData("urn:x")]
    [InlineData("A1-b_c.d:e")]
    public void An_anchor_name_with_a_colon_works_in_2019_09(string name)
    {
        string schemaText = "{ \"$defs\": { \"s\": { \"$anchor\": \"" + name + "\", \"type\": \"string\" } }, \"$ref\": \"#" + name + "\" }";

        AssertValid(Evaluate201909(schemaText, "\"x\""));
        Assert.False(Evaluate201909(schemaText, "1").Valid);
    }

    [Theory]
    [InlineData("a:b")]
    [InlineData("urn:x")]
    public void An_anchor_name_with_a_colon_is_refused_in_2020_12(string name)
    {
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, "{ \"$anchor\": \"" + name + "\" }"));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("null")));

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$anchor");
    }

    [Theory]
    [InlineData("_a")]
    [InlineData("_")]
    public void An_anchor_name_with_a_leading_underscore_is_refused_in_2019_09(string name)
    {
        Validator validator = NewValidator(Dialect.Draft201909, false, (Base, "{ \"$anchor\": \"" + name + "\" }"));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("null")));

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$anchor");
    }

    [Theory]
    [InlineData("_a")]
    [InlineData("_")]
    public void An_anchor_name_with_a_leading_underscore_works_in_2020_12(string name)
    {
        string schemaText = "{ \"$defs\": { \"s\": { \"$anchor\": \"" + name + "\", \"type\": \"string\" } }, \"$ref\": \"#" + name + "\" }";

        AssertValid(Evaluate(Dialect.Draft202012, schemaText, "\"x\""));
        Assert.False(Evaluate(Dialect.Draft202012, schemaText, "1").Valid);
    }

    // $dynamicRef and $dynamicAnchor are 2020-12 keywords, and $recursiveRef and $recursiveAnchor are 2019-09
    // keywords. In the other dialect each is an unknown keyword, which section 4.3.1 of the 2019-09 Core text says
    // "SHOULD be ignored".

    [Theory]
    [InlineData("""{ "$dynamicRef": "#/$defs/s", "$defs": { "s": { "type": "string" } } }""")]
    [InlineData("""{ "$dynamicRef": "https://example.com/nothing-here" }""")]
    public void Dynamic_ref_is_not_a_keyword_in_2019_09(string schemaText)
    {
        AssertValid(Evaluate201909(schemaText, "1"));
    }

    [Fact]
    public void Dynamic_anchor_makes_no_fragment_in_2019_09()
    {
        Validator validator = NewValidator(Dialect.Draft201909, false, (Base, """{ "$defs": { "s": { "$dynamicAnchor": "x", "type": "string" } }, "$ref": "#x" }"""));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    [Fact]
    public void Dynamic_ref_is_a_keyword_in_2020_12_as_a_control()
    {
        Assert.False(Evaluate(Dialect.Draft202012, """{ "$dynamicRef": "#/$defs/s", "$defs": { "s": { "type": "string" } } }""", "1").Valid);
    }

    [Theory]
    [InlineData("""{ "$recursiveRef": "#/$defs/s", "$defs": { "s": { "type": "string" } } }""")]
    [InlineData("""{ "$recursiveRef": "https://example.com/nothing-here" }""")]
    [InlineData("""{ "$recursiveAnchor": "x", "$recursiveRef": "#/$defs/s", "$defs": { "s": { "type": "string" } } }""")]
    public void Recursive_ref_and_recursive_anchor_are_not_keywords_in_2020_12(string schemaText)
    {
        AssertValid(Evaluate(Dialect.Draft202012, schemaText, """{ "a": 1 }"""));
    }

    [Fact]
    public void Recursive_anchor_true_is_refused_by_the_2020_12_meta_schema()
    {
        // The 2020-12 dialect meta-schema keeps "$recursiveAnchor" in its "properties" as deprecated, with
        // "$ref": "meta/core#/$defs/anchorString", so its value must be an anchor string there, not a boolean.
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, """{ "$recursiveAnchor": true }"""));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/$recursiveAnchor");
    }

    // Vocabularies, section 8.1.2.

    private const string NoValidationMetaSchema201909 = """
        {
          "$schema": "https://json-schema.org/draft/2019-09/schema",
          "$id": "https://e/meta-no-validation",
          "$vocabulary": {
            "https://json-schema.org/draft/2019-09/vocab/core": true,
            "https://json-schema.org/draft/2019-09/vocab/applicator": true
          },
          "$recursiveAnchor": true,
          "allOf": [
            { "$ref": "https://json-schema.org/draft/2019-09/meta/core" },
            { "$ref": "https://json-schema.org/draft/2019-09/meta/applicator" }
          ]
        }
        """;

    [Fact]
    public void A_2019_09_meta_schema_without_the_validation_vocabulary_turns_minimum_off()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false,
            ("https://e/meta-no-validation", NoValidationMetaSchema201909),
            ("https://e/s", """{ "$schema": "https://e/meta-no-validation", "properties": { "n": { "minimum": 10 } }, "minimum": 5 }"""));

        AssertValid(validator.Evaluate(new Uri("https://e/s"), Parse("1")));
        AssertValid(validator.Evaluate(new Uri("https://e/s"), Parse("""{ "n": 1 }""")));
    }

    [Fact]
    public void A_2019_09_meta_schema_without_the_validation_vocabulary_keeps_the_applicator_vocabulary()
    {
        Validator validator = NewValidator(Dialect.Draft202012, false,
            ("https://e/meta-no-validation", NoValidationMetaSchema201909),
            ("https://e/s", """{ "$schema": "https://e/meta-no-validation", "properties": { "n": false } }"""));

        Assert.False(validator.Evaluate(new Uri("https://e/s"), Parse("""{ "n": 1 }""")).Valid);
    }

    [Fact]
    public void The_standard_2019_09_meta_schema_keeps_minimum_on_as_a_control()
    {
        AssertUnits(Evaluate(Dialect.Draft202012, """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "minimum": 5 }""", "1"), ("/minimum", ""));
    }

    [Fact]
    public void A_2019_09_meta_schema_that_requires_a_2020_12_vocabulary_is_refused()
    {
        // Section 8.1.2: "If the value is true, then implementations that do not recognize the vocabulary MUST refuse
        // to process any schemas that declare this meta-schema with "$schema"." The 2020-12 Validation vocabulary is
        // not one of the vocabularies the 2019-09 text defines.
        const string metaSchemaText = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "$id": "https://e/meta-mixed",
              "$vocabulary": {
                "https://json-schema.org/draft/2019-09/vocab/core": true,
                "https://json-schema.org/draft/2020-12/vocab/validation": true
              },
              "$recursiveAnchor": true
            }
            """;
        Validator validator = NewValidator(Dialect.Draft202012, false, ("https://e/meta-mixed", metaSchemaText), ("https://e/s", """{ "$schema": "https://e/meta-mixed" }"""));

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(new Uri("https://e/s"), Parse("1")));

        Assert.Equal(new Uri("https://e/s"), exception.RetrievalUri);
    }

    // format in 2019-09, Validation section 7.2. The 2019-09 meta-schema lists the Format vocabulary with false, so
    // "format" "MUST NOT evaluate "format" as an assertion unless it is explicitly configured to do so" (7.2.2).
    // AssertFormat is that configuration. Section 7.2.3: "An implementation MUST NOT fail validation or cease
    // processing due to an unknown format attribute."

    [Theory]
    [InlineData("""{ "format": "ipv4" }""", "\"not an address\"")]
    [InlineData("""{ "format": "date" }""", "\"2019-13-45\"")]
    [InlineData("""{ "format": "uuid" }""", "\"not a uuid\"")]
    [InlineData("""{ "format": "duration" }""", "\"P\"")]
    public void Format_does_not_assert_in_2019_09_by_default(string schemaText, string instanceJson)
    {
        AssertValid(NewValidator(Dialect.Draft201909, false, (Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson)));
    }

    [Theory]
    [InlineData("""{ "format": "ipv4" }""", "\"not an address\"")]
    [InlineData("""{ "format": "date" }""", "\"2019-13-45\"")]
    [InlineData("""{ "format": "uuid" }""", "\"not a uuid\"")]
    [InlineData("""{ "format": "duration" }""", "\"P\"")]
    public void Format_asserts_in_2019_09_when_assert_format_is_on(string schemaText, string instanceJson)
    {
        AssertUnits(NewValidator(Dialect.Draft201909, true, (Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson)), ("/format", ""));
    }

    [Theory]
    [InlineData("""{ "format": "ipv4" }""", "\"127.0.0.1\"")]
    [InlineData("""{ "format": "date" }""", "\"2019-09-16\"")]
    [InlineData("""{ "format": "uuid" }""", "\"2eb8aa08-aa98-11ea-b4aa-73b441d16380\"")]
    [InlineData("""{ "format": "duration" }""", "\"P4DT12H30M5S\"")]
    public void A_matching_value_is_valid_in_2019_09_when_assert_format_is_on(string schemaText, string instanceJson)
    {
        AssertValid(NewValidator(Dialect.Draft201909, true, (Base, schemaText)).Evaluate(SchemaUri, Parse(instanceJson)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unknown_format_never_fails_in_2019_09(bool assertFormat)
    {
        AssertValid(NewValidator(Dialect.Draft201909, assertFormat, (Base, """{ "format": "no-such-format" }""")).Evaluate(SchemaUri, Parse("\"x\"")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unknown_format_never_fails_under_a_2019_09_meta_schema_that_lists_the_format_vocabulary_with_true(bool assertFormat)
    {
        // Section 7.2.3 holds whatever the value of the vocabulary in $vocabulary.
        const string metaSchemaText = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "$id": "https://e/meta-format",
              "$vocabulary": {
                "https://json-schema.org/draft/2019-09/vocab/core": true,
                "https://json-schema.org/draft/2019-09/vocab/format": true
              },
              "$recursiveAnchor": true,
              "allOf": [
                { "$ref": "https://json-schema.org/draft/2019-09/meta/core" },
                { "$ref": "https://json-schema.org/draft/2019-09/meta/format" }
              ]
            }
            """;
        Validator validator = NewValidator(Dialect.Draft202012, assertFormat,
            ("https://e/meta-format", metaSchemaText),
            ("https://e/s", """{ "$schema": "https://e/meta-format", "format": "no-such-format" }"""));

        AssertValid(validator.Evaluate(new Uri("https://e/s"), Parse("\"x\"")));
    }

    // Mixed documents. Each schema resource follows its own dialect: the one its $schema names, else the one of the
    // resource around it, else DefaultDialect at a document root.
    // An array-form "items" with "additionalItems" exists only in 2019-09, and "prefixItems" only in 2020-12.

    private const string OldArraySchema = """
        { "$schema": "https://json-schema.org/draft/2019-09/schema", "items": [ { "type": "integer" } ], "additionalItems": false, "prefixItems": [ { "type": "string" } ] }
        """;

    private const string NewArraySchema = """
        { "$schema": "https://json-schema.org/draft/2020-12/schema", "prefixItems": [ { "type": "integer" } ], "items": false, "additionalItems": { "type": "string" } }
        """;

    // The same answers hold for both: [1] is valid, ["x"] fails the first position, and [1, 2] fails the second.
    // If the 2019-09 schema were read as 2020-12, its array-form "items" would make it an invalid schema, and [1]
    // would fail its "prefixItems". If the 2020-12 schema were read as 2019-09, "items": false would reject [1].
    private static void AssertArrayRules(Validator validator, Uri schemaUri)
    {
        Assert.True(validator.Evaluate(schemaUri, Parse("[ 1 ]")).Valid);
        Assert.False(validator.Evaluate(schemaUri, Parse("[ \"x\" ]")).Valid);
        Assert.False(validator.Evaluate(schemaUri, Parse("[ 1, 2 ]")).Valid);
    }

    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    public void A_2020_12_schema_that_refers_to_a_2019_09_document_reads_it_as_2019_09(Dialect defaultDialect)
    {
        Validator validator = NewValidator(defaultDialect, false,
            ("https://e/new", """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "$ref": "old" }"""),
            ("https://e/old", OldArraySchema));

        AssertArrayRules(validator, new Uri("https://e/new"));
    }

    [Theory]
    [InlineData(Dialect.Draft202012)]
    [InlineData(Dialect.Draft201909)]
    public void A_2019_09_schema_that_refers_to_a_2020_12_document_reads_it_as_2020_12(Dialect defaultDialect)
    {
        Validator validator = NewValidator(defaultDialect, false,
            ("https://e/old", """{ "$schema": "https://json-schema.org/draft/2019-09/schema", "$ref": "new" }"""),
            ("https://e/new", NewArraySchema));

        AssertArrayRules(validator, new Uri("https://e/old"));
    }

    [Fact]
    public void A_2019_09_resource_embedded_in_a_2020_12_document_follows_2019_09()
    {
        string schemaText = """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$defs": { "old": { "$id": "https://e/old",
            """ + OldArraySchema.Trim()[1..^1] + """
              } },
              "$ref": "https://e/old",
              "prefixItems": [ true ]
            }
            """;
        Validator validator = NewValidator(Dialect.Draft202012, false, ("https://e/s", schemaText));

        AssertArrayRules(validator, new Uri("https://e/s"));
    }

    [Fact]
    public void A_2020_12_resource_embedded_in_a_2019_09_document_follows_2020_12()
    {
        string schemaText = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "$defs": { "new": { "$id": "https://e/new",
            """ + NewArraySchema.Trim()[1..^1] + """
              } },
              "$ref": "https://e/new",
              "items": [ true ]
            }
            """;
        Validator validator = NewValidator(Dialect.Draft201909, false, ("https://e/s", schemaText));

        AssertArrayRules(validator, new Uri("https://e/s"));
    }

    [Fact]
    public void An_embedded_resource_without_schema_follows_the_dialect_of_the_resource_around_it()
    {
        // The inner resource has an $id and no $schema, so it is 2019-09 like the document, though DefaultDialect is
        // 2020-12.
        const string schemaText = """
            {
              "$schema": "https://json-schema.org/draft/2019-09/schema",
              "$defs": { "inner": { "$id": "https://e/inner", "items": [ { "type": "integer" } ], "additionalItems": false } },
              "$ref": "https://e/inner"
            }
            """;
        Validator validator = NewValidator(Dialect.Draft202012, false, ("https://e/s", schemaText));

        Assert.True(validator.Evaluate(new Uri("https://e/s"), Parse("[ 1 ]")).Valid);
        Assert.False(validator.Evaluate(new Uri("https://e/s"), Parse("[ \"x\" ]")).Valid);
        Assert.False(validator.Evaluate(new Uri("https://e/s"), Parse("[ 1, 2 ]")).Valid);
    }

    [Fact]
    public void A_2019_09_schema_keyword_wins_over_a_2020_12_default_dialect()
    {
        AssertArrayRules(NewValidator(Dialect.Draft202012, false, (Base, OldArraySchema)), SchemaUri);
    }

    [Fact]
    public void A_2020_12_schema_keyword_wins_over_a_2019_09_default_dialect()
    {
        AssertArrayRules(NewValidator(Dialect.Draft201909, false, (Base, NewArraySchema)), SchemaUri);
    }

    [Fact]
    public void The_default_dialect_decides_for_a_document_without_schema()
    {
        const string schemaText = """{ "items": [ { "type": "integer" } ], "additionalItems": false }""";

        // As 2019-09, [1, 2] fails "additionalItems". As 2020-12 an array-form "items" is not a schema.
        Assert.False(NewValidator(Dialect.Draft201909, false, (Base, schemaText)).Evaluate(SchemaUri, Parse("[ 1, 2 ]")).Valid);
        Validator validator = NewValidator(Dialect.Draft202012, false, (Base, schemaText));
        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("[ 1, 2 ]")));
    }

    // Broken 2019-09 schemas. Section 8.1.1: "The current schema MUST be valid against the meta-schema identified by
    // this URI." InvalidSchemaException.Errors holds the failures, with the schema as the instance,
    // so each unit's InstanceLocation is the pointer to the bad value.

    [Theory]
    [InlineData("""{ "type": 42 }""", "/type")]
    [InlineData("""{ "items": [ { "type": 42 } ] }""", "/items/0/type")]
    [InlineData("""{ "items": 5 }""", "/items")]
    [InlineData("""{ "additionalItems": 5 }""", "/additionalItems")]
    [InlineData("""{ "$recursiveAnchor": "yes" }""", "/$recursiveAnchor")]
    [InlineData("""{ "$recursiveRef": 5 }""", "/$recursiveRef")]
    [InlineData("""{ "properties": { "a": { "minimum": "ten" } } }""", "/properties/a/minimum")]
    [InlineData("""{ "$defs": { "x": { "minLength": -1 } } }""", "/$defs/x/minLength")]
    [InlineData("""{ "unevaluatedItems": 5 }""", "/unevaluatedItems")]
    [InlineData("""{ "allOf": [ { "items": [ { "required": "a" } ] } ] }""", "/allOf/0/items/0/required")]
    public void A_broken_2019_09_schema_is_refused_with_a_unit_at_the_bad_value(string schemaText, string pointer)
    {
        foreach (string text in new[] { schemaText, "{ \"$schema\": \"" + Draft201909 + "\", " + schemaText.TrimStart()[1..] })
        {
            Dialect defaultDialect = text == schemaText ? Dialect.Draft201909 : Dialect.Draft202012;
            Validator validator = NewValidator(defaultDialect, false, (Base, text));

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("null")));

            Assert.Equal(SchemaUri, exception.RetrievalUri);
            Assert.Contains(exception.Errors, unit => unit.InstanceLocation == pointer);
        }
    }

    [Fact]
    public void Either_dialect_meta_schema_can_be_named_whatever_the_default_dialect()
    {
        // Both dialect meta-schemas are built in, so a schema that names either as $schema and has no other keyword
        // is valid for any instance, whatever DefaultDialect says.
        AssertValid(Evaluate(Dialect.Draft201909, "{ \"$schema\": \"" + Draft202012 + "\" }", "1"));
        AssertValid(Evaluate(Dialect.Draft202012, "{ \"$schema\": \"" + Draft201909 + "\" }", "1"));
    }
}
