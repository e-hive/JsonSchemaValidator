using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Small schemas, each with one instance, and the polygon example of section 12.4 of the JSON Schema Core standard for
/// 2020-12, in the four output formats of that section. The expected Basic, Detailed and Verbose results are the files in
/// OutputFormatCaseExpected, written in the standard's shape. The id of a case, such as C1 or D2-a, is only a short name.
/// The names of its files start with it, and the rest of the file name says what the case shows.
/// <para>
/// The order of units in a list is not fixed, so lists are compared in any order. The wording of
/// <see cref="OutputUnit.Error"/> is not part of the contract, only whether it is set.
/// </para>
/// </summary>
public class OutputFormatCaseTests
{
    private static readonly Uri CaseSchemaUri = new(OutputFormatCaseTree.CaseSchemaUri);

    private static readonly Uri PolygonUri = new("https://example.com/polygon");

    // Two meta-schemas that list only some vocabularies, for the cases where a vocabulary is not in effect.
    private const string ApplicatorMetaSchemaUri = "https://example.com/m";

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

    private const string CoreOnlyMetaSchemaUri = "https://example.com/core-only";

    private const string CoreOnlyMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/core-only",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true
          }
        }
        """;

    // The polygon schema and instance of section 12.4 of the Core standard.
    private const string PolygonSchema = """
        {
          "$id": "https://example.com/polygon",
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$defs": {
            "point": {
              "type": "object",
              "properties": {
                "x": { "type": "number" },
                "y": { "type": "number" }
              },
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

    private const string ValidPolygonInstance = """[ { "x": 1, "y": 1 }, { "x": 2, "y": 2 }, { "x": 3, "y": 3 } ]""";

    /// <summary>
    /// One case. <paramref name="Examples"/> is the text of the array <c>GetExamples("")</c> gives, or
    /// <see langword="null"/>. <paramref name="OtherExamples"/> is a second array that is also right, for case C1,
    /// where the order between schema locations is not fixed.
    /// </summary>
    private sealed record Case(
        string Id,
        string FileStem,
        string Schema,
        string Instance,
        string? Examples,
        string? OtherExamples = null,
        string? MetaSchema = null,
        bool AssertFormat = false,
        bool SchemaWithCommentsAndTrailingCommas = false);

    private static readonly Case[] Cases =
    [
        new("C1", "C1-examples-in-allOf", """{"allOf":[{"examples":[1,2]},{"examples":[3,4]}]}""", "42", "[1,2,3,4]", "[3,4,1,2]"),
        new("C2", "C2-anyOf-with-a-failed-branch", """{"anyOf":[{"type":"integer"},{"type":"string"}]}""", "\"hello\"", null),
        new("C4a", "C4a-contains-on-an-empty-array", """{"contains":{"type":"number"}}""", "[]", null),
        new("C4a2", "C4a2-contains-on-an-empty-array-with-minContains-0", """{"contains":{"type":"number"},"minContains":0}""", "[]", null),
        new("C4b", "C4b-format-that-fails-under-assertion", """{"format":"email"}""", "\"wrong\"", null, AssertFormat: true),
        new("C5", "C5-items-with-a-title", """{"items":{"title":"Number"}}""", "[1]", null),
        new("C6-1", "C6-1-if-false-else-true", """{"if":false,"else":true}""", "1", null),
        new("C6-2", "C6-2-minContains-without-contains", """{"minContains":2}""", "[]", null),
        new("C6-3", "C6-3-uniqueItems-false", """{"uniqueItems":false}""", "[1,1]", null),
        new("C6-4", "C6-4-propertyNames-true", """{"propertyNames":true}""", """{"a":1}""", null),
        new("C6-5", "C6-5-properties-on-a-number", """{"properties":{"a":true}}""", "42", null),
        new("C8", "C8-names-with-half-a-surrogate-pair", """{"additionalProperties":true}""", """{"\uD800":1,"\uFFFD":2}""", null),
        new("O1", "O1-if-without-then-or-else", """{"if":{"type":"string"}}""", "42", null),
        new("O1-not", "O1-not-not-that-passes", """{"not":{"type":"string"}}""", "1", null),
        new("O2", "O2-oneOf-that-fails-because-two-branches-pass", """{"oneOf":[true,true]}""", "1", null),
        new("O2-b", "O2-b-a-failed-schema-with-a-passing-keyword-and-an-annotation", """{"type":"object","required":["a"],"title":"T"}""", "{}", null),
        new("C10", "C10-default-null", """{"default":null,"type":"integer"}""", "1", null),
        new("P1", "P1-unevaluatedProperties-after-a-failed-property", """{"properties":{"a":true,"b":{"type":"string"}},"unevaluatedProperties":false}""", """{"a":1,"b":1}""", null),
        new("D1", "D1-unevaluatedProperties-in-a-schema-that-fails-elsewhere", """{"properties":{"x":true},"required":["y"],"unevaluatedProperties":false}""", """{"x":0}""", null),
        new("D1-b", "D1-b-unevaluatedProperties-in-a-schema-that-passes", """{"properties":{"x":true},"unevaluatedProperties":false}""", """{"x":0}""", null),
        new("D2-a", "D2-a-minContains-where-the-Validation-vocabulary-is-not-in-effect", """{"$schema":"https://example.com/m","contains":false,"minContains":0}""", "[]", null, MetaSchema: ApplicatorMetaSchemaUri),
        new("D2-b", "D2-b-then-where-the-Applicator-vocabulary-is-not-in-effect", """{"$schema":"https://example.com/core-only","then":false}""", "1", null, MetaSchema: CoreOnlyMetaSchemaUri),
        new("D3-a", "D3-a-examples-where-the-Meta-Data-vocabulary-is-not-in-effect", """{"$schema":"https://example.com/core-only","examples":7}""", "1", null, MetaSchema: CoreOnlyMetaSchemaUri),
        new("D3-b", "D3-b-examples-that-is-not-an-array-reached-through-a-reference", """{"$ref":"#/x","x":{"examples":7}}""", "1", "[7]"),
        new("CX1", "CX1-two-matching-patterns-one-fails", """{"patternProperties":{"^a":true,"a$":false},"unevaluatedProperties":false}""", """{"a":1}""", null),
        new("CX1-b", "CX1-b-two-matching-patterns-one-fails-and-properties-passes", """{"properties":{"a":true},"patternProperties":{"^a":true,"a$":false},"unevaluatedProperties":false}""", """{"a":1}""", null),
        new("Q1", "Q1-two-matching-patterns-one-fails-its-type", """{"patternProperties":{"^a":true,"b$":{"type":"string"}},"unevaluatedProperties":false}""", """{"ab":1}""", null),
        new("C5x", "C5x-definitions-under-the-2020-12-meta-schema", """{"definitions":{"x":false}}""", "0", null),
        new("C5y", "C5y-definitions-under-another-meta-schema", """{"$schema":"https://example.com/m","definitions":{"x":false}}""", "0", null, MetaSchema: ApplicatorMetaSchemaUri),
        new("C8x", "C8x-examples-that-is-an-empty-array", """{"examples":[]}""", "1", "[]"),
        new("C9x", "C9x-repeated-members", """{"type":"string","type":"integer","examples":[1],"examples":[2]}""", "1", "[2]"),
        new("C4x", "C4x-values-from-a-schema-parsed-with-comments-and-trailing-commas", """{"default":[1,/* comment */2,],"examples":[[3,]]}""", "1", "[[3]]", SchemaWithCommentsAndTrailingCommas: true),
    ];

    public static TheoryData<string> CaseIds()
    {
        TheoryData<string> data = [];
        foreach (Case testCase in Cases)
        {
            data.Add(testCase.Id);
        }

        return data;
    }

    public static TheoryData<string, OutputFormat> CaseIdsAndCollectingFormats()
    {
        TheoryData<string, OutputFormat> data = [];
        foreach (Case testCase in Cases)
        {
            foreach (OutputFormat format in new[] { OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
            {
                data.Add(testCase.Id, format);
            }
        }

        return data;
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string ReadExpected(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "OutputFormatCaseExpected", fileName));

    private static Case Find(string caseId) => Cases.Single(testCase => testCase.Id == caseId);

    // A new validator for each call, with the schema at the retrieval URI https://example.com/s.
    private static Validator CaseValidator(Case testCase)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = testCase.AssertFormat });
        if (testCase.MetaSchema == ApplicatorMetaSchemaUri)
        {
            validator.AddSchema(new Uri(ApplicatorMetaSchemaUri), ApplicatorMetaSchema);
        }
        else if (testCase.MetaSchema == CoreOnlyMetaSchemaUri)
        {
            validator.AddSchema(new Uri(CoreOnlyMetaSchemaUri), CoreOnlyMetaSchema);
        }

        if (testCase.SchemaWithCommentsAndTrailingCommas)
        {
            using JsonDocument lenient = JsonDocument.Parse(
                testCase.Schema,
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            validator.AddSchema(CaseSchemaUri, lenient.RootElement);
        }
        else
        {
            validator.AddSchema(CaseSchemaUri, testCase.Schema);
        }

        return validator;
    }

    private static EvaluationResult EvaluateCase(Case testCase, OutputFormat format) =>
        CaseValidator(testCase).Evaluate(CaseSchemaUri, Parse(testCase.Instance), format);

    private static Validator PolygonValidator()
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        validator.AddSchema(PolygonUri, PolygonSchema);
        return validator;
    }

    // The expected file is read and rendered first, so that a missing or broken file fails here and not after the evaluation.
    private static void AssertMatches(string expectedFileName, Func<EvaluationResult> evaluate)
    {
        string expected = OutputFormatCaseTree.RenderExpected(ReadExpected(expectedFileName));
        string actual = OutputFormatCaseTree.RenderActual(evaluate());
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// Checks the units of the two-argument <see cref="Validator.Evaluate(Uri, JsonElement)"/> against the expected Basic
    /// file: first the locations and the error of each unit, then the values that say no annotations were collected.
    /// </summary>
    private static void AssertTwoArgumentResultMatches(string expectedBasicFileName, EvaluationResult result)
    {
        using JsonDocument expected = JsonDocument.Parse(ReadExpected(expectedBasicFileName));
        bool expectedValid = expected.RootElement.GetProperty("valid").GetBoolean();
        List<string> expectedUnits = [];
        if (expected.RootElement.TryGetProperty("errors", out JsonElement errors))
        {
            foreach (JsonElement unit in errors.EnumerateArray())
            {
                expectedUnits.Add(string.Join(
                    " ",
                    OutputFormatCaseTree.Quote(OutputFormatCaseTree.ReadString(unit.GetProperty("keywordLocation"))),
                    OutputFormatCaseTree.Quote(OutputFormatCaseTree.ReadString(unit.GetProperty("absoluteKeywordLocation"))),
                    OutputFormatCaseTree.Quote(OutputFormatCaseTree.ReadString(unit.GetProperty("instanceLocation")))));
            }
        }

        Assert.Equal(expectedValid, result.Valid);
        Assert.Equal(
            expectedUnits.OrderBy(unit => unit, StringComparer.Ordinal),
            result.Errors
                .Select(unit => string.Join(
                    " ",
                    OutputFormatCaseTree.Quote(unit.KeywordLocation),
                    OutputFormatCaseTree.Quote(unit.AbsoluteKeywordLocation),
                    OutputFormatCaseTree.Quote(unit.InstanceLocation)))
                .OrderBy(unit => unit, StringComparer.Ordinal));
        Assert.All(result.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));

        // The two-argument call gives Basic output and collects no annotations, so these members always have these values.
        Assert.Equal(OutputFormat.Basic, result.OutputFormat);
        Assert.False(result.AnnotationsCollected);
        Assert.Empty(result.Annotations);
        Assert.Null(result.GetExamples(string.Empty));
        Assert.All(result.Errors, unit =>
        {
            Assert.False(unit.Valid);
            Assert.Null(unit.Annotation);
            Assert.Empty(unit.Errors);
            Assert.Empty(unit.Annotations);
        });
    }

    // Every case, in each format.

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Verbose_output_of_each_case_is_its_expected_tree(string caseId)
    {
        Case testCase = Find(caseId);

        AssertMatches(testCase.FileStem + "-verbose.json", () => EvaluateCase(testCase, OutputFormat.Verbose));
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Detailed_output_of_each_case_is_its_expected_tree(string caseId)
    {
        Case testCase = Find(caseId);

        AssertMatches(testCase.FileStem + "-detailed.json", () => EvaluateCase(testCase, OutputFormat.Detailed));
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Basic_output_from_the_overload_of_each_case_has_its_expected_errors_and_annotations(string caseId)
    {
        Case testCase = Find(caseId);

        AssertMatches(testCase.FileStem + "-basic.json", () => EvaluateCase(testCase, OutputFormat.Basic));
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void The_two_argument_evaluate_gives_the_basic_errors_of_each_case_and_collects_no_annotations(string caseId)
    {
        Case testCase = Find(caseId);

        EvaluationResult result = CaseValidator(testCase).Evaluate(CaseSchemaUri, Parse(testCase.Instance));

        AssertTwoArgumentResultMatches(testCase.FileStem + "-basic.json", result);
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Flag_output_of_each_case_has_the_expected_valid_and_no_units(string caseId)
    {
        Case testCase = Find(caseId);
        using JsonDocument expected = JsonDocument.Parse(ReadExpected(testCase.FileStem + "-verbose.json"));

        EvaluationResult result = EvaluateCase(testCase, OutputFormat.Flag);

        // Valid is the same in all four formats. Flag has no units and collects nothing.
        Assert.Equal(expected.RootElement.GetProperty("valid").GetBoolean(), result.Valid);
        Assert.Equal(OutputFormat.Flag, result.OutputFormat);
        Assert.False(result.AnnotationsCollected);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Annotations);
        Assert.Null(result.GetExamples(string.Empty));
    }

    [Theory]
    [MemberData(nameof(CaseIdsAndCollectingFormats))]
    public void Get_examples_at_the_root_of_each_case_is_the_same_in_every_collecting_format(string caseId, OutputFormat format)
    {
        Case testCase = Find(caseId);

        EvaluationResult result = EvaluateCase(testCase, format);

        // The overload with Basic, Detailed or Verbose collects annotations, and GetExamples gives the same array for all three.
        Assert.Equal(format, result.OutputFormat);
        Assert.True(result.AnnotationsCollected);
        JsonElement? examples = result.GetExamples(string.Empty);
        if (testCase.Examples is null)
        {
            Assert.Null(examples);
            return;
        }

        Assert.NotNull(examples);
        Assert.Equal(JsonValueKind.Array, examples.Value.ValueKind);
        string actual = OutputFormatCaseTree.CanonicalJson(examples.Value);
        string[] allowed = testCase.OtherExamples is null
            ? [OutputFormatCaseTree.CanonicalJson(Parse(testCase.Examples))]
            : [OutputFormatCaseTree.CanonicalJson(Parse(testCase.Examples)), OutputFormatCaseTree.CanonicalJson(Parse(testCase.OtherExamples))];
        Assert.Contains(actual, allowed);
    }

    [Theory]
    [InlineData(OutputFormat.Basic)]
    [InlineData(OutputFormat.Detailed)]
    [InlineData(OutputFormat.Verbose)]
    public void Annotation_values_of_case_C4x_are_strict_json_with_no_comment_trailing_comma_or_whitespace(OutputFormat format)
    {
        // An annotation value is strict JSON: comments, trailing commas and whitespace are left out, the tokens are kept in order.
        EvaluationResult result = EvaluateCase(Find("C4x"), format);

        OutputUnit defaultUnit = OutputFormatCaseTree.AllUnits(result).Single(unit => unit.KeywordLocation == "/default");
        OutputUnit examplesUnit = OutputFormatCaseTree.AllUnits(result).Single(unit => unit.KeywordLocation == "/examples");
        Assert.Equal("[1,2]", defaultUnit.Annotation!.Value.GetRawText());
        Assert.Equal("[[3]]", examplesUnit.Annotation!.Value.GetRawText());
        Assert.Equal("[[3]]", result.GetExamples(string.Empty)!.Value.GetRawText());
    }

    [Theory]
    [InlineData(OutputFormat.Basic)]
    [InlineData(OutputFormat.Detailed)]
    [InlineData(OutputFormat.Verbose)]
    public void The_default_null_of_case_C10_is_a_present_json_null_and_not_a_missing_annotation(OutputFormat format)
    {
        // A JSON null value is a present JsonElement whose ValueKind is Null. A missing annotation is a null Annotation.
        EvaluationResult result = EvaluateCase(Find("C10"), format);

        OutputUnit defaultUnit = OutputFormatCaseTree.AllUnits(result).Single(unit => unit.KeywordLocation == "/default");
        Assert.True(defaultUnit.Annotation.HasValue);
        Assert.Equal(JsonValueKind.Null, defaultUnit.Annotation.Value.ValueKind);
    }

    // The polygon example, with the instance of section 12.4 of the Core standard and with a valid one.

    [Fact]
    public void Flag_output_of_the_polygon_example_is_not_valid_and_has_no_units()
    {
        EvaluationResult result = PolygonValidator().Evaluate(PolygonUri, Parse(PolygonInstance), OutputFormat.Flag);

        Assert.False(result.Valid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Annotations);
        Assert.False(result.AnnotationsCollected);
    }

    [Fact]
    public void Basic_output_from_the_overload_of_the_polygon_example_is_its_expected_list()
    {
        AssertMatches("polygon-basic.json", () => PolygonValidator().Evaluate(PolygonUri, Parse(PolygonInstance), OutputFormat.Basic));
    }

    [Fact]
    public void The_two_argument_evaluate_gives_the_basic_errors_of_the_polygon_example()
    {
        EvaluationResult result = PolygonValidator().Evaluate(PolygonUri, Parse(PolygonInstance));

        AssertTwoArgumentResultMatches("polygon-basic.json", result);
    }

    [Fact]
    public void Detailed_output_of_the_polygon_example_is_its_expected_tree()
    {
        AssertMatches("polygon-detailed.json", () => PolygonValidator().Evaluate(PolygonUri, Parse(PolygonInstance), OutputFormat.Detailed));
    }

    [Fact]
    public void Verbose_output_of_the_polygon_example_is_its_expected_tree()
    {
        AssertMatches("polygon-verbose.json", () => PolygonValidator().Evaluate(PolygonUri, Parse(PolygonInstance), OutputFormat.Verbose));
    }

    [Fact]
    public void Flag_output_of_the_polygon_schema_with_a_valid_instance_is_valid()
    {
        EvaluationResult result = PolygonValidator().Evaluate(PolygonUri, Parse(ValidPolygonInstance), OutputFormat.Flag);

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Annotations);
    }

    [Fact]
    public void Basic_output_of_the_polygon_schema_with_a_valid_instance_has_its_seven_annotations()
    {
        AssertMatches("polygon-valid-basic.json", () => PolygonValidator().Evaluate(PolygonUri, Parse(ValidPolygonInstance), OutputFormat.Basic));
    }

    [Fact]
    public void Detailed_output_of_the_polygon_schema_with_a_valid_instance_is_its_expected_tree()
    {
        AssertMatches("polygon-valid-detailed.json", () => PolygonValidator().Evaluate(PolygonUri, Parse(ValidPolygonInstance), OutputFormat.Detailed));
    }
}
