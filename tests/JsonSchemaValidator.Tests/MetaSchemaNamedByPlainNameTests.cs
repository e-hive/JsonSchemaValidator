using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// A <c>$schema</c> that names a built-in meta-schema by a plain name of its root, and the comparison of a <c>$schema</c> in a
/// subschema. The dialect, the vocabularies, and whether the dialect's own meta-schema applies all come from the resource the
/// <c>$schema</c> names, however its root is named. The value in a subschema is compared as the <c>$schema</c> of a document root
/// is.
/// </summary>
public class MetaSchemaNamedByPlainNameTests
{
    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft07 = "http://json-schema.org/draft-07/schema#";

    // Its dot segments give draft-07 only when the percent-encoding is decoded before any of them is removed.
    private const string MixedDotSegments = "http://json-schema.org/x/%2E%2E/../draft-07/schema";

    private static readonly Uri SchemaUri = new("https://example.org/s");

    /// <summary>Every built-in 2020-12 meta-schema that is not the dialect's own. The root of each has <c>"$dynamicAnchor": "meta"</c>.</summary>
    public static TheoryData<string> VocabularyMetaSchemas => new()
    {
        "applicator", "content", "core", "format-annotation", "format-assertion", "meta-data", "unevaluated", "validation",
    };

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson, SchemaRuleBypassOptions options = SchemaRuleBypassOptions.None)
    {
        Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = options });
        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static IEnumerable<string[]> Orders(string[] items)
    {
        if (items.Length < 2)
        {
            return [items];
        }

        return items.SelectMany((first, index) =>
            Orders([.. items[..index], .. items[(index + 1)..]]).Select(rest => (string[])[first, .. rest]));
    }

    private static string[] KeywordLocations(EvaluationResult result)
    {
        return result.Errors.Select(unit => unit.KeywordLocation).Order(StringComparer.Ordinal).ToArray();
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#meta")]
    [InlineData("#%6Deta")]
    public void Dependencies_applies_however_the_root_of_the_dialect_meta_schema_is_named(string fragment)
    {
        string[] members = [$"\"$schema\": \"{Draft202012}{fragment}\"", "\"dependencies\": { \"a\": [ \"b\" ] }", "\"title\": \"t\""];
        foreach (string[] order in Orders(members))
        {
            string schemaText = $"{{ {string.Join(", ", order)} }}";

            Assert.Equal(["/dependencies"], KeywordLocations(Evaluate(schemaText, """{ "a": 1 }""")));
            Assert.True(Evaluate(schemaText, """{ "a": 1, "b": 1 }""").Valid);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("#meta")]
    public void An_identifier_in_definitions_is_found_however_the_root_of_the_dialect_meta_schema_is_named(string fragment)
    {
        string[] members = [$"\"$schema\": \"{Draft202012}{fragment}\"", "\"$ref\": \"k\"", "\"definitions\": { \"k\": { \"$id\": \"k\", \"type\": \"string\" } }"];
        foreach (string[] order in Orders(members))
        {
            string schemaText = $"{{ {string.Join(", ", order)} }}";

            Assert.Equal(["/$ref", "/$ref/type"], KeywordLocations(Evaluate(schemaText, "1")));
            Assert.True(Evaluate(schemaText, "\"x\"").Valid);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("#meta")]
    public void A_schema_keyword_in_a_subschema_is_ignored_however_the_root_of_the_dialect_meta_schema_is_named(string fragment)
    {
        string[] members = [$"\"$schema\": \"{Draft202012}{fragment}\"", "\"type\": \"string\"", "\"title\": \"t\""];
        foreach (string[] order in Orders(members))
        {
            string schemaText = $$"""{ "$schema": "{{Draft202012}}", "properties": { "p": { {{string.Join(", ", order)}} } } }""";

            InvalidSchemaException refused = Assert.Throws<InvalidSchemaException>(() => Evaluate(schemaText, "{}"));
            Assert.EndsWith("set SchemaRuleBypassOptions.SchemaKeywordInSubschema.", refused.Message, StringComparison.Ordinal);
            Assert.Equal(
                ["/properties", "/properties/p/type"],
                KeywordLocations(Evaluate(schemaText, """{ "p": 1 }""", SchemaRuleBypassOptions.SchemaKeywordInSubschema)));
        }
    }

    [Fact]
    public void An_embedded_resource_that_names_the_root_by_its_plain_name_has_the_dialect_meta_schema()
    {
        // The resource around it has a custom meta-schema, under which dependencies does not apply.
        const string Meta = """{ "$schema": "https://json-schema.org/draft/2020-12/schema" }""";
        const string Schema = """
            {
              "$schema": "https://example.org/m",
              "dependencies": { "a": [ "c" ] },
              "$ref": "e",
              "$defs": { "e": { "$id": "e", "$schema": "https://json-schema.org/draft/2020-12/schema#meta", "dependencies": { "a": [ "b" ] } } }
            }
            """;
        foreach (string[] order in Orders(["https://example.org/m", "https://example.org/s"]))
        {
            Validator validator = new();
            foreach (string uri in order)
            {
                validator.AddSchema(new Uri(uri), uri == "https://example.org/m" ? Meta : Schema);
            }

            Assert.Equal(["/$ref", "/$ref/dependencies"], KeywordLocations(validator.Evaluate(SchemaUri, Parse("""{ "a": 1 }"""))));
        }
    }

    [Fact]
    public void A_custom_meta_schema_that_names_the_root_by_its_plain_name_is_still_a_custom_meta_schema()
    {
        foreach (string[] order in Orders(["https://example.org/m", "https://example.org/s"]))
        {
            Validator validator = new();
            foreach (string uri in order)
            {
                validator.AddSchema(new Uri(uri), uri == "https://example.org/m"
                    ? """{ "$schema": "https://json-schema.org/draft/2020-12/schema#meta" }"""
                    : """{ "$schema": "https://example.org/m", "dependencies": { "a": [ "b" ] } }""");
            }

            Assert.True(validator.Evaluate(SchemaUri, Parse("""{ "a": 1 }""")).Valid);
        }
    }

    [Theory]
    [MemberData(nameof(VocabularyMetaSchemas))]
    public void The_meta_schema_of_a_vocabulary_is_not_the_dialect_meta_schema_with_or_without_its_plain_name(string name)
    {
        foreach (string fragment in new[] { "", "#meta" })
        {
            string metaSchema = $"https://json-schema.org/draft/2020-12/meta/{name}{fragment}";
            string subschema = $$"""{ "$schema": "{{Draft202012}}", "properties": { "p": { "$schema": "{{metaSchema}}" } } }""";

            Assert.True(Evaluate($$"""{ "$schema": "{{metaSchema}}", "dependencies": { "a": [ "b" ] } }""", """{ "a": 1 }""").Valid);
            Assert.Throws<InvalidSchemaException>(() => Evaluate(subschema, "{}", SchemaRuleBypassOptions.SchemaKeywordInSubschema));
        }
    }

    [Theory]
    [InlineData(Draft202012 + "#/properties/definitions")]
    [InlineData(Draft202012 + "#/$vocabulary")]
    [InlineData(Draft202012 + "#nothing")]
    [InlineData(Draft201909 + "#meta")]
    [InlineData("http://json-schema.org/draft-07/schema#meta")]
    [InlineData("http://json-schema.org/draft-07/schema#/definitions/nonNegativeInteger")]
    public void A_fragment_that_does_not_name_the_root_is_refused(string metaSchema)
    {
        // A JSON Pointer that names a schema or an object is not the root of a resource. A name nothing has names nothing.
        Type expected = metaSchema.Contains("#/", StringComparison.Ordinal) ? typeof(InvalidSchemaException) : typeof(UnresolvableReferenceException);
        foreach (string[] order in Orders([$"\"$schema\": \"{metaSchema}\"", "\"dependencies\": { \"a\": [ \"b\" ] }", "\"title\": \"t\""]))
        {
            Assert.Throws(expected, () => Evaluate($"{{ {string.Join(", ", order)} }}", """{ "a": 1 }"""));
        }

        string outer = metaSchema[..metaSchema.IndexOf('#', StringComparison.Ordinal)];
        string subschema = $$"""{ "$schema": "{{outer}}", "properties": { "p": { "$schema": "{{metaSchema}}" } } }""";
        InvalidSchemaException refused = Assert.Throws<InvalidSchemaException>(() => Evaluate(subschema, "{}", SchemaRuleBypassOptions.SchemaKeywordInSubschema));
        Assert.DoesNotContain("SchemaRuleBypassOptions", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SchemaRuleBypassOptions.None)]
    [InlineData(SchemaRuleBypassOptions.SchemaKeywordInSubschema)]
    [InlineData(SchemaRuleBypassOptions.All)]
    public void A_value_in_a_subschema_that_names_no_dialect_at_a_document_root_is_refused(SchemaRuleBypassOptions options)
    {
        string schemaText = $$"""{ "$schema": "{{Draft07}}", "properties": { "p": { "$schema": "{{MixedDotSegments}}", "type": "string" } } }""";

        InvalidSchemaException refused = Assert.Throws<InvalidSchemaException>(() => Evaluate(schemaText, "{}", options));

        Assert.DoesNotContain("SchemaRuleBypassOptions", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_value_at_a_document_root_names_nothing()
    {
        string schemaText = $$"""{ "$schema": "{{MixedDotSegments}}", "type": "string" }""";

        Assert.Throws<InvalidSchemaException>(() => Evaluate(schemaText, "{}"));
        UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(
            () => Evaluate(schemaText, "{}", SchemaRuleBypassOptions.SchemaUriNotNormalized));
        Assert.Equal("http://json-schema.org/x/draft-07/schema", exception.Reference);
    }

    [Theory]
    [InlineData("HTTP://json-schema.org:80/x/../draft-07/schema")]
    [InlineData("http://json-schema.org/x/%2E%2E/draft-07/schema#")]
    public void A_value_that_names_the_dialect_at_a_document_root_is_ignored_in_a_subschema(string metaSchema)
    {
        string root = $$"""{ "$schema": "{{metaSchema}}", "type": "string" }""";
        string subschema = $$"""{ "$schema": "{{Draft07}}", "properties": { "p": {{root}} } }""";

        Assert.False(Evaluate(root, "1", SchemaRuleBypassOptions.SchemaUriNotNormalized).Valid);
        Assert.False(Evaluate(subschema, """{ "p": 1 }""", SchemaRuleBypassOptions.SchemaKeywordInSubschema).Valid);
    }
}
