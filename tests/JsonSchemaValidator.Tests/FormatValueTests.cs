using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The type of the value of <c>format</c>. Section 7.2 of the JSON Schema Validation standard: "The value of this keyword is called
/// a format attribute. It MUST be a string." Where <c>format</c> is a keyword in effect,
/// another value is refused for every value of <see cref="ValidatorOptions.AssertFormat"/>.
/// </summary>
public class FormatValueTests
{
    private const string Meta = "https://example.org/m";

    private static readonly Uri SchemaUri = new("https://example.org/s");

    private static readonly string[] ValuesThatAreNotStrings = ["17", """["date"]""", "null"];

    /// <summary>
    /// Custom meta-schemas under which <c>format</c> is a keyword in effect. None of them has a rule for the value, so only the
    /// library's own check can refuse it.
    /// </summary>
    public static TheoryData<string> MetaSchemasWithFormat => new()
    {
        MetaSchema("2019-09", "format", "true"),
        MetaSchema("2019-09", "format", "false"),
        MetaSchema("2020-12", "format-annotation", "true"),
        MetaSchema("2020-12", "format-annotation", "false"),
        MetaSchema("2020-12", "format-assertion", "true"),
        """{ "$schema": "https://json-schema.org/draft/2020-12/schema" }""",
        """{ "$schema": "https://json-schema.org/draft/2019-09/schema" }""",
        """{ "$schema": "http://json-schema.org/draft-07/schema#" }""",
        """{ "$schema": "http://json-schema.org/draft-06/schema#" }""",
        """{ "$schema": "http://json-schema.org/draft-04/schema#" }""",
        """{ "$schema": "http://json-schema.org/draft-03/schema#" }""",
    };

    public static TheoryData<string> StandardMetaSchemas => new()
    {
        "https://json-schema.org/draft/2020-12/schema",
        "https://json-schema.org/draft/2019-09/schema",
        "http://json-schema.org/draft-07/schema#",
        "http://json-schema.org/draft-06/schema#",
        "http://json-schema.org/draft-04/schema#",
        "http://json-schema.org/draft-03/schema#",
    };

    private static string MetaSchema(string version, string formatVocabulary, string listedWith)
    {
        return $$"""
            {
              "$schema": "https://json-schema.org/draft/{{version}}/schema",
              "$vocabulary": {
                "https://json-schema.org/draft/{{version}}/vocab/core": true,
                "https://json-schema.org/draft/{{version}}/vocab/{{formatVocabulary}}": {{listedWith}}
              }
            }
            """;
    }

    private static EvaluationResult Evaluate(bool? assertFormat, string metaSchemaText, string schemaText, OutputFormat outputFormat = OutputFormat.Basic)
    {
        Validator validator = new(new ValidatorOptions { AssertFormat = assertFormat });
        validator.AddSchema(new Uri(Meta), metaSchemaText);
        validator.AddSchema(SchemaUri, schemaText);
        using JsonDocument instance = JsonDocument.Parse("\"x\"");
        return validator.Evaluate(SchemaUri, instance.RootElement, outputFormat);
    }

    private static string Schema(string metaSchema, string formatValue)
    {
        return $$"""{ "$schema": "{{metaSchema}}", "format": {{formatValue}} }""";
    }

    [Theory]
    [MemberData(nameof(MetaSchemasWithFormat))]
    public void A_value_that_is_not_a_string_is_refused_for_every_value_of_the_option(string metaSchemaText)
    {
        foreach (string value in ValuesThatAreNotStrings)
        {
            foreach (bool? assertFormat in new bool?[] { null, false, true })
            {
                InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(assertFormat, metaSchemaText, Schema(Meta, value)));

                Assert.Equal(SchemaUri, exception.RetrievalUri);
                Assert.Contains("'/format'", exception.Message, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void A_standard_meta_schema_refuses_such_a_value_for_every_value_of_the_option(string metaSchema)
    {
        foreach (string value in ValuesThatAreNotStrings)
        {
            foreach (bool? assertFormat in new bool?[] { null, false, true })
            {
                InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(assertFormat, "{}", Schema(metaSchema, value)));

                Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/format");
            }
        }
    }

    [Theory]
    [InlineData("2020-12")]
    [InlineData("2019-09")]
    public void A_format_that_no_vocabulary_in_effect_defines_is_not_checked(string version)
    {
        string metaSchemaText = MetaSchema(version, "validation", "true");
        foreach (string value in ValuesThatAreNotStrings)
        {
            foreach (bool? assertFormat in new bool?[] { null, false, true })
            {
                EvaluationResult result = Evaluate(assertFormat, metaSchemaText, Schema(Meta, value));

                Assert.True(result.Valid);

                // An unknown keyword is an annotation in 2020-12, and is ignored in 2019-09.
                string[] annotations = result.Annotations.Where(unit => unit.KeywordLocation == "/format").Select(unit => unit.Annotation!.Value.GetRawText()).ToArray();
                Assert.Equal(version == "2020-12" ? [value] : [], annotations);
            }
        }
    }

    [Theory]
    [InlineData("https://json-schema.org/draft/2020-12/schema")]
    [InlineData("https://json-schema.org/draft/2019-09/schema")]
    [InlineData("http://json-schema.org/draft-07/schema#")]
    [InlineData("http://json-schema.org/draft-03/schema#")]
    public void A_schema_reached_only_by_a_pointer_into_an_unknown_keyword_is_checked_too(string metaSchema)
    {
        string schemaText = $$"""{ "$schema": "{{metaSchema}}", "$ref": "#/extra", "extra": { "format": 17 } }""";
        foreach (bool? assertFormat in new bool?[] { null, false, true })
        {
            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => Evaluate(assertFormat, "{}", schemaText));

            Assert.Contains("'/extra/format'", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_format_beside_a_reference_in_draft_07_is_ignored_and_not_checked()
    {
        const string Draft07MetaSchema = """{ "$schema": "http://json-schema.org/draft-07/schema#" }""";
        const string SchemaText = """{ "$schema": "https://example.org/m", "$ref": "#/definitions/a", "format": 17, "definitions": { "a": {} } }""";
        foreach (bool? assertFormat in new bool?[] { null, false, true })
        {
            Assert.True(Evaluate(assertFormat, Draft07MetaSchema, SchemaText).Valid);
        }
    }
}
