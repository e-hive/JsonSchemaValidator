using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The Detailed output format. Section 12.4.3 of the JSON Schema Core standard says that every applicator keyword
/// requires a node, that a node with no children is removed, and that a node with a single child is replaced by the
/// child. It leaves open which results the tree holds. The library builds it from the Verbose tree of the same
/// evaluation: it first chooses the units whose Valid is that of the result, and then condenses the tree. A unit with an
/// annotation and one nested result is not replaced, so that the annotation is not lost.
/// <para>
/// Each expected tree is worked out by hand from the Verbose tree. It is written as the standard's JSON, with the
/// conventions of <see cref="VerboseKeywordTests"/>. Every test also checks what these rules give for every unit: in a
/// result whose Valid is false every unit is failed, has no annotation, and has an error when it has no nested results;
/// in a result whose Valid is true every unit passed and a unit with no nested results has an annotation.
/// </para>
/// </summary>
public class DetailedFormatTests
{
    private static readonly Uri SchemaUri = new(OutputFormatCaseTree.CaseSchemaUri);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static void AssertDetailed(string schemaText, string instanceJson, string expectedTree)
    {
        // Rendered first, so that an expected tree that is not JSON fails here and not after the evaluation.
        string expected = OutputFormatCaseTree.RenderExpected(expectedTree);
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012 });
        validator.AddSchema(SchemaUri, schemaText);

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson), OutputFormat.Detailed);

        Assert.Equal(expected, OutputFormatCaseTree.RenderActual(result));
        AssertWhatFollows(result);
    }

    private static void AssertWhatFollows(EvaluationResult result)
    {
        Assert.Equal(OutputFormat.Detailed, result.OutputFormat);
        foreach (OutputUnit unit in OutputFormatCaseTree.AllUnits(result))
        {
            bool hasNestedResults = unit.Errors.Count + unit.Annotations.Count > 0;
            Assert.Equal(result.Valid, unit.Valid);
            if (!result.Valid)
            {
                Assert.Null(unit.Annotation);
                if (!hasNestedResults)
                {
                    Assert.False(string.IsNullOrEmpty(unit.Error));
                }
            }
            else if (!hasNestedResults)
            {
                Assert.NotNull(unit.Annotation);
            }
        }
    }

    // When Valid is false, only failed units are chosen, except under not, contains, and a oneOf with two or more
    // passing nested results. No chosen unit keeps its annotation.

    [Fact]
    public void A_contains_where_no_item_passes_is_a_leaf_with_its_error_and_without_its_items()
    {
        AssertDetailed("""{"contains":{"type":"integer"}}""", """["a","b"]""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/contains","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void A_one_of_with_two_passing_branches_is_a_leaf_also_when_another_branch_failed()
    {
        AssertDetailed("""{"oneOf":[true,true,false]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/oneOf","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void A_one_of_with_no_passing_branch_keeps_its_failed_branches()
    {
        AssertDetailed("""{"oneOf":[{"type":"string"},{"type":"null"}]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/oneOf","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/oneOf/0/type","instanceLocation":"","error":"any text"},
                {"valid":false,"keywordLocation":"/oneOf/1/type","instanceLocation":"","error":"any text"}]}]}
            """);
    }

    [Fact]
    public void A_not_that_fails_is_a_leaf_with_its_error()
    {
        AssertDetailed("""{"not":{"type":"integer"}}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/not","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void An_any_of_with_no_passing_branch_keeps_both_failed_branches_condensed_to_their_failed_keywords()
    {
        AssertDetailed("""{"anyOf":[{"type":"string"},{"minimum":2}]}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/anyOf","instanceLocation":"","error":"any text","errors":[
                {"valid":false,"keywordLocation":"/anyOf/0/type","instanceLocation":"","error":"any text"},
                {"valid":false,"keywordLocation":"/anyOf/1/minimum","instanceLocation":"","error":"any text"}]}]}
            """);
    }

    [Fact]
    public void A_failed_keyword_loses_its_annotation_and_with_one_failed_nested_result_is_replaced_by_it()
    {
        // In Verbose, items has the annotation true, an error, and one failed schema node at /0.
        // The annotation is removed because the result failed, so items is replaced by its one nested result, and its own
        // error is lost.
        AssertDetailed("""{"items":{"type":"integer"}}""", """["a"]""", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/items/type","instanceLocation":"/0","error":"any text"}]}
            """);
    }

    [Fact]
    public void Passing_keywords_and_annotations_of_a_failed_schema_are_not_chosen()
    {
        AssertDetailed("""{"type":"array","minItems":2,"title":"T","properties":{"a":true}}""", "[1]", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/minItems","instanceLocation":"","error":"any text"}]}
            """);
    }

    // When Valid is true, only passing units are chosen. Units under propertyNames have no annotation.

    [Fact]
    public void Only_the_passing_branch_of_an_any_of_is_chosen_and_its_annotation_kept()
    {
        AssertDetailed("""{"anyOf":[{"type":"string","title":"A"},{"title":"B"}]}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/anyOf/1/title","instanceLocation":"","annotation":"B"}]}
            """);
    }

    [Fact]
    public void Property_names_gives_no_annotation_so_its_subtree_is_removed()
    {
        AssertDetailed("""{"propertyNames":{"title":"T"},"title":"R"}""", """{"a":1}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/title","instanceLocation":"","annotation":"R"}]}
            """);
    }

    [Fact]
    public void The_annotations_of_the_schemas_of_if_and_then_that_passed_are_kept()
    {
        AssertDetailed("""{"if":{"title":"I"},"then":{"title":"T"}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/if/title","instanceLocation":"","annotation":"I"},
              {"valid":true,"keywordLocation":"/then/title","instanceLocation":"","annotation":"T"}]}
            """);
    }

    // Every applicator keyword has a node in the tree before condensing. A node with two chosen nested results stays.

    [Fact]
    public void An_all_of_with_two_chosen_nested_results_stays_as_a_node()
    {
        AssertDetailed("""{"allOf":[{"title":"A"},{"title":"B"}]}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/allOf","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/allOf/0/title","instanceLocation":"","annotation":"A"},
                {"valid":true,"keywordLocation":"/allOf/1/title","instanceLocation":"","annotation":"B"}]}]}
            """);
    }

    // A chosen unit with no chosen nested results, no error and no annotation is removed. One with an error or an
    // annotation stays.

    [Fact]
    public void A_passing_keyword_with_no_annotation_is_removed_and_one_with_an_annotation_stays()
    {
        AssertDetailed("""{"type":"integer","minimum":0,"title":"T"}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/title","instanceLocation":"","annotation":"T"}]}
            """);
    }

    [Fact]
    public void A_keyword_whose_nested_results_are_all_removed_stays_as_a_leaf_when_it_has_an_annotation()
    {
        AssertDetailed("""{"properties":{"a":{}}}""", """{"a":1}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/properties","instanceLocation":"","annotation":["a"]}]}
            """);
    }

    [Fact]
    public void A_failed_keyword_with_no_nested_results_stays_with_its_error()
    {
        AssertDetailed("""{"minItems":3,"type":"array"}""", "[1]", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/minItems","instanceLocation":"","error":"any text"}]}
            """);
    }

    // A chosen unit with exactly one chosen nested result is replaced by it, unless the unit has an annotation.

    [Fact]
    public void One_replacement_can_lead_to_another_above_it()
    {
        AssertDetailed("""{"allOf":[{"title":"A"}]}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/allOf/0/title","instanceLocation":"","annotation":"A"}]}
            """);
    }

    [Fact]
    public void A_keyword_with_an_annotation_and_one_chosen_nested_result_is_not_replaced()
    {
        AssertDetailed("""{"properties":{"a":{"title":"A"}}}""", """{"a":1}""", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/properties","instanceLocation":"","annotation":["a"],"annotations":[
                {"valid":true,"keywordLocation":"/properties/a/title","instanceLocation":"/a","annotation":"A"}]}]}
            """);
    }

    [Fact]
    public void A_failed_ref_and_the_schema_it_names_are_replaced_by_the_one_failed_keyword_under_them()
    {
        AssertDetailed("""{"$ref":"#/$defs/number","$defs":{"number":{"type":"integer"}}}""", "\"a\"", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/$ref/type","absoluteKeywordLocation":"https://example.com/s#/$defs/number/type","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void A_ref_is_replaced_by_the_schema_it_names_when_that_schema_keeps_two_nested_results()
    {
        AssertDetailed("""{"$ref":"#/$defs/point","$defs":{"point":{"title":"P","description":"D"}}}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/$defs/point","instanceLocation":"","annotations":[
                {"valid":true,"keywordLocation":"/$ref/title","absoluteKeywordLocation":"https://example.com/s#/$defs/point/title","instanceLocation":"","annotation":"P"},
                {"valid":true,"keywordLocation":"/$ref/description","absoluteKeywordLocation":"https://example.com/s#/$defs/point/description","instanceLocation":"","annotation":"D"}]}]}
            """);
    }

    // The root, which is EvaluationResult, is never removed or replaced. Section 12.4 of the Core standard requires it.

    [Fact]
    public void The_root_with_one_failed_keyword_is_not_replaced_by_it()
    {
        AssertDetailed("""{"minimum":5}""", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"/minimum","instanceLocation":"","error":"any text"}]}
            """);
    }

    [Fact]
    public void The_root_with_one_annotation_is_not_replaced_by_it()
    {
        AssertDetailed("""{"title":"T"}""", "1", """
            {"valid":true,"annotations":[
              {"valid":true,"keywordLocation":"/title","instanceLocation":"","annotation":"T"}]}
            """);
    }

    [Theory]
    [InlineData("""{"type":"integer"}""")]
    [InlineData("true")]
    [InlineData("{}")]
    public void The_root_with_no_chosen_nested_results_stays_valid_with_no_units(string schemaText)
    {
        AssertDetailed(schemaText, "1", """{"valid":true}""");
    }

    [Fact]
    public void A_root_schema_false_gives_one_unit_the_one_basic_gives()
    {
        AssertDetailed("false", "1", """
            {"valid":false,"errors":[
              {"valid":false,"keywordLocation":"","absoluteKeywordLocation":"https://example.com/s#","instanceLocation":"","error":"any text"}]}
            """);
    }
}
