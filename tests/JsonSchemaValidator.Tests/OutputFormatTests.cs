using System.Globalization;
using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The output formats Flag, Basic, Detailed and Verbose of section 12.4 of the JSON Schema Core standard for 2020-12, and the
/// annotations: expected trees of small schemas, the rules of each format, and arguments that are refused. The order of units
/// in a list is not promised, so every comparison sorts them. No test depends on the
/// wording of a message: a comparison of trees checks only that a unit has one.
/// </summary>
public class OutputFormatTests
{
    private static readonly Uri SchemaUri = new("https://example.com/s");

    private const string MetaSchemaWithCoreAndApplicator = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/m",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true
          }
        }
        """;

    private const string MetaSchemaWithCoreOnly = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/core-only",
          "$vocabulary": { "https://json-schema.org/draft/2020-12/vocab/core": true }
        }
        """;

    private const string PolygonSchemaText = """
        {
          "$id": "https://example.com/polygon",
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$defs": {
            "point": {
              "type": "object",
              "properties": { "x": { "type": "number" }, "y": { "type": "number" } },
              "additionalProperties": false,
              "required": [ "x", "y" ]
            }
          },
          "type": "array",
          "items": { "$ref": "#/$defs/point" },
          "minItems": 3
        }
        """;

    private const string PolygonInstance = """[ { "x": 2.5, "y": 1.3 }, { "x": 1, "z": 6.7 } ]""";

    private static readonly Uri PolygonUri = new("https://example.com/polygon");

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(string schemaText, bool assertFormat = false, Dialect dialect = Dialect.Draft202012)
    {
        Validator validator = new(new ValidatorOptions { AssertFormat = assertFormat, DefaultDialect = dialect });
        validator.AddSchema(new Uri("https://example.com/m"), MetaSchemaWithCoreAndApplicator);
        validator.AddSchema(new Uri("https://example.com/core-only"), MetaSchemaWithCoreOnly);
        validator.AddSchema(SchemaUri, schemaText);
        return validator;
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson, OutputFormat outputFormat, bool assertFormat = false)
    {
        return NewValidator(schemaText, assertFormat).Evaluate(SchemaUri, Parse(instanceJson), outputFormat);
    }

    // Expected trees of small schemas, written as the standard's JSON. Each unit's error is only checked to be there.

    public static TheoryData<string, string, bool, OutputFormat, string> CaseTrees => new()
    {
        {
            """{"contains":{"type":"number"}}""", "[]", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/contains","absoluteKeywordLocation":"https://example.com/s#/contains","instanceLocation":"","error":"No item is valid against the schema in contains.","annotation":[]}]}"""
        },
        {
            """{"contains":{"type":"number"}}""", "[]", false, OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/contains","absoluteKeywordLocation":"https://example.com/s#/contains","instanceLocation":"","error":"No item is valid against the schema in contains."}]}"""
        },
        {
            """{"format":"email"}""", "\"wrong\"", true, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/format","absoluteKeywordLocation":"https://example.com/s#/format","instanceLocation":"","error":"x","annotation":"email"}]}"""
        },
        {
            """{"items":{"title":"Number"}}""", "[1]", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/s#/items","instanceLocation":"","annotation":true,"annotations":[{"valid":true,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/s#/items","instanceLocation":"/0","annotations":[{"valid":true,"keywordLocation":"/items/title","absoluteKeywordLocation":"https://example.com/s#/items/title","instanceLocation":"/0","annotation":"Number"}]}]}]}"""
        },
        {
            """{"items":{"title":"Number"}}""", "[1]", false, OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/s#/items","instanceLocation":"","annotation":true,"annotations":[{"valid":true,"keywordLocation":"/items/title","absoluteKeywordLocation":"https://example.com/s#/items/title","instanceLocation":"/0","annotation":"Number"}]}]}"""
        },
        {
            """{"anyOf":[{"type":"integer"},{"type":"string"}]}""", "\"hello\"", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/anyOf","absoluteKeywordLocation":"https://example.com/s#/anyOf","instanceLocation":"","annotations":[{"valid":false,"keywordLocation":"/anyOf/0","absoluteKeywordLocation":"https://example.com/s#/anyOf/0","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/anyOf/0/type","absoluteKeywordLocation":"https://example.com/s#/anyOf/0/type","instanceLocation":"","error":"x"}]},{"valid":true,"keywordLocation":"/anyOf/1","absoluteKeywordLocation":"https://example.com/s#/anyOf/1","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/anyOf/1/type","absoluteKeywordLocation":"https://example.com/s#/anyOf/1/type","instanceLocation":""}]}]}]}"""
        },
        {
            """{"anyOf":[{"type":"integer"},{"type":"string"}]}""", "\"hello\"", false, OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":""}"""
        },
        {
            """{"if":false,"else":true}""", "1", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/if","absoluteKeywordLocation":"https://example.com/s#/if","instanceLocation":"","annotations":[{"valid":false,"keywordLocation":"/if","absoluteKeywordLocation":"https://example.com/s#/if","instanceLocation":"","error":"x"}]},{"valid":true,"keywordLocation":"/else","absoluteKeywordLocation":"https://example.com/s#/else","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/else","absoluteKeywordLocation":"https://example.com/s#/else","instanceLocation":""}]}]}"""
        },
        {
            """{"minContains":2}""", "[]", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/minContains","absoluteKeywordLocation":"https://example.com/s#/minContains","instanceLocation":""}]}"""
        },
        {
            """{"uniqueItems":false}""", "[1,1]", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/uniqueItems","absoluteKeywordLocation":"https://example.com/s#/uniqueItems","instanceLocation":""}]}"""
        },
        {
            """{"propertyNames":true}""", """{"a":1}""", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/propertyNames","absoluteKeywordLocation":"https://example.com/s#/propertyNames","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/propertyNames","absoluteKeywordLocation":"https://example.com/s#/propertyNames","instanceLocation":"/a"}]}]}"""
        },
        {
            """{"properties":{"a":true}}""", "42", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":""}]}"""
        },
        {
            """{"not":{"type":"string"}}""", "1", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/not","absoluteKeywordLocation":"https://example.com/s#/not","instanceLocation":"","annotations":[{"valid":false,"keywordLocation":"/not","absoluteKeywordLocation":"https://example.com/s#/not","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/not/type","absoluteKeywordLocation":"https://example.com/s#/not/type","instanceLocation":"","error":"x"}]}]}]}"""
        },
        {
            """{"oneOf":[true,true]}""", "1", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/oneOf","absoluteKeywordLocation":"https://example.com/s#/oneOf","instanceLocation":"","error":"x","errors":[{"valid":true,"keywordLocation":"/oneOf/0","absoluteKeywordLocation":"https://example.com/s#/oneOf/0","instanceLocation":""},{"valid":true,"keywordLocation":"/oneOf/1","absoluteKeywordLocation":"https://example.com/s#/oneOf/1","instanceLocation":""}]}]}"""
        },
        {
            """{"oneOf":[true,true]}""", "1", false, OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/oneOf","absoluteKeywordLocation":"https://example.com/s#/oneOf","instanceLocation":"","error":"x"}]}"""
        },
        {
            """{"type":"object","required":["a"],"title":"T"}""", "{}", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":true,"keywordLocation":"/type","absoluteKeywordLocation":"https://example.com/s#/type","instanceLocation":""},{"valid":false,"keywordLocation":"/required","absoluteKeywordLocation":"https://example.com/s#/required","instanceLocation":"","error":"x"},{"valid":true,"keywordLocation":"/title","absoluteKeywordLocation":"https://example.com/s#/title","instanceLocation":"","annotation":"T"}]}"""
        },
        {
            """{"properties":{"a":true,"b":{"type":"string"}},"unevaluatedProperties":false}""", """{"a":1,"b":1}""", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x","annotation":["a","b"],"errors":[{"valid":true,"keywordLocation":"/properties/a","absoluteKeywordLocation":"https://example.com/s#/properties/a","instanceLocation":"/a"},{"valid":false,"keywordLocation":"/properties/b","absoluteKeywordLocation":"https://example.com/s#/properties/b","instanceLocation":"/b","errors":[{"valid":false,"keywordLocation":"/properties/b/type","absoluteKeywordLocation":"https://example.com/s#/properties/b/type","instanceLocation":"/b","error":"x"}]}]},{"valid":false,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"","error":"x","annotation":["b"],"errors":[{"valid":false,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"/b","error":"x"}]}]}"""
        },
        {
            """{"properties":{"a":true,"b":{"type":"string"}},"unevaluatedProperties":false}""", """{"a":1,"b":1}""", false, OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties/b/type","absoluteKeywordLocation":"https://example.com/s#/properties/b/type","instanceLocation":"/b","error":"x"},{"valid":false,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"/b","error":"x"}]}"""
        },
        {
            """{"properties":{"x":true},"required":["y"],"unevaluatedProperties":false}""", """{"x":0}""", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":true,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","annotation":["x"],"annotations":[{"valid":true,"keywordLocation":"/properties/x","absoluteKeywordLocation":"https://example.com/s#/properties/x","instanceLocation":"/x"}]},{"valid":false,"keywordLocation":"/required","absoluteKeywordLocation":"https://example.com/s#/required","instanceLocation":"","error":"x"},{"valid":true,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"","annotation":[]}]}"""
        },
        {
            """{"patternProperties":{"^a":true,"a$":false},"unevaluatedProperties":false}""", """{"a":1}""", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/patternProperties","absoluteKeywordLocation":"https://example.com/s#/patternProperties","instanceLocation":"","error":"x","annotation":["a"],"errors":[{"valid":true,"keywordLocation":"/patternProperties/^a","absoluteKeywordLocation":"https://example.com/s#/patternProperties/%5Ea","instanceLocation":"/a"},{"valid":false,"keywordLocation":"/patternProperties/a$","absoluteKeywordLocation":"https://example.com/s#/patternProperties/a$","instanceLocation":"/a","error":"x"}]},{"valid":false,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"","error":"x","annotation":["a"],"errors":[{"valid":false,"keywordLocation":"/unevaluatedProperties","absoluteKeywordLocation":"https://example.com/s#/unevaluatedProperties","instanceLocation":"/a","error":"x"}]}]}"""
        },
        {
            """{"properties":{"a":true},"patternProperties":{"^a":true,"a$":false},"unevaluatedProperties":false}""", """{"a":1}""", false, OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/patternProperties/a$","absoluteKeywordLocation":"https://example.com/s#/patternProperties/a$","instanceLocation":"/a","error":"x"}]}"""
        },
        {
            """{"$schema":"https://example.com/m","contains":false,"minContains":0}""", "[]", false, OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/contains","absoluteKeywordLocation":"https://example.com/s#/contains","instanceLocation":"","error":"x","annotation":[]},{"valid":true,"keywordLocation":"/minContains","absoluteKeywordLocation":"https://example.com/s#/minContains","instanceLocation":"","annotation":0}]}"""
        },
        {
            """{"$schema":"https://example.com/core-only","then":false}""", "1", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/then","absoluteKeywordLocation":"https://example.com/s#/then","instanceLocation":"","annotation":false}]}"""
        },
        {
            """{"$ref":"#/x","x":{"examples":7}}""", "1", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/$ref","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/$ref","absoluteKeywordLocation":"https://example.com/s#/x","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/$ref/examples","absoluteKeywordLocation":"https://example.com/s#/x/examples","instanceLocation":"","annotation":7}]}]},{"valid":true,"keywordLocation":"/x","absoluteKeywordLocation":"https://example.com/s#/x","instanceLocation":"","annotation":{"examples":7}}]}"""
        },
        {
            """{"$ref":"#/x","x":{"examples":7}}""", "1", false, OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/$ref/examples","absoluteKeywordLocation":"https://example.com/s#/x/examples","instanceLocation":"","annotation":7},{"valid":true,"keywordLocation":"/x","absoluteKeywordLocation":"https://example.com/s#/x","instanceLocation":"","annotation":{"examples":7}}]}"""
        },
        {
            """{"definitions":{"x":false}}""", "0", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":""}"""
        },
        {
            """{"$schema":"https://example.com/m","definitions":{"x":false}}""", "0", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/definitions","absoluteKeywordLocation":"https://example.com/s#/definitions","instanceLocation":"","annotation":{"x":false}}]}"""
        },
        {
            """{"type":"string","type":"integer","examples":[1],"examples":[2]}""", "1", false, OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/type","absoluteKeywordLocation":"https://example.com/s#/type","instanceLocation":""},{"valid":true,"keywordLocation":"/examples","absoluteKeywordLocation":"https://example.com/s#/examples","instanceLocation":"","annotation":[2]}]}"""
        },
        {
            """{"additionalProperties":true}""", """{"\uD800":1,"\uFFFD":2}""", false, OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/additionalProperties","absoluteKeywordLocation":"https://example.com/s#/additionalProperties","instanceLocation":"","annotation":["\uD800","\uFFFD"]}]}"""
        },
    };

    [Theory]
    [MemberData(nameof(CaseTrees))]
    public void A_small_schema_gives_the_expected_tree(string schemaText, string instanceJson, bool assertFormat, OutputFormat outputFormat, string expected)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson, outputFormat, assertFormat);

        AssertSameOutput(expected, result);
        AssertFormatsAgree(NewValidator(schemaText, assertFormat), SchemaUri, Parse(instanceJson));
    }

    // The polygon of section 12.4 of the Core standard, in the four formats.

    [Fact]
    public void The_polygon_gives_the_expected_output_in_every_format()
    {
        Validator validator = new();
        validator.AddSchema(PolygonUri, PolygonSchemaText);
        JsonElement instance = Parse(PolygonInstance);

        EvaluationResult flag = validator.Evaluate(PolygonUri, instance, OutputFormat.Flag);
        Assert.False(flag.Valid);
        Assert.Empty(flag.Errors);
        Assert.Empty(flag.Annotations);
        Assert.Equal(OutputFormat.Flag, flag.OutputFormat);

        const string basic = """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/polygon#/items","instanceLocation":"","error":"x"},{"valid":false,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/items/$ref","instanceLocation":"/1","error":"x"},{"valid":false,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/1/z","error":"x"},{"valid":false,"keywordLocation":"/items/$ref/required","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/required","instanceLocation":"/1","error":"x"},{"valid":false,"keywordLocation":"/minItems","absoluteKeywordLocation":"https://example.com/polygon#/minItems","instanceLocation":"","error":"x"}]}""";
        AssertSameOutput(basic, validator.Evaluate(PolygonUri, instance));
        AssertSameOutput(basic, validator.Evaluate(PolygonUri, instance, OutputFormat.Basic));

        AssertSameOutput(
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/1","errors":[{"valid":false,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/1/z","error":"x"},{"valid":false,"keywordLocation":"/items/$ref/required","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/required","instanceLocation":"/1","error":"x"}]},{"valid":false,"keywordLocation":"/minItems","absoluteKeywordLocation":"https://example.com/polygon#/minItems","instanceLocation":"","error":"x"}]}""",
            validator.Evaluate(PolygonUri, instance, OutputFormat.Detailed));

        AssertSameOutput(
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":true,"keywordLocation":"/type","absoluteKeywordLocation":"https://example.com/polygon#/type","instanceLocation":""},{"valid":false,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/polygon#/items","instanceLocation":"","error":"x","annotation":true,"errors":[{"valid":true,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/polygon#/items","instanceLocation":"/0","annotations":[{"valid":true,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/items/$ref","instanceLocation":"/0","annotations":[{"valid":true,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/0","annotations":[{"valid":true,"keywordLocation":"/items/$ref/type","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/type","instanceLocation":"/0"},{"valid":true,"keywordLocation":"/items/$ref/properties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties","instanceLocation":"/0","annotation":["x","y"],"annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties/x","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/x","instanceLocation":"/0/x","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties/x/type","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/x/type","instanceLocation":"/0/x"}]},{"valid":true,"keywordLocation":"/items/$ref/properties/y","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/y","instanceLocation":"/0/y","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties/y/type","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/y/type","instanceLocation":"/0/y"}]}]},{"valid":true,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/0","annotation":[]},{"valid":true,"keywordLocation":"/items/$ref/required","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/required","instanceLocation":"/0"}]}]}]},{"valid":false,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/polygon#/items","instanceLocation":"/1","errors":[{"valid":false,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/items/$ref","instanceLocation":"/1","error":"x","errors":[{"valid":false,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/1","errors":[{"valid":true,"keywordLocation":"/items/$ref/type","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/type","instanceLocation":"/1"},{"valid":true,"keywordLocation":"/items/$ref/properties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties","instanceLocation":"/1","annotation":["x"],"annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties/x","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/x","instanceLocation":"/1/x","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties/x/type","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties/x/type","instanceLocation":"/1/x"}]}]},{"valid":false,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/1","error":"x","annotation":["z"],"errors":[{"valid":false,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/1/z","error":"x"}]},{"valid":false,"keywordLocation":"/items/$ref/required","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/required","instanceLocation":"/1","error":"x"}]}]}]}]},{"valid":false,"keywordLocation":"/minItems","absoluteKeywordLocation":"https://example.com/polygon#/minItems","instanceLocation":"","error":"x"}]}""",
            validator.Evaluate(PolygonUri, instance, OutputFormat.Verbose));

        AssertSameOutput(
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/items","absoluteKeywordLocation":"https://example.com/polygon#/items","instanceLocation":"","annotation":true,"annotations":[{"valid":true,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/0","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties","instanceLocation":"/0","annotation":["x","y"]},{"valid":true,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/0","annotation":[]}]},{"valid":true,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/1","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties","instanceLocation":"/1","annotation":["x","y"]},{"valid":true,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/1","annotation":[]}]},{"valid":true,"keywordLocation":"/items/$ref","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point","instanceLocation":"/2","annotations":[{"valid":true,"keywordLocation":"/items/$ref/properties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/properties","instanceLocation":"/2","annotation":["x","y"]},{"valid":true,"keywordLocation":"/items/$ref/additionalProperties","absoluteKeywordLocation":"https://example.com/polygon#/$defs/point/additionalProperties","instanceLocation":"/2","annotation":[]}]}]}]}""",
            validator.Evaluate(PolygonUri, Parse("""[ { "x": 2.5, "y": 1.3 }, { "x": 1, "y": 6.7 }, { "x": 0, "y": 0 } ]"""), OutputFormat.Detailed));
    }

    // Basic annotations, and GetExamples, which gives the flat array that section 9.5 of the Validation standard asks for.

    [Fact]
    public void Basic_from_the_overload_gives_one_unit_for_each_retained_annotation()
    {
        EvaluationResult result = Evaluate("""{"allOf":[{"examples":[1,2]},{"examples":[3,4]}]}""", "42", OutputFormat.Basic);

        Assert.True(result.AnnotationsCollected);
        Assert.Empty(result.Errors);
        Assert.Equal(
            [ "/allOf/0/examples [1,2]", "/allOf/1/examples [3,4]" ],
            result.Annotations.Select(unit => $"{unit.KeywordLocation} {unit.Annotation?.GetRawText()}").Order(StringComparer.Ordinal));
        Assert.All(result.Annotations, unit =>
        {
            Assert.True(unit.Valid);
            Assert.Null(unit.Error);
            Assert.Empty(unit.Errors);
            Assert.Empty(unit.Annotations);
            Assert.Equal("", unit.InstanceLocation);
        });
        Assert.Contains(result.GetExamples("")!.Value.GetRawText(), new[] { "[1,2,3,4]", "[3,4,1,2]" });
    }

    [Theory]
    [InlineData("""{"examples":[]}""", "[]")]
    [InlineData("""{"$schema":"https://example.com/core-only","examples":7}""", null)]
    [InlineData("""{"$ref":"#/x","x":{"examples":7}}""", "[7]")]
    [InlineData("""{"type":"string","type":"integer","examples":[1],"examples":[2]}""", "[2]")]
    [InlineData("""{"not":{"examples":[1]}}""", null)]
    [InlineData("""{"anyOf":[{"examples":[1],"type":"string"},{"examples":[2]}]}""", "[2]")]
    public void GetExamples_combines_the_retained_examples_of_the_Meta_Data_vocabulary(string schemaText, string? expected)
    {
        Validator validator = NewValidator(schemaText);
        foreach (OutputFormat outputFormat in new[] { OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
        {
            Assert.Equal(expected, validator.Evaluate(SchemaUri, Parse("1"), outputFormat).GetExamples("")?.GetRawText());
        }

        Assert.Null(validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Flag).GetExamples(""));
        Assert.Null(validator.Evaluate(SchemaUri, Parse("1")).GetExamples(""));
    }

    [Fact]
    public void GetExamples_gives_null_at_a_place_with_no_examples_and_for_a_result_that_failed()
    {
        Validator validator = NewValidator("""{"properties":{"a":{"examples":["x"]}},"required":["b"]}""");

        EvaluationResult passed = validator.Evaluate(SchemaUri, Parse("""{"a":1,"b":2}"""), OutputFormat.Basic);
        Assert.Equal("[\"x\"]", passed.GetExamples("/a")?.GetRawText());
        Assert.Null(passed.GetExamples(""));
        Assert.Null(passed.GetExamples("not a pointer"));

        EvaluationResult failed = validator.Evaluate(SchemaUri, Parse("""{"a":1}"""), OutputFormat.Basic);
        Assert.False(failed.Valid);
        Assert.Empty(failed.Annotations);
        Assert.Null(failed.GetExamples("/a"));
    }

    [Fact]
    public void A_default_of_JSON_null_is_a_present_annotation_whose_kind_is_null()
    {
        EvaluationResult result = Evaluate("""{"default":null,"type":"integer"}""", "1", OutputFormat.Basic);

        OutputUnit unit = Assert.Single(result.Annotations);
        Assert.Equal("/default", unit.KeywordLocation);
        Assert.True(unit.Annotation.HasValue);
        Assert.Equal(JsonValueKind.Null, unit.Annotation!.Value.ValueKind);
    }

    [Fact]
    public void Annotation_values_of_a_schema_parsed_with_comments_and_trailing_commas_are_strict_JSON()
    {
        using JsonDocument lenient = JsonDocument.Parse(
            """{"default":[1,/* comment */2,],"examples":[[3,]]}""",
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        Validator validator = new();
        validator.AddSchema(SchemaUri, lenient.RootElement);

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Basic);

        Assert.Equal(
            [ "/default [1,2]", "/examples [[3]]" ],
            result.Annotations.Select(unit => $"{unit.KeywordLocation} {unit.Annotation?.GetRawText()}").Order(StringComparer.Ordinal));
        Assert.Equal("[[3]]", result.GetExamples("")?.GetRawText());
    }

    [Fact]
    public void Two_property_names_that_differ_only_by_half_of_a_surrogate_pair_stay_two_names()
    {
        EvaluationResult result = Evaluate("""{"additionalProperties":true}""", """{"\uD800":1,"\uFFFD":2}""", OutputFormat.Basic);

        OutputUnit unit = Assert.Single(result.Annotations);
        Assert.Equal("""["\uD800","\uFFFD"]""", unit.Annotation?.GetRawText());
    }

    [Fact]
    public void An_annotation_does_not_depend_on_the_instance_document()
    {
        Validator validator = NewValidator("""{"properties":{"a":true}}""");
        EvaluationResult result;
        using (JsonDocument instance = JsonDocument.Parse("""{"a":1}"""))
        {
            result = validator.Evaluate(SchemaUri, instance.RootElement, OutputFormat.Basic);
        }

        Assert.Equal("[\"a\"]", Assert.Single(result.Annotations).Annotation?.GetRawText());
    }

    [Fact]
    public void Format_is_an_annotation_when_it_does_not_assert()
    {
        EvaluationResult result = Evaluate("""{"format":"email"}""", "\"wrong\"", OutputFormat.Basic);

        Assert.True(result.Valid);
        Assert.Equal("\"email\"", Assert.Single(result.Annotations).Annotation?.GetRawText());
    }

    [Fact]
    public void A_content_keyword_produces_its_annotation_only_for_a_string()
    {
        const string schemaText = """{"contentMediaType":"application/json","contentSchema":{"type":"object"},"contentEncoding":"base64"}""";

        Assert.Equal(3, Evaluate(schemaText, "\"e30=\"", OutputFormat.Basic).Annotations.Count);
        Assert.Empty(Evaluate(schemaText, "42", OutputFormat.Basic).Annotations);

        // Section 8.5 of the Validation standard: contentSchema without contentMediaType is ignored. In Verbose it has a unit with no annotation.
        EvaluationResult withoutMediaType = Evaluate("""{"contentSchema":{"type":"object"}}""", "\"x\"", OutputFormat.Verbose);
        OutputUnit contentSchema = Assert.Single(withoutMediaType.Annotations);
        Assert.Equal("/contentSchema", contentSchema.KeywordLocation);
        Assert.Null(contentSchema.Annotation);
    }

    [Fact]
    public void Nothing_under_propertyNames_has_an_annotation_in_any_format()
    {
        Validator validator = NewValidator("""{"propertyNames":{"title":"Name","maxLength":5}}""");
        JsonElement instance = Parse("""{"a":1}""");

        Assert.Empty(validator.Evaluate(SchemaUri, instance, OutputFormat.Basic).Annotations);
        Assert.Empty(validator.Evaluate(SchemaUri, instance, OutputFormat.Detailed).Annotations);
        List<OutputUnit> verbose = Flatten(validator.Evaluate(SchemaUri, instance, OutputFormat.Verbose).Annotations);
        Assert.Contains(verbose, unit => unit.KeywordLocation == "/propertyNames/title" && unit.InstanceLocation == "/a");
        Assert.All(verbose, unit => Assert.Null(unit.Annotation));
    }

    // The two-argument Evaluate, which gives Basic without annotations, and Flag, which gives only Valid.

    [Fact]
    public void The_two_argument_Evaluate_gives_Basic_without_annotations_and_its_units_have_fixed_values()
    {
        Validator validator = NewValidator("""{"title":"T","examples":[1],"minimum":5}""");

        EvaluationResult passed = validator.Evaluate(SchemaUri, Parse("7"));
        Assert.Equal(OutputFormat.Basic, passed.OutputFormat);
        Assert.False(passed.AnnotationsCollected);
        Assert.Empty(passed.Annotations);
        Assert.Null(passed.GetExamples(""));

        EvaluationResult failed = validator.Evaluate(SchemaUri, Parse("3"));
        OutputUnit unit = Assert.Single(failed.Errors);
        Assert.False(unit.Valid);
        Assert.Null(unit.Annotation);
        Assert.Empty(unit.Errors);
        Assert.Empty(unit.Annotations);
        Assert.False(string.IsNullOrEmpty(unit.Error));
    }

    [Fact]
    public void Flag_gives_valid_only()
    {
        Validator validator = NewValidator("""{"title":"T","examples":[1],"minimum":5}""");

        foreach (string instanceJson in new[] { "7", "3" })
        {
            EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson), OutputFormat.Flag);
            Assert.Equal(instanceJson == "7", result.Valid);
            Assert.Equal(OutputFormat.Flag, result.OutputFormat);
            Assert.False(result.AnnotationsCollected);
            Assert.Empty(result.Errors);
            Assert.Empty(result.Annotations);
            Assert.Null(result.GetExamples(""));
        }
    }

    [Fact]
    public void A_root_schema_false_gives_its_one_unit_in_every_format_that_has_units()
    {
        Validator validator = NewValidator("false");
        foreach (OutputFormat outputFormat in new[] { OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
        {
            EvaluationResult result = validator.Evaluate(SchemaUri, Parse("1"), outputFormat);
            OutputUnit unit = Assert.Single(result.Errors);
            Assert.Equal("", unit.KeywordLocation);
            Assert.Equal("https://example.com/s#", unit.AbsoluteKeywordLocation);
            Assert.False(unit.Valid);
            Assert.False(string.IsNullOrEmpty(unit.Error));
        }

        EvaluationResult passed = NewValidator("true").Evaluate(SchemaUri, Parse("1"), OutputFormat.Verbose);
        Assert.True(passed.Valid);
        Assert.Empty(passed.Annotations);
    }

    // Dialects before 2020-12. The output formats of 2020-12 are used for them too, and which annotations they have is the library's choice.

    [Fact]
    public void An_unknown_keyword_is_an_annotation_in_2020_12_and_has_no_unit_in_2019_09_and_draft_07()
    {
        const string schemaText = """{"x-unknown":"Foo","title":"T"}""";

        Assert.Equal(
            [ "/title", "/x-unknown" ],
            Evaluate(schemaText, "1", OutputFormat.Basic).Annotations.Select(unit => unit.KeywordLocation).Order(StringComparer.Ordinal));

        foreach (Dialect dialect in new[] { Dialect.Draft201909, Dialect.Draft07 })
        {
            Validator validator = NewValidator(schemaText, dialect: dialect);
            Assert.Equal("/title", Assert.Single(validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Basic).Annotations).KeywordLocation);
            Assert.Equal("/title", Assert.Single(validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Verbose).Annotations).KeywordLocation);
        }
    }

    [Fact]
    public void Applicators_produce_annotations_from_2019_09_on_and_not_before()
    {
        const string schemaText = """{"items":[true],"additionalItems":true,"properties":{"a":true},"contains":true}""";

        EvaluationResult draft201909 = NewValidator(schemaText, dialect: Dialect.Draft201909).Evaluate(SchemaUri, Parse("[1,2]"), OutputFormat.Basic);
        Assert.Equal(
            [ "/additionalItems true", "/items 0" ],
            draft201909.Annotations.Select(unit => $"{unit.KeywordLocation} {unit.Annotation?.GetRawText()}").Order(StringComparer.Ordinal));

        EvaluationResult draft07 = NewValidator(schemaText, dialect: Dialect.Draft07).Evaluate(SchemaUri, Parse("[1,2]"), OutputFormat.Basic);
        Assert.Empty(draft07.Annotations);
    }

    [Theory]
    [InlineData(Dialect.Draft03, """{"properties":{"a":{"type":"string"},"b":{"required":true}}}""", """{"a":1}""")]
    [InlineData(Dialect.Draft07, """{"dependencies":{"a":["b"],"c":{"required":["d"]}}}""", """{"a":1,"c":2}""")]
    [InlineData(Dialect.Draft04, """{"maximum":3,"exclusiveMaximum":true,"additionalItems":false}""", "3")]
    [InlineData(Dialect.Draft201909, """{"$recursiveAnchor":true,"items":[{"type":"string"}],"additionalItems":false,"unevaluatedItems":false}""", """["a",1]""")]
    [InlineData(Dialect.Draft202012, """{"if":{"minimum":0},"then":false,"else":{"$ref":"#/$defs/a"},"$defs":{"a":{"not":true}}}""", "-1")]
    [InlineData(Dialect.Draft202012, """{"items":false,"prefixItems":[true],"propertyNames":false,"contains":{"type":"string"},"maxContains":0}""", """[1,"a","b"]""")]
    public void The_formats_agree_in_every_dialect(Dialect dialect, string schemaText, string instanceJson)
    {
        AssertFormatsAgree(NewValidator(schemaText, dialect: dialect), SchemaUri, Parse(instanceJson));
    }

    // Arguments that are refused.

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-1)]
    public void An_output_format_that_is_not_a_member_throws_and_does_not_count_as_the_first_call(int value)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "true");

        ArgumentOutOfRangeException exception = Assert.Throws<ArgumentOutOfRangeException>(() => validator.Evaluate(SchemaUri, Parse("1"), (OutputFormat)value));
        Assert.Equal("outputFormat", exception.ParamName);

        // AddSchema still works, because the call did not count.
        validator.AddSchema(new Uri("https://example.com/other"), "true");
        Assert.True(validator.Evaluate(SchemaUri, Parse("1"), OutputFormat.Basic).Valid);
    }

    [Fact]
    public void The_overload_checks_its_other_arguments_as_the_two_argument_Evaluate_does()
    {
        Validator validator = NewValidator("true");

        Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1"), OutputFormat.Detailed));
        Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("relative", UriKind.Relative), Parse("1"), OutputFormat.Verbose));
        Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default, OutputFormat.Verbose));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(new Uri("https://example.com/missing"), Parse("1"), OutputFormat.Flag));
    }

    [Fact]
    public void GetExamples_throws_for_a_null_instance_location()
    {
        EvaluationResult result = Evaluate("""{"examples":[1]}""", "1", OutputFormat.Basic);

        Assert.Throws<ArgumentNullException>(() => result.GetExamples(null!));
    }

    [Fact]
    public void The_list_a_unit_is_in_does_not_say_whether_it_passed()
    {
        EvaluationResult anyOf = Evaluate("""{"anyOf":[{"type":"integer"},{"type":"string"}]}""", "\"hello\"", OutputFormat.Verbose);
        Assert.Contains(Assert.Single(anyOf.Annotations).Annotations, unit => !unit.Valid);

        EvaluationResult oneOf = Evaluate("""{"oneOf":[true,true]}""", "1", OutputFormat.Verbose);
        Assert.All(Assert.Single(oneOf.Errors).Errors, unit => Assert.True(unit.Valid));
    }

    [Fact]
    public void JsonSerializer_writes_the_new_members()
    {
        string json = JsonSerializer.Serialize(Evaluate("""{"title":"T","minimum":5}""", "3", OutputFormat.Verbose));

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal((int)OutputFormat.Verbose, root.GetProperty("OutputFormat").GetInt32());
        Assert.True(root.GetProperty("AnnotationsCollected").GetBoolean());
        Assert.Equal(2, root.GetProperty("Errors").GetArrayLength());
        Assert.Contains(root.GetProperty("Errors").EnumerateArray(), unit => unit.GetProperty("Valid").GetBoolean() && unit.GetProperty("Annotation").GetString() == "T");
    }

    // Members the compiler builds as two keywords: draft-07 to draft-03 dependencies that holds both arrays and schemas, and
    // draft-03 properties with its "required": true check. The member has one unit in the tree, unless both keywords failed. Then
    // Basic has two units at the member, each with its own message, and the tree has both too, so that the formats agree.

    private const string DependenciesDraft07 = """{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":{"required":["d"]}}}""";

    private const string PropertiesDraft03 = """{"$schema":"http://json-schema.org/draft-03/schema#","properties":{"a":{"required":true,"type":"string"}}}""";

    private const string PropertiesWithTwoNamesDraft03 = """{"$schema":"http://json-schema.org/draft-03/schema#","properties":{"a":{"required":true,"type":"string"},"b":{"type":"string"}}}""";

    public static TheoryData<string, string, OutputFormat, string> MembersBuiltAsTwoKeywordsTrees => new()
    {
        // Case A: both parts pass.
        {
            """{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":{"title":"x"}}}""", """{"a":1,"b":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/title","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/title","instanceLocation":"","annotation":"x"}]}]}]}"""
        },
        {
            """{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":{"title":"x"}}}""", """{"a":1,"b":1,"c":1}""", OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/title","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/title","instanceLocation":"","annotation":"x"}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"b":1,"c":1,"d":1}""", OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":""}]}]}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"b":1,"c":1,"d":1}""", OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":""}"""
        },

        // Case B: both parts fail, so the member keeps two units.
        {
            DependenciesDraft07, """{"a":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x"},{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":false,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":"","error":"x"}]}]}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"c":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x"},{"valid":false,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":"","error":"x"}]}"""
        },

        // Case C: the names fail and the schema true passes.
        {
            """{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":true}}""", """{"a":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":""}]}]}"""
        },
        {
            """{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":true}}""", """{"a":1,"c":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x"}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"c":1,"d":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":""}]}]}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"c":1,"d":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x"}]}"""
        },

        // The names pass and the schema fails.
        {
            DependenciesDraft07, """{"a":1,"b":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":false,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":"","error":"x"}]}]}]}"""
        },
        {
            DependenciesDraft07, """{"a":1,"b":1,"c":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":"","error":"x"}]}"""
        },

        // draft-06, draft-04 and draft-03 dependencies, with one part failed.
        {
            """{"$schema":"http://json-schema.org/draft-06/schema#","dependencies":{"a":["b"],"c":{"required":["d"]}}}""", """{"a":1,"c":1,"d":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":""}]}]}]}"""
        },
        {
            """{"$schema":"http://json-schema.org/draft-04/schema#","dependencies":{"a":["b"],"c":{"required":["d"]}}}""", """{"a":1,"b":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":false,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies/c/required","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/required","instanceLocation":"","error":"x"}]}]}]}"""
        },
        {
            """{"$schema":"http://json-schema.org/draft-03/schema#","dependencies":{"a":"b","c":{"type":"object"}}}""", """{"a":1,"c":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x","errors":[{"valid":true,"keywordLocation":"/dependencies/c","absoluteKeywordLocation":"https://example.com/s#/dependencies/c","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/dependencies/c/type","absoluteKeywordLocation":"https://example.com/s#/dependencies/c/type","instanceLocation":""}]}]}]}"""
        },
        {
            """{"$schema":"http://json-schema.org/draft-03/schema#","dependencies":{"a":"b","c":{"type":"object"}}}""", """{"a":1,"c":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/dependencies","absoluteKeywordLocation":"https://example.com/s#/dependencies","instanceLocation":"","error":"x"}]}"""
        },

        // draft-03 properties: both parts pass.
        {
            PropertiesDraft03, """{"a":"x"}""", OutputFormat.Verbose,
            """{"valid":true,"keywordLocation":"","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","annotations":[{"valid":true,"keywordLocation":"/properties/a","absoluteKeywordLocation":"https://example.com/s#/properties/a","instanceLocation":"/a","annotations":[{"valid":true,"keywordLocation":"/properties/a/type","absoluteKeywordLocation":"https://example.com/s#/properties/a/type","instanceLocation":"/a"},{"valid":true,"keywordLocation":"/properties/a/required","absoluteKeywordLocation":"https://example.com/s#/properties/a/required","instanceLocation":"/a"}]}]}]}"""
        },
        {
            PropertiesDraft03, """{"a":"x"}""", OutputFormat.Detailed,
            """{"valid":true,"keywordLocation":"","instanceLocation":""}"""
        },

        // Case D: the property schemas pass and the "required": true check fails.
        {
            PropertiesDraft03, "{}", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x"}]}"""
        },
        {
            PropertiesDraft03, "{}", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x"}]}"""
        },

        // A property schema fails and the "required": true check passes.
        {
            PropertiesDraft03, """{"a":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x","errors":[{"valid":false,"keywordLocation":"/properties/a","absoluteKeywordLocation":"https://example.com/s#/properties/a","instanceLocation":"/a","errors":[{"valid":false,"keywordLocation":"/properties/a/type","absoluteKeywordLocation":"https://example.com/s#/properties/a/type","instanceLocation":"/a","error":"x"},{"valid":true,"keywordLocation":"/properties/a/required","absoluteKeywordLocation":"https://example.com/s#/properties/a/required","instanceLocation":"/a"}]}]}]}"""
        },
        {
            PropertiesDraft03, """{"a":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties/a/type","absoluteKeywordLocation":"https://example.com/s#/properties/a/type","instanceLocation":"/a","error":"x"}]}"""
        },

        // Both parts fail, so the member keeps two units.
        {
            PropertiesWithTwoNamesDraft03, """{"b":1}""", OutputFormat.Verbose,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x","errors":[{"valid":false,"keywordLocation":"/properties/b","absoluteKeywordLocation":"https://example.com/s#/properties/b","instanceLocation":"/b","errors":[{"valid":false,"keywordLocation":"/properties/b/type","absoluteKeywordLocation":"https://example.com/s#/properties/b/type","instanceLocation":"/b","error":"x"}]}]},{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x"}]}"""
        },
        {
            PropertiesWithTwoNamesDraft03, """{"b":1}""", OutputFormat.Detailed,
            """{"valid":false,"keywordLocation":"","instanceLocation":"","errors":[{"valid":false,"keywordLocation":"/properties/b/type","absoluteKeywordLocation":"https://example.com/s#/properties/b/type","instanceLocation":"/b","error":"x"},{"valid":false,"keywordLocation":"/properties","absoluteKeywordLocation":"https://example.com/s#/properties","instanceLocation":"","error":"x"}]}"""
        },
    };

    [Theory]
    [MemberData(nameof(MembersBuiltAsTwoKeywordsTrees))]
    public void A_member_built_as_two_keywords_has_one_unit_unless_both_failed(string schemaText, string instanceJson, OutputFormat outputFormat, string expected)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson, outputFormat);

        AssertSameOutput(expected, result);
        AssertFormatsAgree(NewValidator(schemaText), SchemaUri, Parse(instanceJson));
    }

    /// <summary>
    /// Basic has a unit for each of the two parts that failed. Verbose has one unit for the member, or two when
    /// both parts failed, and its failed units at the member have exactly the messages of Basic's units there. Every failed unit at
    /// the member that Detailed keeps has one of those messages.
    /// </summary>
    [Theory]
    [InlineData(DependenciesDraft07, """{"a":1,"b":1,"c":1,"d":1}""", "/dependencies", new string[0])]
    [InlineData(DependenciesDraft07, """{"a":1,"c":1}""", "/dependencies", new[] { "/dependencies", "/dependencies", "/dependencies/c/required" })]
    [InlineData(DependenciesDraft07, """{"a":1,"c":1,"d":1}""", "/dependencies", new[] { "/dependencies" })]
    [InlineData(DependenciesDraft07, """{"a":1,"b":1,"c":1}""", "/dependencies", new[] { "/dependencies", "/dependencies/c/required" })]
    [InlineData("""{"$schema":"http://json-schema.org/draft-07/schema#","dependencies":{"a":["b"],"c":true}}""", """{"a":1,"c":1}""", "/dependencies", new[] { "/dependencies" })]
    [InlineData(PropertiesDraft03, """{"a":"x"}""", "/properties", new string[0])]
    [InlineData(PropertiesDraft03, "{}", "/properties", new[] { "/properties" })]
    [InlineData(PropertiesDraft03, """{"a":1}""", "/properties", new[] { "/properties", "/properties/a/type" })]
    [InlineData(PropertiesWithTwoNamesDraft03, """{"b":1}""", "/properties", new[] { "/properties", "/properties", "/properties/b/type" })]
    public void Basic_has_a_unit_for_each_failed_part_of_a_member_built_as_two_keywords(string schemaText, string instanceJson, string memberLocation, string[] basicErrorLocations)
    {
        Validator validator = NewValidator(schemaText);
        JsonElement instance = Parse(instanceJson);
        EvaluationResult twoArgument = validator.Evaluate(SchemaUri, instance);
        EvaluationResult basic = validator.Evaluate(SchemaUri, instance, OutputFormat.Basic);

        Assert.Equal(basicErrorLocations.Order(StringComparer.Ordinal), basic.Errors.Select(unit => unit.KeywordLocation).Order(StringComparer.Ordinal));
        Assert.Equal(basic.Errors.Select(ErrorKey), twoArgument.Errors.Select(ErrorKey));

        string[] basicMessagesAtMember = basic.Errors.Where(unit => unit.KeywordLocation == memberLocation).Select(unit => unit.Error!).Order(StringComparer.Ordinal).ToArray();
        foreach (OutputFormat outputFormat in new[] { OutputFormat.Verbose, OutputFormat.Detailed })
        {
            EvaluationResult tree = validator.Evaluate(SchemaUri, instance, outputFormat);
            Assert.Equal(basic.Valid, tree.Valid);
            List<OutputUnit> memberUnits = Flatten(tree.Errors.Concat(tree.Annotations)).Where(unit => unit.KeywordLocation == memberLocation && unit.InstanceLocation == "").ToList();
            string[] treeMessagesAtMember = memberUnits.Where(unit => !unit.Valid).Select(unit => unit.Error!).Order(StringComparer.Ordinal).ToArray();
            if (outputFormat == OutputFormat.Verbose)
            {
                Assert.Equal(basicMessagesAtMember, treeMessagesAtMember);
                Assert.Equal(Math.Max(1, basicMessagesAtMember.Length), memberUnits.Count);
            }
            else
            {
                // Detailed replaces a unit that has one nested result by that result, so a member unit can be left out.
                Assert.All(treeMessagesAtMember, message => Assert.Contains(message, basicMessagesAtMember));
            }
        }
    }

    // Helpers.

    /// <summary>
    /// Asserts that the result, written as the standard's JSON, is the expected JSON. Lists of units are compared in any order.
    /// A unit's error is compared only for being there, so that no test depends on the wording of a message.
    /// </summary>
    private static void AssertSameOutput(string expected, EvaluationResult result)
    {
        Assert.Equal(Canonical(expected), Canonical(WriteOutput(result)));
    }

    /// <summary>
    /// The formats never disagree about one evaluation. Valid is the same in all of them. Every unit of Basic Errors is in the Verbose
    /// tree, and every failed unit of Detailed with no nested results is in Basic Errors. Basic and Detailed have the same annotations,
    /// each is in the Verbose tree too, and a failed result has none.
    /// </summary>
    private static void AssertFormatsAgree(Validator validator, Uri schemaUri, JsonElement instance)
    {
        EvaluationResult twoArgument = validator.Evaluate(schemaUri, instance);
        EvaluationResult basic = validator.Evaluate(schemaUri, instance, OutputFormat.Basic);
        EvaluationResult detailed = validator.Evaluate(schemaUri, instance, OutputFormat.Detailed);
        EvaluationResult verbose = validator.Evaluate(schemaUri, instance, OutputFormat.Verbose);
        EvaluationResult flag = validator.Evaluate(schemaUri, instance, OutputFormat.Flag);

        Assert.All(new[] { basic, detailed, verbose, flag }, result => Assert.Equal(twoArgument.Valid, result.Valid));
        Assert.Equal(twoArgument.Errors.Select(ErrorKey).Order(StringComparer.Ordinal), basic.Errors.Select(ErrorKey).Order(StringComparer.Ordinal));

        HashSet<string> verboseFailures = Flatten(verbose.Errors.Concat(verbose.Annotations)).Where(unit => !unit.Valid).Select(ErrorKey).ToHashSet(StringComparer.Ordinal);
        Assert.All(basic.Errors, unit => Assert.Contains(ErrorKey(unit), verboseFailures));

        HashSet<string> basicErrors = basic.Errors.Select(ErrorKey).ToHashSet(StringComparer.Ordinal);
        List<OutputUnit> detailedUnits = Flatten(detailed.Errors.Concat(detailed.Annotations));
        Assert.All(
            detailedUnits.Where(unit => !unit.Valid && unit.Errors.Count == 0 && unit.Annotations.Count == 0),
            unit => Assert.Contains(ErrorKey(unit), basicErrors));

        Assert.Equal(
            basic.Annotations.Select(AnnotationKey).Order(StringComparer.Ordinal),
            detailedUnits.Where(unit => unit.Annotation is not null).Select(AnnotationKey).Order(StringComparer.Ordinal));
        HashSet<string> verboseAnnotations = Flatten(verbose.Errors.Concat(verbose.Annotations)).Where(unit => unit.Annotation is not null).Select(AnnotationKey).ToHashSet(StringComparer.Ordinal);
        Assert.All(basic.Annotations, unit => Assert.Contains(AnnotationKey(unit), verboseAnnotations));
        if (!basic.Valid)
        {
            Assert.Empty(basic.Annotations);
        }
    }

    private static string ErrorKey(OutputUnit unit) => $"{unit.KeywordLocation}|{unit.AbsoluteKeywordLocation}|{unit.InstanceLocation}|{unit.Error}";

    private static string AnnotationKey(OutputUnit unit) => $"{unit.KeywordLocation}|{unit.AbsoluteKeywordLocation}|{unit.InstanceLocation}|{unit.Annotation?.GetRawText()}";

    private static List<OutputUnit> Flatten(IEnumerable<OutputUnit> units)
    {
        List<OutputUnit> result = [];
        Stack<OutputUnit> stack = new(units);
        while (stack.Count > 0)
        {
            OutputUnit unit = stack.Pop();
            result.Add(unit);
            foreach (OutputUnit nested in unit.Errors.Concat(unit.Annotations))
            {
                stack.Push(nested);
            }
        }

        return result;
    }

    /// <summary>
    /// Writes a result as the standard's JSON. The top object gets the empty
    /// keywordLocation and instanceLocation. Annotation values are written as their raw text, which is strict JSON.
    /// </summary>
    private static string WriteOutput(EvaluationResult result)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { MaxDepth = int.MaxValue }))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("valid", result.Valid);
            writer.WriteString("keywordLocation", string.Empty);
            writer.WriteString("instanceLocation", string.Empty);
            WriteUnits(writer, "errors", result.Errors);
            WriteUnits(writer, "annotations", result.Annotations);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteUnits(Utf8JsonWriter writer, string name, IReadOnlyList<OutputUnit> units)
    {
        if (units.Count == 0)
        {
            return;
        }

        writer.WriteStartArray(name);
        foreach (OutputUnit unit in units)
        {
            writer.WriteStartObject();
            writer.WriteBoolean("valid", unit.Valid);
            WriteText(writer, "keywordLocation", unit.KeywordLocation);
            WriteText(writer, "absoluteKeywordLocation", unit.AbsoluteKeywordLocation);
            WriteText(writer, "instanceLocation", unit.InstanceLocation);
            if (unit.Error is not null)
            {
                WriteText(writer, "error", unit.Error);
            }

            if (unit.Annotation is JsonElement annotation)
            {
                writer.WritePropertyName("annotation");
                writer.WriteRawValue(annotation.GetRawText(), skipInputValidation: true);
            }

            WriteUnits(writer, "errors", unit.Errors);
            WriteUnits(writer, "annotations", unit.Annotations);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    // WriteString turns half of a surrogate pair into U+FFFD. This writes it as a \u escape instead.
    private static void WriteText(Utf8JsonWriter writer, string name, string value)
    {
        writer.WritePropertyName(name);
        StringBuilder literal = new("\"");
        foreach (char character in value)
        {
            if (char.IsSurrogate(character) || character < ' ' || character > '~' || character == '"' || character == '\\')
            {
                literal.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                literal.Append(character);
            }
        }

        literal.Append('"');
        writer.WriteRawValue(literal.ToString(), skipInputValidation: true);
    }

    /// <summary>
    /// A form of the JSON that two equal outputs share: members in ordinal order, lists of units sorted, empty lists of units left
    /// out, every error replaced by the same marker, and every string written with every character outside printable ASCII escaped.
    /// </summary>
    private static string Canonical(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        StringBuilder builder = new();
        WriteCanonical(builder, document.RootElement, null);
        return builder.ToString();
    }

    private static void WriteCanonical(StringBuilder builder, JsonElement element, string? memberName)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                List<string> members = [];
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name is "errors" or "annotations" && property.Value.GetArrayLength() == 0)
                    {
                        continue;
                    }

                    StringBuilder value = new();
                    if (property.Name == "error")
                    {
                        value.Append("\"a message\"");
                    }
                    else
                    {
                        WriteCanonical(value, property.Value, property.Name);
                    }

                    members.Add($"\"{property.Name}\":{value}");
                }

                members.Sort(StringComparer.Ordinal);
                builder.Append('{').AppendJoin(',', members).Append('}');
                break;
            case JsonValueKind.Array:
                List<string> items = [];
                foreach (JsonElement item in element.EnumerateArray())
                {
                    StringBuilder value = new();
                    WriteCanonical(value, item, null);
                    items.Add(value.ToString());
                }

                if (memberName is "errors" or "annotations")
                {
                    items.Sort(StringComparer.Ordinal);
                }

                builder.Append('[').AppendJoin(',', items).Append(']');
                break;
            case JsonValueKind.String:
                builder.Append(CanonicalString(element.GetRawText()));
                break;
            default:
                builder.Append(element.GetRawText());
                break;
        }
    }

    // Reads the raw text of a JSON string as UTF-16 code units, so that half of a surrogate pair is kept, and escapes every one
    // outside printable ASCII.
    private static string CanonicalString(string raw)
    {
        StringBuilder result = new("\"");
        for (int index = 1; index < raw.Length - 1; index++)
        {
            char character = raw[index];
            if (character == '\\')
            {
                char escape = raw[++index];
                character = escape switch
                {
                    'u' => (char)int.Parse(raw.AsSpan(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    'b' => '\b',
                    'f' => '\f',
                    _ => escape,
                };
                index += escape == 'u' ? 4 : 0;
            }

            if (character < ' ' || character > '~' || character == '"' || character == '\\')
            {
                result.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                result.Append(character);
            }
        }

        return result.Append('"').ToString();
    }
}
