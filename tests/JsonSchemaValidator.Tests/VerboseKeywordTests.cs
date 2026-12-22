using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Every keyword of 2020-12 in the Verbose output format of section 12.4.4 of the JSON Schema Core standard: whether the
/// keyword has a node, its <see cref="OutputUnit.Valid"/>, its nested results and its <see cref="OutputUnit.Annotation"/>.
/// <para>
/// Each expected tree is written as the standard's JSON. A unit with no <c>absoluteKeywordLocation</c> has
/// <c>https://example.com/s#</c> followed by its keyword location. Through <c>$ref</c>, <c>$dynamicRef</c> or a name
/// that needs percent-encoding the location is written out. An <c>error</c> means only that
/// <see cref="OutputUnit.Error"/> is set, because the wording is not part of the contract. The order of units in a list
/// is not fixed.
/// </para>
/// </summary>
public class VerboseKeywordTests
{
    private static readonly Uri SchemaUri = new(OutputFormatCaseTree.CaseSchemaUri);

    private const string CoreOnlyMetaSchemaUri = "https://example.com/core-only";

    // A meta-schema with the Core vocabulary only.
    private const string CoreOnlyMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/core-only",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true
          }
        }
        """;

    private const string ApplicatorMetaSchemaUri = "https://example.com/m";

    // A meta-schema with the Core and Applicator vocabularies.
    private const string ApplicatorMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/m",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true
          }
        }
        """;

    private const string FormatAssertionMetaSchemaUri = "https://example.com/format-assertion";

    // A meta-schema with the Core and Format-Assertion vocabularies, under which format asserts.
    private const string FormatAssertionMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/format-assertion",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/format-assertion": true
          }
        }
        """;

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static EvaluationResult EvaluateVerbose(string schemaText, string instanceJson, bool assertFormat = false, string? metaSchemaUri = null, string? metaSchemaText = null)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = assertFormat });
        if (metaSchemaUri is not null && metaSchemaText is not null)
        {
            validator.AddSchema(new Uri(metaSchemaUri), metaSchemaText);
        }

        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, Parse(instanceJson), OutputFormat.Verbose);
    }

    private static void AssertVerbose(string schemaText, string instanceJson, string expectedTree, bool assertFormat = false, string? metaSchemaUri = null, string? metaSchemaText = null)
    {
        // Rendered first, so that an expected tree that is not JSON fails here and not after the evaluation.
        string expected = OutputFormatCaseTree.RenderExpected(expectedTree);

        EvaluationResult result = EvaluateVerbose(schemaText, instanceJson, assertFormat, metaSchemaUri, metaSchemaText);

        Assert.Equal(expected, OutputFormatCaseTree.RenderActual(result));
    }

    // Root schemas that are booleans or empty. A boolean schema node has no nested results.
    // When the root schema is the boolean false, Errors holds one unit, the one Basic gives.

    [Fact]
    public void A_root_schema_true_gives_a_valid_result_with_no_units()
    {
        AssertVerbose("true", "1", """{"valid":true}""");
    }

    [Fact]
    public void A_root_schema_false_gives_one_unit_at_the_schema_with_an_error()
    {
        AssertVerbose("false", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"","absoluteKeywordLocation":"https://example.com/s#","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void An_empty_root_schema_gives_a_valid_result_with_no_units()
    {
        AssertVerbose("{}", "1", """{"valid":true}""");
    }

    // Keywords with no node.

    [Theory]
    [InlineData("""{"$schema":"https://json-schema.org/draft/2020-12/schema","type":"integer"}""")]
    [InlineData("""{"$vocabulary":{"https://json-schema.org/draft/2020-12/vocab/core":true},"type":"integer"}""")]
    [InlineData("""{"$id":"https://example.com/s","type":"integer"}""")]
    [InlineData("""{"$anchor":"here","type":"integer"}""")]
    [InlineData("""{"$dynamicAnchor":"here","type":"integer"}""")]
    [InlineData("""{"$defs":{"never":false},"type":"integer"}""")]
    [InlineData("""{"definitions":{"never":false},"type":"integer"}""")]
    [InlineData("""{"$comment":"a comment","type":"integer"}""")]
    public void A_keyword_that_neither_asserts_applies_a_schema_nor_produces_an_annotation_has_no_node(string schemaText)
    {
        AssertVerbose(schemaText, "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/type","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Definitions_under_a_meta_schema_other_than_2020_12_is_an_unknown_keyword_with_a_node_and_an_annotation()
    {
        AssertVerbose("""{"$schema":"https://example.com/m","definitions":{"never":false}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/definitions","instanceLocation":"","annotation":{"never":false}}]}
            """, metaSchemaUri: ApplicatorMetaSchemaUri, metaSchemaText: ApplicatorMetaSchema);
    }

    [Fact]
    public void Then_and_else_without_if_have_no_node()
    {
        AssertVerbose("""{"then":false,"else":false}""", "1", """{"valid":true}""");
    }

    [Fact]
    public void Else_has_no_node_when_the_schema_of_if_passed()
    {
        AssertVerbose("""{"if":true,"then":true,"else":false}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/if","instanceLocation":""}]},
              {"valid":true,"keywordLocation":"/then","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/then","instanceLocation":""}]}]}
            """);
    }

    [Fact]
    public void Then_has_no_node_when_the_schema_of_if_failed()
    {
        AssertVerbose("""{"if":false,"then":false,"else":true}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":false,"keywordLocation":"/if","instanceLocation":"","error":"any text"}]},
              {"valid":true,"keywordLocation":"/else","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/else","instanceLocation":""}]}]}
            """);
    }

    [Fact]
    public void If_then_and_else_where_the_applicator_vocabulary_is_not_in_effect_are_unknown_keywords_with_annotations()
    {
        AssertVerbose("""{"$schema":"https://example.com/core-only","if":false,"then":true,"else":false}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotation":false},
              {"valid":true,"keywordLocation":"/then","instanceLocation":"","annotation":true},
              {"valid":true,"keywordLocation":"/else","instanceLocation":"","annotation":false}]}
            """, metaSchemaUri: CoreOnlyMetaSchemaUri, metaSchemaText: CoreOnlyMetaSchema);
    }

    // Core and applicator keywords.

    private const string ReferenceSchema = """{"$ref":"#/$defs/number","$defs":{"number":{"type":"integer"}}}""";

    [Fact]
    public void A_ref_that_fails_has_a_node_with_an_error_and_the_schema_it_names_under_it()
    {
        AssertVerbose(ReferenceSchema, "\"a\"", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/$ref","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/$defs/number","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/$ref/type","absoluteKeywordLocation":"https://example.com/s#/$defs/number/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void A_ref_that_passes_has_a_node_and_the_schema_it_names_under_it()
    {
        AssertVerbose(ReferenceSchema, "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/$ref","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/$defs/number","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/$ref/type","absoluteKeywordLocation":"https://example.com/s#/$defs/number/type","instanceLocation":""}]}]}]}
            """);
    }

    [Fact]
    public void A_ref_to_the_schema_false_has_the_false_schema_node_with_an_error_under_it()
    {
        AssertVerbose("""{"$ref":"#/$defs/never","$defs":{"never":false}}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/$ref","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/$defs/never","instanceLocation":"","error":"any text"}]}]}
            """);
    }

    [Fact]
    public void A_dynamic_ref_has_a_node_and_the_schema_it_resolves_to_under_it()
    {
        AssertVerbose("""{"$defs":{"number":{"$dynamicAnchor":"number","type":"integer"}},"$dynamicRef":"#number"}""", "\"a\"", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/$dynamicRef","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/$dynamicRef","absoluteKeywordLocation":"https://example.com/s#/$defs/number","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/$dynamicRef/type","absoluteKeywordLocation":"https://example.com/s#/$defs/number/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void All_of_has_a_node_for_every_subschema_and_fails_when_one_fails()
    {
        AssertVerbose("""{"allOf":[{"type":"integer"},{"minimum":2}]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/allOf","instanceLocation":"","error":"any text","errors":[
                {"valid":true,"keywordLocation":"/allOf/0","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/allOf/0/type","instanceLocation":""}]},
                {"valid":false,"keywordLocation":"/allOf/1","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/allOf/1/minimum","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Any_of_that_passes_has_a_node_for_every_subschema_also_after_the_first_that_passed()
    {
        AssertVerbose("""{"anyOf":[{"type":"integer"},{"minimum":0}]}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/anyOf","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/anyOf/0","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/anyOf/0/type","instanceLocation":""}]},
                {"valid":true,"keywordLocation":"/anyOf/1","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/anyOf/1/minimum","instanceLocation":""}]}]}]}
            """);
    }

    [Fact]
    public void Any_of_where_no_subschema_passes_fails_with_an_error()
    {
        AssertVerbose("""{"anyOf":[{"type":"string"},{"minimum":2}]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/anyOf","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/anyOf/0","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/anyOf/0/type","instanceLocation":"","error":"any text"}]},
                {"valid":false,"keywordLocation":"/anyOf/1","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/anyOf/1/minimum","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void One_of_where_exactly_one_subschema_passes_passes_and_holds_the_failed_branch_with_its_error()
    {
        AssertVerbose("""{"oneOf":[{"type":"integer"},{"type":"string"}]}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/oneOf","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/oneOf/0","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/oneOf/0/type","instanceLocation":""}]},
                {"valid":false,"keywordLocation":"/oneOf/1","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/oneOf/1/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void One_of_where_no_subschema_passes_fails_with_an_error()
    {
        AssertVerbose("""{"oneOf":[{"type":"integer"},{"type":"string"}]}""", "null", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/oneOf","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/oneOf/0","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/oneOf/0/type","instanceLocation":"","error":"any text"}]},
                {"valid":false,"keywordLocation":"/oneOf/1","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/oneOf/1/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Not_whose_schema_passes_fails_with_an_error_and_holds_the_passing_schema()
    {
        AssertVerbose("""{"not":{"type":"integer"}}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/not","instanceLocation":"","error":"any text","errors":[
                {"valid":true,"keywordLocation":"/not","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/not/type","instanceLocation":""}]}]}]}
            """);
    }

    [Fact]
    public void If_whose_schema_passes_is_valid_and_holds_that_schema()
    {
        AssertVerbose("""{"if":{"type":"integer"}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/if/type","instanceLocation":""}]}]}]}
            """);
    }

    [Fact]
    public void Then_is_evaluated_when_the_schema_of_if_passed_and_its_result_is_the_result_of_its_schema()
    {
        AssertVerbose("""{"if":{"type":"integer"},"then":{"minimum":2}}""", "1", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/if/type","instanceLocation":""}]}]},
              {"valid":false,"keywordLocation":"/then","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/then","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/then/minimum","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Then_is_not_evaluated_when_the_schema_of_if_failed_and_if_stays_valid()
    {
        AssertVerbose("""{"if":{"type":"integer"},"then":{"minimum":2}}""", "\"a\"", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":false,"keywordLocation":"/if","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/if/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void The_schema_node_under_then_has_the_location_of_its_own_schema_resource()
    {
        // The schema of then has its own $id, so its node is at that URI. The then node is at #/then.
        AssertVerbose("""{"if":true,"then":{"$id":"https://example.com/inner","type":"string"}}""", "1", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/if","instanceLocation":""}]},
              {"valid":false,"keywordLocation":"/then","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/then","absoluteKeywordLocation":"https://example.com/inner#","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/then/type","absoluteKeywordLocation":"https://example.com/inner#/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Else_is_evaluated_when_the_schema_of_if_failed_and_its_result_is_the_result_of_its_schema()
    {
        AssertVerbose("""{"if":{"type":"integer"},"else":{"type":"null"}}""", "\"a\"", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/if","instanceLocation":"","annotations":[
                {"valid":false,"keywordLocation":"/if","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/if/type","instanceLocation":"","error":"any text"}]}]},
              {"valid":false,"keywordLocation":"/else","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/else","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/else/type","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Dependent_schemas_holds_one_schema_for_each_member_whose_name_the_object_has()
    {
        AssertVerbose("""{"dependentSchemas":{"a":{"required":["b"]},"c":{"required":["d"]}}}""", """{"a":1}""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/dependentSchemas","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/dependentSchemas/a","instanceLocation":"","errors":[
                  {"valid":false,"keywordLocation":"/dependentSchemas/a/required","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Dependent_schemas_on_an_instance_that_is_not_an_object_is_valid_with_no_nested_results()
    {
        AssertVerbose("""{"dependentSchemas":{"a":false}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/dependentSchemas","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Prefix_items_holds_one_schema_for_each_item_with_a_schema_and_shows_the_largest_index_also_when_it_fails()
    {
        AssertVerbose("""{"prefixItems":[{"type":"integer"},{"type":"string"}]}""", "[1,2,3]", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/prefixItems","instanceLocation":"","error":"any text","annotation":1,"errors":[
                {"valid":true,"keywordLocation":"/prefixItems/0","instanceLocation":"/0","annotations":[
                  {"valid":true,"keywordLocation":"/prefixItems/0/type","instanceLocation":"/0"}]},
                {"valid":false,"keywordLocation":"/prefixItems/1","instanceLocation":"/1","errors":[
                  {"valid":false,"keywordLocation":"/prefixItems/1/type","instanceLocation":"/1","error":"any text"}]}]}]}
            """);
    }

    [Theory]
    [InlineData("\"a\"")]
    [InlineData("[]")]
    public void Prefix_items_that_applies_to_no_item_is_valid_with_no_annotation(string instanceJson)
    {
        AssertVerbose("""{"prefixItems":[false]}""", instanceJson, """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/prefixItems","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Items_holds_one_schema_for_each_item_after_prefix_items_and_shows_true_also_when_it_fails()
    {
        AssertVerbose("""{"prefixItems":[true],"items":{"type":"integer"}}""", """["a",1,"b"]""", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/prefixItems","instanceLocation":"","annotation":0,"annotations":[
                {"valid":true,"keywordLocation":"/prefixItems/0","instanceLocation":"/0"}]},
              {"valid":false,"keywordLocation":"/items","instanceLocation":"","error":"any text","annotation":true,"errors":[
                {"valid":true,"keywordLocation":"/items","instanceLocation":"/1","annotations":[
                  {"valid":true,"keywordLocation":"/items/type","instanceLocation":"/1"}]},
                {"valid":false,"keywordLocation":"/items","instanceLocation":"/2","errors":[
                  {"valid":false,"keywordLocation":"/items/type","instanceLocation":"/2","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Items_that_applies_to_no_item_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"prefixItems":[true],"items":false}""", """["a"]""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/prefixItems","instanceLocation":"","annotation":0,"annotations":[
                {"valid":true,"keywordLocation":"/prefixItems/0","instanceLocation":"/0"}]},
              {"valid":true,"keywordLocation":"/items","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Items_on_an_instance_that_is_not_an_array_is_valid_with_no_nested_results()
    {
        AssertVerbose("""{"items":false}""", "\"a\"", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/items","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Contains_holds_a_schema_for_every_item_and_shows_the_indexes_that_passed()
    {
        AssertVerbose("""{"contains":{"type":"integer"}}""", """["a",1,2]""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":"","annotation":[1,2],"annotations":[
                {"valid":false,"keywordLocation":"/contains","instanceLocation":"/0","errors":[
                  {"valid":false,"keywordLocation":"/contains/type","instanceLocation":"/0","error":"any text"}]},
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/1","annotations":[
                  {"valid":true,"keywordLocation":"/contains/type","instanceLocation":"/1"}]},
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/2","annotations":[
                  {"valid":true,"keywordLocation":"/contains/type","instanceLocation":"/2"}]}]}]}
            """);
    }

    [Fact]
    public void Contains_where_no_item_passes_fails_with_an_error_and_an_empty_annotation()
    {
        AssertVerbose("""{"contains":{"type":"integer"}}""", """["a"]""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/contains","instanceLocation":"","error":"any text","annotation":[],"errors":[
                {"valid":false,"keywordLocation":"/contains","instanceLocation":"/0","errors":[
                  {"valid":false,"keywordLocation":"/contains/type","instanceLocation":"/0","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Contains_where_no_item_passes_is_valid_when_min_contains_is_0()
    {
        AssertVerbose("""{"contains":{"type":"integer"},"minContains":0}""", """["a"]""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":"","annotation":[],"annotations":[
                {"valid":false,"keywordLocation":"/contains","instanceLocation":"/0","errors":[
                  {"valid":false,"keywordLocation":"/contains/type","instanceLocation":"/0","error":"any text"}]}]},
              {"valid":true,"keywordLocation":"/minContains","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Contains_on_an_instance_that_is_not_an_array_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"contains":false}""", "{}", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Min_contains_and_max_contains_have_nodes_of_their_own_that_check_the_count_of_contains()
    {
        AssertVerbose("""{"contains":{"type":"integer"},"minContains":2,"maxContains":3}""", """[1,"a"]""", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":"","annotation":[0],"annotations":[
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/0","annotations":[
                  {"valid":true,"keywordLocation":"/contains/type","instanceLocation":"/0"}]},
                {"valid":false,"keywordLocation":"/contains","instanceLocation":"/1","errors":[
                  {"valid":false,"keywordLocation":"/contains/type","instanceLocation":"/1","error":"any text"}]}]},
              {"valid":false,"keywordLocation":"/minContains","instanceLocation":"","error":"any text"},
              {"valid":true,"keywordLocation":"/maxContains","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Max_contains_fails_with_an_error_when_more_items_pass_contains_than_it_allows()
    {
        AssertVerbose("""{"contains":true,"maxContains":1}""", "[1,2]", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":"","annotation":[0,1],"annotations":[
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/0"},
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/1"}]},
              {"valid":false,"keywordLocation":"/maxContains","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Theory]
    [InlineData("""{"maxContains":0}""", "maxContains")]
    [InlineData("""{"minContains":2}""", "minContains")]
    public void Min_contains_and_max_contains_without_contains_have_a_valid_node(string schemaText, string keyword)
    {
        AssertVerbose(schemaText, "[1]", $$"""
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/{{keyword}}","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Properties_holds_one_schema_for_each_property_it_names_and_shows_the_names_also_when_it_fails()
    {
        AssertVerbose("""{"properties":{"a":{"type":"integer"},"b":true}}""", """{"a":"x","c":1}""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/properties","instanceLocation":"","error":"any text","annotation":["a"],"errors":[
                {"valid":false,"keywordLocation":"/properties/a","instanceLocation":"/a","errors":[
                  {"valid":false,"keywordLocation":"/properties/a/type","instanceLocation":"/a","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Pattern_properties_holds_one_schema_for_each_pair_of_a_property_and_a_pattern_that_matches_its_name()
    {
        AssertVerbose("""{"patternProperties":{"^a":{"type":"integer"},"b":true}}""", """{"ab":1,"c":2}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/patternProperties","instanceLocation":"","annotation":["ab"],"annotations":[
                {"valid":true,"keywordLocation":"/patternProperties/^a","absoluteKeywordLocation":"https://example.com/s#/patternProperties/%5Ea","instanceLocation":"/ab","annotations":[
                  {"valid":true,"keywordLocation":"/patternProperties/^a/type","absoluteKeywordLocation":"https://example.com/s#/patternProperties/%5Ea/type","instanceLocation":"/ab"}]},
                {"valid":true,"keywordLocation":"/patternProperties/b","instanceLocation":"/ab"}]}]}
            """);
    }

    [Fact]
    public void Pattern_properties_on_an_instance_that_is_not_an_object_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"patternProperties":{"a":false}}""", "[]", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/patternProperties","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Additional_properties_holds_one_schema_for_each_property_neither_properties_nor_pattern_properties_matches()
    {
        AssertVerbose(
            """{"properties":{"a":true},"patternProperties":{"^b":true},"additionalProperties":{"type":"integer"}}""",
            """{"a":"x","bc":"y","d":1,"e":"z"}""",
            """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/properties","instanceLocation":"","annotation":["a"],"annotations":[
                {"valid":true,"keywordLocation":"/properties/a","instanceLocation":"/a"}]},
              {"valid":true,"keywordLocation":"/patternProperties","instanceLocation":"","annotation":["bc"],"annotations":[
                {"valid":true,"keywordLocation":"/patternProperties/^b","absoluteKeywordLocation":"https://example.com/s#/patternProperties/%5Eb","instanceLocation":"/bc"}]},
              {"valid":false,"keywordLocation":"/additionalProperties","instanceLocation":"","error":"any text","annotation":["d","e"],"errors":[
                {"valid":true,"keywordLocation":"/additionalProperties","instanceLocation":"/d","annotations":[
                  {"valid":true,"keywordLocation":"/additionalProperties/type","instanceLocation":"/d"}]},
                {"valid":false,"keywordLocation":"/additionalProperties","instanceLocation":"/e","errors":[
                  {"valid":false,"keywordLocation":"/additionalProperties/type","instanceLocation":"/e","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Additional_properties_on_an_instance_that_is_not_an_object_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"additionalProperties":false}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/additionalProperties","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Property_names_holds_one_schema_for_each_name_at_the_place_of_the_property()
    {
        AssertVerbose("""{"propertyNames":{"maxLength":1}}""", """{"a":1,"bc":2}""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/propertyNames","instanceLocation":"","error":"any text","errors":[
                {"valid":true,"keywordLocation":"/propertyNames","instanceLocation":"/a","annotations":[
                  {"valid":true,"keywordLocation":"/propertyNames/maxLength","instanceLocation":"/a"}]},
                {"valid":false,"keywordLocation":"/propertyNames","instanceLocation":"/bc","errors":[
                  {"valid":false,"keywordLocation":"/propertyNames/maxLength","instanceLocation":"/bc","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void No_unit_under_property_names_has_an_annotation()
    {
        // The standard gives a property name no place of its own in the instance, so an annotation here would seem to be about the property's value.
        AssertVerbose("""{"propertyNames":{"title":"T"}}""", """{"a":1}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/propertyNames","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/propertyNames","instanceLocation":"/a","annotations":[
                  {"valid":true,"keywordLocation":"/propertyNames/title","instanceLocation":"/a"}]}]}]}
            """);
    }

    [Fact]
    public void Property_names_on_an_instance_that_is_not_an_object_is_valid_with_no_nested_results()
    {
        AssertVerbose("""{"propertyNames":false}""", "\"a\"", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/propertyNames","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Unevaluated_items_holds_one_schema_for_each_item_not_successfully_evaluated()
    {
        AssertVerbose("""{"prefixItems":[true],"unevaluatedItems":{"type":"integer"}}""", """["a",1,"b"]""", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/prefixItems","instanceLocation":"","annotation":0,"annotations":[
                {"valid":true,"keywordLocation":"/prefixItems/0","instanceLocation":"/0"}]},
              {"valid":false,"keywordLocation":"/unevaluatedItems","instanceLocation":"","error":"any text","annotation":true,"errors":[
                {"valid":true,"keywordLocation":"/unevaluatedItems","instanceLocation":"/1","annotations":[
                  {"valid":true,"keywordLocation":"/unevaluatedItems/type","instanceLocation":"/1"}]},
                {"valid":false,"keywordLocation":"/unevaluatedItems","instanceLocation":"/2","errors":[
                  {"valid":false,"keywordLocation":"/unevaluatedItems/type","instanceLocation":"/2","error":"any text"}]}]}]}
            """);
    }

    [Fact]
    public void Unevaluated_items_skips_the_items_that_passed_contains()
    {
        // contains marks every index whose subschema passed as evaluated.
        AssertVerbose("""{"contains":{"type":"integer"},"unevaluatedItems":false}""", """[1,"a"]""", """
            {"valid":false,"errors":[
              {"valid":true,"keywordLocation":"/contains","instanceLocation":"","annotation":[0],"annotations":[
                {"valid":true,"keywordLocation":"/contains","instanceLocation":"/0","annotations":[
                  {"valid":true,"keywordLocation":"/contains/type","instanceLocation":"/0"}]},
                {"valid":false,"keywordLocation":"/contains","instanceLocation":"/1","errors":[
                  {"valid":false,"keywordLocation":"/contains/type","instanceLocation":"/1","error":"any text"}]}]},
              {"valid":false,"keywordLocation":"/unevaluatedItems","instanceLocation":"","error":"any text","annotation":true,"errors":[
                {"valid":false,"keywordLocation":"/unevaluatedItems","instanceLocation":"/1","error":"any text"}]}]}
            """);
    }

    [Fact]
    public void Unevaluated_items_with_every_item_evaluated_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"prefixItems":[true],"unevaluatedItems":false}""", "[1]", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/prefixItems","instanceLocation":"","annotation":0,"annotations":[
                {"valid":true,"keywordLocation":"/prefixItems/0","instanceLocation":"/0"}]},
              {"valid":true,"keywordLocation":"/unevaluatedItems","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Unevaluated_items_on_an_instance_that_is_not_an_array_is_valid_with_no_nested_results()
    {
        AssertVerbose("""{"unevaluatedItems":false}""", "{}", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/unevaluatedItems","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Unevaluated_properties_holds_one_schema_for_each_property_not_successfully_evaluated_in_place()
    {
        AssertVerbose("""{"allOf":[{"properties":{"a":true}}],"unevaluatedProperties":{"type":"integer"}}""", """{"a":"x","b":1}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/allOf","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/allOf/0","instanceLocation":"","annotations":[
                  {"valid":true,"keywordLocation":"/allOf/0/properties","instanceLocation":"","annotation":["a"],"annotations":[
                    {"valid":true,"keywordLocation":"/allOf/0/properties/a","instanceLocation":"/a"}]}]}]},
              {"valid":true,"keywordLocation":"/unevaluatedProperties","instanceLocation":"","annotation":["b"],"annotations":[
                {"valid":true,"keywordLocation":"/unevaluatedProperties","instanceLocation":"/b","annotations":[
                  {"valid":true,"keywordLocation":"/unevaluatedProperties/type","instanceLocation":"/b"}]}]}]}
            """);
    }

    [Fact]
    public void Unevaluated_properties_on_an_instance_that_is_not_an_object_is_valid_with_no_nested_results_and_no_annotation()
    {
        AssertVerbose("""{"unevaluatedProperties":false}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/unevaluatedProperties","instanceLocation":""}]}
            """);
    }

    // Validation keywords. None has nested results or an annotation. Valid is the keyword's check, and true for an
    // instance of a type the keyword does not apply to. A failed node has an error.

    [Theory]
    [InlineData("""{"type":"integer"}""", "1", true)]
    [InlineData("""{"type":"integer"}""", "\"a\"", false)]
    [InlineData("""{"enum":[1,2]}""", "2", true)]
    [InlineData("""{"enum":[1,2]}""", "3", false)]
    [InlineData("""{"const":"a"}""", "\"a\"", true)]
    [InlineData("""{"const":"a"}""", "\"b\"", false)]
    [InlineData("""{"multipleOf":2}""", "4", true)]
    [InlineData("""{"multipleOf":2}""", "3", false)]
    [InlineData("""{"multipleOf":2}""", "\"a\"", true)]
    [InlineData("""{"maximum":2}""", "2", true)]
    [InlineData("""{"maximum":2}""", "3", false)]
    [InlineData("""{"maximum":2}""", "\"a\"", true)]
    [InlineData("""{"exclusiveMaximum":2}""", "1", true)]
    [InlineData("""{"exclusiveMaximum":2}""", "2", false)]
    [InlineData("""{"exclusiveMaximum":2}""", "\"a\"", true)]
    [InlineData("""{"minimum":2}""", "2", true)]
    [InlineData("""{"minimum":2}""", "1", false)]
    [InlineData("""{"minimum":2}""", "null", true)]
    [InlineData("""{"exclusiveMinimum":2}""", "3", true)]
    [InlineData("""{"exclusiveMinimum":2}""", "2", false)]
    [InlineData("""{"exclusiveMinimum":2}""", "[]", true)]
    [InlineData("""{"maxLength":2}""", "\"ab\"", true)]
    [InlineData("""{"maxLength":2}""", "\"abc\"", false)]
    [InlineData("""{"maxLength":2}""", "123", true)]
    [InlineData("""{"minLength":2}""", "\"ab\"", true)]
    [InlineData("""{"minLength":2}""", "\"a\"", false)]
    [InlineData("""{"minLength":2}""", "1", true)]
    [InlineData("""{"pattern":"^a"}""", "\"ab\"", true)]
    [InlineData("""{"pattern":"^a"}""", "\"b\"", false)]
    [InlineData("""{"pattern":"^a"}""", "1", true)]
    [InlineData("""{"maxItems":1}""", "[1]", true)]
    [InlineData("""{"maxItems":1}""", "[1,2]", false)]
    [InlineData("""{"maxItems":1}""", "\"ab\"", true)]
    [InlineData("""{"minItems":2}""", "[1,2]", true)]
    [InlineData("""{"minItems":2}""", "[1]", false)]
    [InlineData("""{"minItems":2}""", "{}", true)]
    [InlineData("""{"uniqueItems":true}""", "[1,2]", true)]
    [InlineData("""{"uniqueItems":true}""", "[1,1]", false)]
    [InlineData("""{"uniqueItems":true}""", "\"aa\"", true)]
    [InlineData("""{"uniqueItems":false}""", "[1,1]", true)]
    [InlineData("""{"maxProperties":1}""", """{"a":1}""", true)]
    [InlineData("""{"maxProperties":1}""", """{"a":1,"b":2}""", false)]
    [InlineData("""{"maxProperties":1}""", "[1,2]", true)]
    [InlineData("""{"minProperties":1}""", """{"a":1}""", true)]
    [InlineData("""{"minProperties":1}""", "{}", false)]
    [InlineData("""{"minProperties":1}""", "1", true)]
    [InlineData("""{"required":["a"]}""", """{"a":1}""", true)]
    [InlineData("""{"required":["a"]}""", "{}", false)]
    [InlineData("""{"required":["a"]}""", """["a"]""", true)]
    [InlineData("""{"dependentRequired":{"a":["b"]}}""", """{"a":1,"b":2}""", true)]
    [InlineData("""{"dependentRequired":{"a":["b"]}}""", """{"a":1}""", false)]
    [InlineData("""{"dependentRequired":{"a":["b"]}}""", """{"b":1}""", true)]
    [InlineData("""{"dependentRequired":{"a":["b"]}}""", "\"a\"", true)]
    public void A_validation_keyword_has_one_node_whose_valid_is_its_check(string schemaText, string instanceJson, bool valid)
    {
        string keyword = Parse(schemaText).EnumerateObject().Single().Name;
        string expectedTree = valid
            ? $$"""{"valid":true,"annotations":[{"valid":true,"keywordLocation":"/{{keyword}}","instanceLocation":""}]}"""
            : $$"""{"valid":false,"errors":[{"valid":false,"keywordLocation":"/{{keyword}}","instanceLocation":"","error":"any text"}]}""";

        AssertVerbose(schemaText, instanceJson, expectedTree);
    }

    // Format, content and meta-data keywords, and unknown keywords. Each has a node with no nested results. The content
    // keywords produce an annotation only for a string, and the others always do.

    [Theory]
    [InlineData("""{"format":"email"}""", "\"wrong\"", false, "\"email\"")]
    [InlineData("""{"format":"email"}""", "1", false, "\"email\"")]
    [InlineData("""{"format":"email"}""", "\"someone@example.com\"", true, "\"email\"")]
    [InlineData("""{"format":"email"}""", "1", true, "\"email\"")]
    [InlineData("""{"format":"not-a-format-anyone-defines"}""", "\"x\"", true, "\"not-a-format-anyone-defines\"")]
    [InlineData("""{"contentEncoding":"base64"}""", "\"not base64!\"", false, "\"base64\"")]
    [InlineData("""{"contentEncoding":"base64"}""", "1", false, null)]
    [InlineData("""{"contentMediaType":"application/json"}""", "\"{\"", false, "\"application/json\"")]
    [InlineData("""{"contentMediaType":"application/json"}""", "[]", false, null)]
    [InlineData("""{"contentSchema":{"type":"integer"}}""", "\"x\"", false, null)]
    [InlineData("""{"title":"T"}""", "1", false, "\"T\"")]
    [InlineData("""{"title":"T"}""", "[]", false, "\"T\"")]
    [InlineData("""{"description":"D"}""", "{}", false, "\"D\"")]
    [InlineData("""{"default":{"a":[1,null]}}""", "\"x\"", false, """{"a":[1,null]}""")]
    [InlineData("""{"deprecated":true}""", "1", false, "true")]
    [InlineData("""{"readOnly":true}""", "1", false, "true")]
    [InlineData("""{"writeOnly":false}""", "1", false, "false")]
    [InlineData("""{"examples":["a",1]}""", "null", false, """["a",1]""")]
    [InlineData("""{"x-unknown":{"b":[1]}}""", "1", false, """{"b":[1]}""")]
    [InlineData("""{"additionalItems":false}""", "[1,2]", false, "false")]
    public void A_keyword_that_never_fails_here_has_one_valid_node_with_the_expected_annotation(string schemaText, string instanceJson, bool assertFormat, string? annotation)
    {
        string keyword = Parse(schemaText).EnumerateObject().Single().Name;
        string annotationMember = annotation is null ? string.Empty : $$""","annotation":{{annotation}}""";
        string expectedTree = $$"""{"valid":true,"annotations":[{"valid":true,"keywordLocation":"/{{keyword}}","instanceLocation":""{{annotationMember}}}]}""";

        AssertVerbose(schemaText, instanceJson, expectedTree, assertFormat);
    }

    [Fact]
    public void Format_that_does_not_match_under_the_format_assertion_vocabulary_fails_and_shows_its_annotation()
    {
        AssertVerbose("""{"$schema":"https://example.com/format-assertion","format":"email"}""", "\"wrong\"", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/format","instanceLocation":"","error":"any text","annotation":"email"}]}
            """, metaSchemaUri: FormatAssertionMetaSchemaUri, metaSchemaText: FormatAssertionMetaSchema);
    }

    [Fact]
    public void An_unknown_format_under_the_format_assertion_vocabulary_fails_and_shows_its_annotation()
    {
        AssertVerbose("""{"$schema":"https://example.com/format-assertion","format":"not-a-format-anyone-defines"}""", "\"x\"", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/format","instanceLocation":"","error":"any text","annotation":"not-a-format-anyone-defines"}]}
            """, metaSchemaUri: FormatAssertionMetaSchemaUri, metaSchemaText: FormatAssertionMetaSchema);
    }

    [Fact]
    public void Content_schema_with_content_media_type_shows_its_schema_as_an_annotation_and_is_never_applied()
    {
        AssertVerbose("""{"contentMediaType":"application/json","contentSchema":{"type":"integer"}}""", "\"x\"", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/contentMediaType","instanceLocation":"","annotation":"application/json"},
              {"valid":true,"keywordLocation":"/contentSchema","instanceLocation":"","annotation":{"type":"integer"}}]}
            """);
    }

    [Fact]
    public void Content_keywords_on_an_instance_that_is_not_a_string_have_valid_nodes_with_no_annotation()
    {
        AssertVerbose("""{"contentEncoding":"base64","contentMediaType":"application/json","contentSchema":{"type":"integer"}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/contentEncoding","instanceLocation":""},
              {"valid":true,"keywordLocation":"/contentMediaType","instanceLocation":""},
              {"valid":true,"keywordLocation":"/contentSchema","instanceLocation":""}]}
            """);
    }

    [Fact]
    public void Comment_produces_no_annotation_and_no_node()
    {
        // Section 8.3 of the Core standard: $comment MUST NOT be collected as an annotation. It has no node either.
        AssertVerbose("""{"$comment":"a comment","title":"T"}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/title","instanceLocation":"","annotation":"T"}]}
            """);
    }

    [Fact]
    public void A_keyword_under_a_failed_schema_object_still_shows_the_annotation_it_produced()
    {
        // Section 12.4.4 of the Core standard: Verbose also shows the annotations of failed validations.
        AssertVerbose("""{"allOf":[{"title":"T","minimum":5}]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/allOf","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/allOf/0","instanceLocation":"","errors":[
                  {"valid":true,"keywordLocation":"/allOf/0/title","instanceLocation":"","annotation":"T"},
                  {"valid":false,"keywordLocation":"/allOf/0/minimum","instanceLocation":"","error":"any text"}]}]}]}
            """);
    }
}
