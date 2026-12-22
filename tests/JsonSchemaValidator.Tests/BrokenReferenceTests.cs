using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// References that name nothing, and schemas that break the rules for identifiers and references in sections 8.1
/// and 8.2 of the JSON Schema Core standard for 2020-12. Each exception is checked for more than one instance,
/// because the library checks every schema that can be reached before it looks at the instance, so these exceptions
/// do not depend on the instance.
/// </summary>
public class BrokenReferenceTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    // The first instance reaches the property "a". The others never reach anything under "properties".
    private static readonly string[] Instances = [ """{ "a": { "b": 1 } }""", "5", "\"text\"", "null" ];

    private const string MetaSchemaUri = "https://json-schema.org/draft/2020-12/schema";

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

    /// <summary>
    /// Asserts that each instance makes <see cref="Validator.Evaluate"/> throw
    /// <see cref="UnresolvableReferenceException"/> with the given reference and keyword location. A new validator is
    /// made for each instance, so that no instance depends on an earlier call.
    /// </summary>
    private static void AssertUnresolvable(
        (string RetrievalUri, string SchemaText)[] documents,
        string schemaUri,
        string expectedReference,
        string? expectedAbsoluteKeywordLocation,
        params string[] instances)
    {
        Assert.NotEmpty(instances);
        foreach (string instanceJson in instances)
        {
            Validator validator = NewValidator(documents);

            UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(
                () => validator.Evaluate(new Uri(schemaUri), Parse(instanceJson)));

            Assert.Equal(expectedReference, exception.Reference);
            Assert.Equal(expectedAbsoluteKeywordLocation, exception.AbsoluteKeywordLocation);
            Assert.False(string.IsNullOrEmpty(exception.Message));
        }
    }

    /// <summary>
    /// Asserts that each instance makes <see cref="Validator.Evaluate"/> throw <see cref="InvalidSchemaException"/>
    /// with the given retrieval URI, and returns the last exception for more checks.
    /// </summary>
    private static InvalidSchemaException AssertInvalidSchema(
        (string RetrievalUri, string SchemaText)[] documents,
        string schemaUri,
        string expectedRetrievalUri,
        params string[] instances)
    {
        Assert.NotEmpty(instances);
        InvalidSchemaException? last = null;
        foreach (string instanceJson in instances)
        {
            Validator validator = NewValidator(documents);

            InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(
                () => validator.Evaluate(new Uri(schemaUri), Parse(instanceJson)));

            Assert.Equal(new Uri(expectedRetrievalUri), exception.RetrievalUri);
            Assert.NotNull(exception.Errors);
            Assert.False(string.IsNullOrEmpty(exception.Message));
            last = exception;
        }

        return last!;
    }

    // UnresolvableReferenceException for a reference keyword or $schema that names nothing.

    [Theory]
    [InlineData("""{ "properties": { "a": { "$ref": "missing.json" } } }""", "https://example.com/missing.json", Base + "#/properties/a/$ref")]
    [InlineData("""{ "properties": { "a": { "$ref": "/folder/missing.json" } } }""", "https://example.com/folder/missing.json", Base + "#/properties/a/$ref")]
    [InlineData("""{ "properties": { "a": { "$ref": "#/$defs/nothing" } } }""", Base + "#/$defs/nothing", Base + "#/properties/a/$ref")]
    [InlineData("""{ "$defs": { "b": {} }, "properties": { "a": { "$ref": "#/$defs/b/properties/c" } } }""", Base + "#/$defs/b/properties/c", Base + "#/properties/a/$ref")]
    [InlineData("""{ "properties": { "a": { "$ref": "#nothing" } } }""", Base + "#nothing", Base + "#/properties/a/$ref")]
    [InlineData("""{ "$defs": { "b": { "$anchor": "something" } }, "properties": { "a": { "$ref": "#nothing" } } }""", Base + "#nothing", Base + "#/properties/a/$ref")]
    [InlineData("""{ "properties": { "a": { "$dynamicRef": "#nothing" } } }""", Base + "#nothing", Base + "#/properties/a/$dynamicRef")]
    [InlineData("""{ "properties": { "a": { "$dynamicRef": "#/$defs/nothing" } } }""", Base + "#/$defs/nothing", Base + "#/properties/a/$dynamicRef")]
    [InlineData("""{ "properties": { "a": { "$dynamicRef": "missing.json" } } }""", "https://example.com/missing.json", Base + "#/properties/a/$dynamicRef")]
    [InlineData("""{ "$schema": "https://example.com/meta/missing", "type": "string" }""", "https://example.com/meta/missing", Base + "#/$schema")]
    public void A_reference_in_the_schema_that_names_nothing_throws_for_every_instance(string schemaText, string expectedReference, string expectedAbsoluteKeywordLocation)
    {
        AssertUnresolvable([ (Base, schemaText) ], Base, expectedReference, expectedAbsoluteKeywordLocation, Instances);
    }

    [Theory]
    [InlineData("https://json-schema.org/draft-07/schema#")]
    [InlineData("http://json-schema.org/draft/2020-12/schema")]
    [InlineData("http://json-schema.org/schema#")]
    public void The_message_for_a_schema_keyword_that_names_nothing_lists_the_built_in_meta_schemas(string metaSchemaUri)
    {
        string schemaText = $$"""{ "$schema": "{{metaSchemaUri}}", "type": "string" }""";
        AssertUnresolvable([ (Base, schemaText) ], Base, metaSchemaUri, Base + "#/$schema", Instances);

        string message = Assert.Throws<UnresolvableReferenceException>(
            () => NewValidator((Base, schemaText)).Evaluate(SchemaUri, Parse("1"))).Message;

        // Newest dialect first. The four older URIs are listed with no fragment. A schema may name them with or without the "#".
        string[] builtInUris =
        [
            "'https://json-schema.org/draft/2020-12/schema'",
            "'https://json-schema.org/draft/2019-09/schema'",
            "'http://json-schema.org/draft-07/schema'",
            "'http://json-schema.org/draft-06/schema'",
            "'http://json-schema.org/draft-04/schema'",
            "'http://json-schema.org/draft-03/schema'",
        ];
        int[] places = builtInUris.Select(uri => message.IndexOf(uri, StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
        Assert.Contains($"'{metaSchemaUri}'", message, StringComparison.Ordinal);
        Assert.Contains("AddSchema", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$ref")]
    [InlineData("$dynamicRef")]
    public void The_message_for_a_reference_keyword_that_names_nothing_does_not_list_the_meta_schemas(string keyword)
    {
        string schemaText = $$"""{ "properties": { "a": { "{{keyword}}": "missing.json" } } }""";

        string message = Assert.Throws<UnresolvableReferenceException>(
            () => NewValidator((Base, schemaText)).Evaluate(SchemaUri, Parse("1"))).Message;

        Assert.Equal(
            $"The {keyword} at 'https://example.com/schema.json#/properties/a/{keyword}' names 'https://example.com/missing.json', and no schema that was added has that URI.",
            message);
    }

    [Fact]
    public void A_reference_in_an_embedded_resource_is_resolved_against_its_id_and_located_in_that_resource()
    {
        // The reference "missing.json" sits in the resource https://example.com/folder/a.json.
        // Section 8.2.1 of the Core standard: a relative reference resolves against the base URI of its resource.
        const string schemaText = """
            {
              "$defs": { "a": { "$id": "folder/a.json", "$ref": "missing.json" } },
              "properties": { "a": { "$ref": "folder/a.json" } }
            }
            """;

        AssertUnresolvable(
            [ (Base, schemaText) ],
            Base,
            "https://example.com/folder/missing.json",
            "https://example.com/folder/a.json#/$ref",
            Instances);
    }

    [Fact]
    public void A_json_pointer_that_names_nothing_in_another_added_document_throws()
    {
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "other.json#/$defs/nothing" } } }"""),
            ("https://example.com/other.json", """{ "$defs": { "something": {} } }"""),
        ];

        AssertUnresolvable(documents, Base, "https://example.com/other.json#/$defs/nothing", Base + "#/properties/a/$ref", Instances);
    }

    [Fact]
    public void An_anchor_that_names_nothing_in_another_added_document_throws()
    {
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "other.json#nothing" } } }"""),
            ("https://example.com/other.json", """{ "$defs": { "something": { "$anchor": "something" } } }"""),
        ];

        AssertUnresolvable(documents, Base, "https://example.com/other.json#nothing", Base + "#/properties/a/$ref", Instances);
    }

    [Fact]
    public void A_reference_that_names_nothing_in_a_document_reached_through_another_reference_throws()
    {
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "middle.json" } } }"""),
            ("https://example.com/middle.json", """{ "properties": { "b": { "$ref": "missing.json" } } }"""),
        ];

        AssertUnresolvable(
            documents,
            Base,
            "https://example.com/missing.json",
            "https://example.com/middle.json#/properties/b/$ref",
            """{ "a": { "b": 1 } }""", """{ "a": 5 }""", "5", "null");
    }

    [Fact]
    public void A_reference_that_names_nothing_behind_an_any_of_branch_that_is_never_needed_throws()
    {
        // The first branch of anyOf is true, so evaluation never needs the second one.
        // The exception still does not depend on the instance.
        const string schemaText = """
            {
              "$defs": { "d": { "$ref": "#/$defs/nothing" } },
              "anyOf": [ true, { "$ref": "#/$defs/d" } ]
            }
            """;

        AssertUnresolvable([ (Base, schemaText) ], Base, Base + "#/$defs/nothing", Base + "#/$defs/d/$ref", Instances);
    }

    [Fact]
    public void A_meta_schema_named_by_schema_in_a_document_reached_through_a_reference_that_was_not_added_throws()
    {
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "other.json" } } }"""),
            ("https://example.com/other.json", """{ "$schema": "https://example.com/meta/missing" }"""),
        ];

        AssertUnresolvable(documents, Base, "https://example.com/meta/missing", "https://example.com/other.json#/$schema", Instances);
    }

    // UnresolvableReferenceException for a schemaUri that names nothing.

    [Theory]
    [InlineData("https://example.com/other.json")]
    [InlineData("https://example.com/schema.json#/$defs/nothing")]
    [InlineData("https://example.com/schema.json#nothing")]
    public void A_schema_uri_that_names_nothing_throws_with_no_keyword_location(string schemaUri)
    {
        AssertUnresolvable(
            [ (Base, """{ "$defs": { "a": { "$anchor": "something" } }, "properties": {} }""") ],
            schemaUri,
            schemaUri,
            null,
            Instances);
    }

    // A reference that names nothing in a document that the schema never reaches.

    [Fact]
    public void A_reference_that_names_nothing_in_a_document_that_is_not_reachable_does_not_throw()
    {
        Validator validator = NewValidator(
            (Base, """{ "type": "string" }"""),
            ("https://example.com/broken.json", """{ "$ref": "missing.json", "properties": { "a": { "$ref": "#nothing" } } }"""));

        Assert.True(validator.Evaluate(SchemaUri, Parse("\"text\"")).Valid);
        Assert.False(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    // InvalidSchemaException: two different schemas claim the same URI.

    [Fact]
    public void Two_documents_with_the_same_id_throw_for_the_document_added_later()
    {
        const string first = "https://example.com/first.json";
        const string second = "https://example.com/second.json";
        const string firstText = """{ "$id": "https://example.com/shared.json", "type": "string" }""";
        const string secondText = """{ "$id": "https://example.com/shared.json", "type": "integer" }""";

        InvalidSchemaException exception = AssertInvalidSchema([ (first, firstText), (second, secondText) ], "https://example.com/shared.json", second, Instances);
        Assert.Empty(exception.Errors);

        exception = AssertInvalidSchema([ (second, secondText), (first, firstText) ], "https://example.com/shared.json", first, Instances);
        Assert.Empty(exception.Errors);
    }

    [Fact]
    public void A_document_whose_id_is_the_retrieval_uri_of_another_document_throws_for_the_document_added_later()
    {
        const string first = "https://example.com/first.json";
        const string second = "https://example.com/second.json";

        InvalidSchemaException exception = AssertInvalidSchema(
            [ (first, """{ "type": "string" }"""), (second, """{ "$id": "https://example.com/first.json", "type": "integer" }""") ],
            first,
            second,
            Instances);

        Assert.Empty(exception.Errors);
    }

    [Theory]
    [InlineData("""{ "$defs": { "a": { "$id": "https://example.com/twice.json" }, "b": { "$id": "https://example.com/twice.json" } }, "$ref": "https://example.com/twice.json" }""")]
    [InlineData("""{ "$defs": { "a": { "$id": "twice.json" }, "b": { "$id": "https://example.com/twice.json" } }, "$ref": "twice.json" }""")]
    [InlineData("""{ "$defs": { "a": { "$id": "https://example.com/schema.json" } } }""")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "same" }, "b": { "$anchor": "same" } }, "$ref": "#same" }""")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "same" }, "b": { "properties": { "c": { "$anchor": "same" } } } } }""")]
    [InlineData("""{ "$defs": { "a": { "$dynamicAnchor": "same" }, "b": { "$dynamicAnchor": "same" } } }""")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "same" }, "b": { "$dynamicAnchor": "same" } } }""")]
    [InlineData("""{ "$anchor": "same", "$defs": { "a": { "$dynamicAnchor": "same" } } }""")]
    [InlineData("""{ "$defs": { "inner": { "$id": "inner.json", "$defs": { "a": { "$anchor": "same" }, "b": { "$anchor": "same" } } } } }""")]
    public void One_document_where_two_schemas_claim_the_same_uri_throws(string schemaText)
    {
        // Section 8.2.2 of the Core standard leaves the same fragment name twice in one resource undefined and lets
        // a validator raise an error. The library throws InvalidSchemaException for two schemas that claim one URI.
        InvalidSchemaException exception = AssertInvalidSchema([ (Base, schemaText) ], Base, Base, Instances);

        Assert.Empty(exception.Errors);
    }

    [Theory]
    [InlineData("""{ "$defs": { "a": { "$id": "a.json", "$anchor": "same", "type": "string" }, "b": { "$id": "b.json", "$anchor": "same", "type": "integer" } }, "$ref": "a.json#same" }""", "\"text\"", true)]
    [InlineData("""{ "$defs": { "a": { "$id": "a.json", "$anchor": "same", "type": "string" }, "b": { "$id": "b.json", "$anchor": "same", "type": "integer" } }, "$ref": "a.json#same" }""", "1", false)]
    [InlineData("""{ "$defs": { "a": { "$id": "a.json", "$anchor": "same", "type": "string" }, "b": { "$id": "b.json", "$anchor": "same", "type": "integer" } }, "$ref": "b.json#same" }""", "1", true)]
    [InlineData("""{ "$anchor": "same", "$defs": { "a": { "$id": "a.json", "$anchor": "same", "type": "string" } }, "properties": { "x": { "$ref": "a.json#same" } } }""", """{ "x": 1 }""", false)]
    [InlineData("""{ "$id": "https://example.com/schema.json", "type": "string" }""", "\"text\"", true)]
    [InlineData("""{ "$id": "https://example.com/schema.json", "type": "string" }""", "1", false)]
    [InlineData("""{ "$id": "schema.json", "type": "string" }""", "1", false)]
    public void The_same_anchor_in_two_resources_and_a_root_id_equal_to_the_retrieval_uri_are_not_a_clash(string schemaText, string instanceJson, bool expectedValid)
    {
        Validator validator = NewValidator((Base, schemaText));

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(expectedValid, result.Valid);
    }

    // InvalidSchemaException: rules for identifiers and $schema.

    [Theory]
    [InlineData("""{ "$id": "https://example.com/schema.json#part" }""")]
    [InlineData("""{ "$defs": { "a": { "$id": "https://example.com/a.json#part" } } }""")]
    [InlineData("""{ "$defs": { "a": { "$id": "a.json#/$defs/b" } } }""")]
    public void An_id_with_a_fragment_that_is_not_empty_throws(string schemaText)
    {
        // Section 8.2.1 of the Core standard: "$id" MUST NOT contain a non-empty fragment.
        AssertInvalidSchema([ (Base, schemaText) ], Base, Base, Instances);
    }

    [Fact]
    public void An_id_with_an_empty_fragment_is_allowed_and_names_the_uri_without_the_fragment()
    {
        // Section 8.2.1 of the Core standard: an empty fragment SHOULD NOT be used but is not forbidden, and the
        // absolute URI without it is the canonical URI.
        Validator validator = NewValidator(
            ("https://example.com/retrieved.json", """{ "$id": "https://example.com/canonical.json#", "type": "string" }"""));

        EvaluationResult result = validator.Evaluate(new Uri("https://example.com/canonical.json"), Parse("1"));

        Assert.False(result.Valid);
        OutputUnit unit = Assert.Single(result.Errors);
        Assert.Equal("/type", unit.KeywordLocation);
        Assert.Equal("https://example.com/canonical.json#/type", unit.AbsoluteKeywordLocation);
        Assert.True(validator.Evaluate(new Uri("https://example.com/canonical.json"), Parse("\"text\"")).Valid);
    }

    [Theory]
    [InlineData("""{ "properties": { "a": { "$schema": "https://json-schema.org/draft/2020-12/schema" } } }""")]
    [InlineData("""{ "$defs": { "a": { "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "string" } }, "$ref": "#/$defs/a" }""")]
    [InlineData("""{ "$defs": { "a": { "$id": "a.json", "properties": { "b": { "$schema": "https://json-schema.org/draft/2020-12/schema" } } } } }""")]
    public void Schema_keyword_in_a_subschema_with_no_id_throws(string schemaText)
    {
        // Section 8.1.1 of the Core standard: "$schema" MUST NOT appear in non-resource root schema objects.
        InvalidSchemaException exception = AssertInvalidSchema([ (Base, schemaText) ], Base, Base, Instances);

        Assert.Empty(exception.Errors);
    }

    [Fact]
    public void Schema_keyword_in_an_embedded_resource_with_its_own_id_is_allowed()
    {
        // Section 8.1.1 of the Core standard: "$schema" MAY be used in the root of an embedded schema resource.
        Validator validator = NewValidator(
            (Base, """{ "$defs": { "a": { "$id": "a.json", "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "string" } }, "$ref": "a.json" }"""));

        Assert.True(validator.Evaluate(SchemaUri, Parse("\"text\"")).Valid);
        Assert.False(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    // InvalidSchemaException: a document that claims a meta-schema that is built in.

    [Fact]
    public void A_document_added_at_the_uri_of_the_built_in_meta_schema_throws()
    {
        (string, string)[] documents =
        [
            (Base, """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "string" }"""),
            (MetaSchemaUri, """{ "type": "object" }"""),
        ];

        InvalidSchemaException exception = AssertInvalidSchema(documents, Base, MetaSchemaUri, Instances);

        Assert.Empty(exception.Errors);
    }

    [Theory]
    [InlineData("https://json-schema.org/draft/2020-12/schema")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/core")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/validation")]
    [InlineData("https://json-schema.org/draft/2020-12/meta/applicator")]
    public void A_document_whose_id_is_the_uri_of_a_built_in_meta_schema_throws(string builtInUri)
    {
        const string fake = "https://example.com/fake.json";
        (string, string)[] documents =
        [
            (Base, """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "type": "string" }"""),
            (fake, "{ \"$id\": \"" + builtInUri + "\", \"type\": \"object\" }"),
        ];

        InvalidSchemaException exception = AssertInvalidSchema(documents, Base, fake, Instances);

        Assert.Empty(exception.Errors);
    }

    // InvalidSchemaException: a meta-schema that requires a vocabulary the library does not have.

    private static string MetaSchemaWithUnknownVocabulary(bool required) => """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/meta/unknown-vocabulary",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true,
            "https://json-schema.org/draft/2020-12/vocab/validation": true,
            "https://example.com/vocab/unknown": REQUIRED
          },
          "$dynamicAnchor": "meta",
          "allOf": [
            { "$ref": "https://json-schema.org/draft/2020-12/meta/core" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/applicator" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/validation" }
          ]
        }
        """.Replace("REQUIRED", required ? "true" : "false", StringComparison.Ordinal);

    private const string SchemaThatUsesUnknownVocabulary = """{ "$schema": "https://example.com/meta/unknown-vocabulary", "type": "string" }""";

    [Fact]
    public void A_meta_schema_that_requires_an_unknown_vocabulary_throws_for_the_schema_that_names_it()
    {
        // Section 8.1.2 of the Core standard: for true, a validator that does not know the vocabulary MUST refuse
        // to process any schema that declares this meta-schema with "$schema".
        const string metaSchemaRetrievalUri = "https://example.com/meta/unknown-vocabulary";
        (string, string)[] documents =
        [
            (metaSchemaRetrievalUri, MetaSchemaWithUnknownVocabulary(required: true)),
            (Base, SchemaThatUsesUnknownVocabulary),
        ];

        InvalidSchemaException exception = AssertInvalidSchema(documents, Base, Base, Instances);

        Assert.Empty(exception.Errors);
    }

    [Fact]
    public void A_meta_schema_that_lists_an_unknown_vocabulary_as_optional_does_not_throw()
    {
        // Section 8.1.2 of the Core standard: for false, a validator that does not know the vocabulary SHOULD
        // proceed. The validation vocabulary is listed, so "type" applies.
        Validator validator = NewValidator(
            ("https://example.com/meta/unknown-vocabulary", MetaSchemaWithUnknownVocabulary(required: false)),
            (Base, SchemaThatUsesUnknownVocabulary));

        Assert.True(validator.Evaluate(SchemaUri, Parse("\"text\"")).Valid);
        Assert.False(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    // InvalidSchemaException: a schema that is not valid against its meta-schema.

    [Theory]
    [InlineData("""{ "type": 5 }""", "/type")]
    [InlineData("""{ "properties": { "a": { "minimum": "x" } } }""", "/properties/a/minimum")]
    [InlineData("""{ "items": { "maxLength": -1 } }""", "/items/maxLength")]
    [InlineData("""{ "$defs": { "a": { "required": "name" } } }""", "/$defs/a/required")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "1starts-with-a-digit" } } }""", "/$defs/a/$anchor")]
    [InlineData("""{ "$defs": { "a": { "$ref": 5 } } }""", "/$defs/a/$ref")]
    [InlineData("""{ "allOf": [ {}, { "type": "text" } ] }""", "/allOf/1/type")]
    public void A_schema_that_is_not_valid_against_its_meta_schema_throws_with_a_unit_at_the_bad_value(string schemaText, string expectedInstanceLocation)
    {
        InvalidSchemaException exception = AssertInvalidSchema([ (Base, schemaText) ], Base, Base, Instances);

        Assert.NotEmpty(exception.Errors);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == expectedInstanceLocation);
        Assert.All(exception.Errors, unit => Assert.False(string.IsNullOrEmpty(unit.Error)));
    }

    [Fact]
    public void A_document_reached_through_a_reference_that_is_not_valid_against_its_meta_schema_throws_for_that_document()
    {
        const string other = "https://example.com/other.json";
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "other.json" } } }"""),
            (other, """{ "type": 5 }"""),
        ];

        InvalidSchemaException exception = AssertInvalidSchema(documents, Base, other, Instances);

        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/type");
    }

    [Fact]
    public void A_pattern_that_is_not_a_regular_expression_in_a_document_reached_through_a_reference_throws_for_that_document()
    {
        const string other = "https://example.com/other.json";
        (string, string)[] documents =
        [
            (Base, """{ "properties": { "a": { "$ref": "other.json" } } }"""),
            (other, """{ "pattern": "(" }"""),
        ];

        AssertInvalidSchema(documents, Base, other, Instances);
    }

    // InvalidSchemaException: a reference loop that can never end.
    // These run in a separate process, because a library that does not find the loop would overflow the stack, and
    // a stack overflow ends a .NET process. See IsolatedEvaluation below.

    [Theory]
    [InlineData("""{ "$ref": "#" }""", "1")]
    [InlineData("""{ "$ref": "#" }""", """{ "a": { "b": 1 } }""")]
    [InlineData("""{ "allOf": [ { "$ref": "#" } ] }""", "null")]
    [InlineData("""{ "allOf": [ { "$ref": "#" } ] }""", "[ 1, 2 ]")]
    [InlineData("""{ "$defs": { "a": { "$ref": "#/$defs/b" }, "b": { "$ref": "#/$defs/a" } }, "$ref": "#/$defs/a" }""", "\"text\"")]
    [InlineData("""{ "$defs": { "a": { "$anchor": "a", "allOf": [ { "$ref": "#a" } ] } }, "properties": { "x": { "$ref": "#a" } } }""", "5")]
    public void A_reference_loop_that_can_never_end_throws_and_does_not_hang(string schemaText, string instanceJson)
    {
        IsolatedOutcome outcome = IsolatedEvaluation.Run([ (Base, schemaText) ], Base, instanceJson);

        Assert.Equal(IsolatedOutcomeKind.InvalidSchemaException, outcome.Kind);
        Assert.Equal(new Uri(Base).AbsoluteUri, outcome.RetrievalUri);
        Assert.Equal(0, outcome.ErrorCount);
    }

    [Fact]
    public void A_reference_loop_between_two_documents_throws_and_does_not_hang()
    {
        const string first = "https://example.com/first.json";
        const string second = "https://example.com/second.json";

        IsolatedOutcome outcome = IsolatedEvaluation.Run(
            [ (first, """{ "$ref": "second.json" }"""), (second, """{ "$ref": "first.json" }""") ],
            first,
            """{ "a": 1 }""");

        // Both documents hold a reference of the loop, so either is the document that holds the reference.
        Assert.Equal(IsolatedOutcomeKind.InvalidSchemaException, outcome.Kind);
        Assert.True(
            outcome.RetrievalUri == new Uri(first).AbsoluteUri || outcome.RetrievalUri == new Uri(second).AbsoluteUri,
            "RetrievalUri was " + outcome.RetrievalUri);
        Assert.Equal(0, outcome.ErrorCount);
    }

    // Identifiers inside values that are plain data.

    [Theory]
    [InlineData("""{ "const": [ { "$id": "https://example.com/same.json" }, { "$id": "https://example.com/same.json" } ] }""", """[ { "$id": "https://example.com/same.json" }, { "$id": "https://example.com/same.json" } ]""", true)]
    [InlineData("""{ "const": [ { "$id": "https://example.com/same.json" }, { "$id": "https://example.com/same.json" } ] }""", "1", false)]
    [InlineData("""{ "enum": [ { "$anchor": "same" }, { "$anchor": "same" }, { "$id": "#fragment" } ] }""", """{ "$anchor": "same" }""", true)]
    [InlineData("""{ "default": { "$id": "https://example.com/same.json" }, "examples": [ { "$id": "https://example.com/same.json" } ], "type": "string" }""", "\"text\"", true)]
    [InlineData("""{ "x-unknown": { "$id": "https://example.com/same.json", "$ref": "missing.json" }, "unknownKeyword": { "$id": "https://example.com/same.json", "$schema": "https://example.com/meta/missing" } }""", "1", true)]
    [InlineData("""{ "const": { "$ref": "missing.json", "$dynamicRef": "#nothing", "$schema": "https://example.com/meta/missing" } }""", """{ "$ref": "missing.json", "$dynamicRef": "#nothing", "$schema": "https://example.com/meta/missing" }""", true)]
    [InlineData("""{ "$id": "https://example.com/same.json", "const": { "$id": "https://example.com/same.json" } }""", "1", false)]
    public void Identifiers_and_references_inside_plain_data_are_not_identifiers_or_references(string schemaText, string instanceJson, bool expectedValid)
    {
        Validator validator = NewValidator((Base, schemaText));

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse(instanceJson));

        Assert.Equal(expectedValid, result.Valid);
    }

    [Theory]
    [InlineData("""{ "enum": [ { "$id": "https://example.com/in-enum.json", "type": "string" } ] }""", "https://example.com/in-enum.json")]
    [InlineData("""{ "const": { "$id": "https://example.com/in-const.json" } }""", "https://example.com/in-const.json")]
    [InlineData("""{ "x-unknown": { "$id": "https://example.com/in-unknown.json" } }""", "https://example.com/in-unknown.json")]
    [InlineData("""{ "enum": [ { "$anchor": "inenum" } ] }""", "https://example.com/schema.json#inenum")]
    public void An_identifier_inside_plain_data_cannot_be_used_as_the_schema_uri(string schemaText, string schemaUri)
    {
        AssertUnresolvable([ (Base, schemaText) ], schemaUri, schemaUri, null, Instances);
    }
}

/// <summary>What one isolated evaluation ended with.</summary>
internal enum IsolatedOutcomeKind
{
    Valid,
    NotValid,
    InvalidSchemaException,
    OtherException,
}

/// <summary>
/// The outcome of one isolated evaluation. <see cref="RetrievalUri"/> and <see cref="ErrorCount"/> are set only
/// for <see cref="IsolatedOutcomeKind.InvalidSchemaException"/>. <see cref="ExceptionType"/> is set only for
/// <see cref="IsolatedOutcomeKind.OtherException"/>.
/// </summary>
internal sealed record IsolatedOutcome(IsolatedOutcomeKind Kind, string? RetrievalUri, int ErrorCount, string? ExceptionType);

/// <summary>
/// Runs one evaluation in a separate process, with a time limit.
/// A library that does not detect an endless reference loop recurses until the stack overflows. A stack overflow
/// ends the .NET process and cannot be caught, so in this process it would end the whole test run. A separate
/// process keeps the test run alive. When the child process crashes or runs past the time limit, the test fails
/// with what the child process wrote.
/// The child program is built once per test run, from source written to a new folder under the temporary folder.
/// It references the library assembly the tests loaded, so it tests the same build. It uses only the public API.
/// </summary>
internal static class IsolatedEvaluation
{
    private static readonly TimeSpan BuildTimeLimit = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan RunTimeLimit = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan StreamTimeLimit = TimeSpan.FromSeconds(30);

    private static readonly string WorkingFolder = Path.Combine(Path.GetTempPath(), "JsonSchemaValidator.IsolatedEvaluation." + Guid.NewGuid().ToString("N"));

    private static readonly Lazy<string> ProgramAssemblyPath = new(BuildProgram, LazyThreadSafetyMode.ExecutionAndPublication);

    private const string ProgramSource = """
        using System.Text.Json;
        using JsonSchemaValidator;

        // args[0] is the path of a case file: the documents to add, the schema URI and the instance.
        using JsonDocument caseDocument = JsonDocument.Parse(File.ReadAllText(args[0]));
        JsonElement root = caseDocument.RootElement;

        Validator validator = new();
        foreach (JsonElement document in root.GetProperty("documents").EnumerateArray())
        {
            validator.AddSchema(new Uri(document.GetProperty("retrievalUri").GetString()!), document.GetProperty("schemaText").GetString()!);
        }

        using JsonDocument instance = JsonDocument.Parse(root.GetProperty("instance").GetString()!, new JsonDocumentOptions { MaxDepth = 1000 });
        Uri schemaUri = new(root.GetProperty("schemaUri").GetString()!);

        // The evaluation runs on a new thread with the default stack size, like a test thread.
        string outcome = "";
        Thread thread = new(() =>
        {
            try
            {
                EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement);
                outcome = result.Valid ? "Valid" : "NotValid";
            }
            catch (InvalidSchemaException exception)
            {
                outcome = "InvalidSchemaException " + exception.Errors.Count + " " + exception.RetrievalUri.AbsoluteUri;
            }
            catch (Exception exception)
            {
                outcome = "OtherException " + exception.GetType().FullName;
            }
        });
        thread.Start();
        thread.Join();
        Console.WriteLine("Outcome " + outcome);
        """;

    static IsolatedEvaluation()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteWorkingFolder();
    }

    public static IsolatedOutcome Run((string RetrievalUri, string SchemaText)[] documents, string schemaUri, string instanceJson)
    {
        string programAssemblyPath = ProgramAssemblyPath.Value;

        string caseFile = Path.Combine(WorkingFolder, "case-" + Guid.NewGuid().ToString("N") + ".json");
        using (FileStream stream = File.Create(caseFile))
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("documents");
            foreach ((string retrievalUri, string schemaText) in documents)
            {
                writer.WriteStartObject();
                writer.WriteString("retrievalUri", retrievalUri);
                writer.WriteString("schemaText", schemaText);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteString("schemaUri", schemaUri);
            writer.WriteString("instance", instanceJson);
            writer.WriteEndObject();
        }

        (int exitCode, string output, string errorOutput) = RunProcess([ "exec", programAssemblyPath, caseFile ], RunTimeLimit);
        File.Delete(caseFile);

        string? outcomeLine = output.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.StartsWith("Outcome ", StringComparison.Ordinal));
        if (exitCode != 0 || outcomeLine is null)
        {
            Assert.Fail($"The child process ended with exit code {exitCode} and no outcome. A crash here can be a stack overflow.\nOutput:\n{output}\nError output:\n{errorOutput}");
        }

        string[] parts = outcomeLine!.Split(' ', 4);
        return parts[1] switch
        {
            "Valid" => new IsolatedOutcome(IsolatedOutcomeKind.Valid, null, 0, null),
            "NotValid" => new IsolatedOutcome(IsolatedOutcomeKind.NotValid, null, 0, null),
            "InvalidSchemaException" => new IsolatedOutcome(IsolatedOutcomeKind.InvalidSchemaException, parts[3], int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture), null),
            "OtherException" => new IsolatedOutcome(IsolatedOutcomeKind.OtherException, null, 0, parts[2]),
            _ => throw new InvalidOperationException("The child process wrote an outcome this class does not know: " + outcomeLine),
        };
    }

    private static string BuildProgram()
    {
        Directory.CreateDirectory(WorkingFolder);
        string projectFolder = Path.Combine(WorkingFolder, "program");
        string outputFolder = Path.Combine(WorkingFolder, "output");
        Directory.CreateDirectory(projectFolder);

        string libraryPath = typeof(Validator).Assembly.Location;
        string targetFramework = TargetFrameworkMoniker();

        // Empty files here stop MSBuild from importing any Directory.Build or Directory.Packages file from a folder above.
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Build.props"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Build.targets"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Directory.Packages.props"), "<Project />");
        File.WriteAllText(Path.Combine(projectFolder, "Program.cs"), ProgramSource);
        File.WriteAllText(Path.Combine(projectFolder, "IsolatedEvaluationProgram.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>{targetFramework}</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <UseAppHost>false</UseAppHost>
                <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
              </PropertyGroup>
              <ItemGroup>
                <Reference Include="JsonSchemaValidator">
                  <HintPath>{System.Security.SecurityElement.Escape(libraryPath)}</HintPath>
                </Reference>
              </ItemGroup>
            </Project>
            """);

        (int exitCode, string output, string errorOutput) = RunProcess(
            [ "build", Path.Combine(projectFolder, "IsolatedEvaluationProgram.csproj"), "--configuration", "Release", "--output", outputFolder, "-nodeReuse:false", "-p:UseSharedCompilation=false" ],
            BuildTimeLimit);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"The child program did not build. Exit code {exitCode}.\nOutput:\n{output}\nError output:\n{errorOutput}");
        }

        return Path.Combine(outputFolder, "IsolatedEvaluationProgram.dll");
    }

    private static string TargetFrameworkMoniker()
    {
        // The attribute holds a name such as ".NETCoreApp,Version=v10.0". The child program uses the same version.
        string frameworkName = typeof(IsolatedEvaluation).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new InvalidOperationException("The test assembly has no TargetFrameworkAttribute.");
        string version = frameworkName[(frameworkName.IndexOf("Version=v", StringComparison.Ordinal) + "Version=v".Length)..];
        return "net" + version;
    }

    private static (int ExitCode, string Output, string ErrorOutput) RunProcess(string[] arguments, TimeSpan timeLimit)
    {
        ProcessStartInfo startInfo = new(DotnetHostPath())
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The test host can inherit MSBuild settings from the build that started it. They are removed so that the
        // child build finds its own SDK. Node reuse and the build server are off, so no process outlives the build.
        foreach (string name in startInfo.Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            startInfo.Environment.Remove(name);
        }

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("The child process did not start.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(timeLimit))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"The child process ran for more than {timeLimit.TotalSeconds} seconds and was stopped. Arguments: {string.Join(' ', arguments)}");
        }

        // A process the child started can keep the output streams open after the child ends, so the wait is limited.
        bool streamsEnded = Task.WaitAll([ outputTask, errorTask ], StreamTimeLimit);
        string output = streamsEnded ? outputTask.Result : "(the output stream did not end)";
        string errorOutput = streamsEnded ? errorTask.Result : "(the error stream did not end)";
        return (process.ExitCode, output, errorOutput);
    }

    private static string DotnetHostPath()
    {
        // The SDK sets DOTNET_HOST_PATH for the processes it starts, such as the test host.
        string? hostPath = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return string.IsNullOrEmpty(hostPath) ? "dotnet" : hostPath;
    }

    private static void DeleteWorkingFolder()
    {
        if (!Directory.Exists(WorkingFolder))
        {
            return;
        }

        try
        {
            Directory.Delete(WorkingFolder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The folder is in the temporary folder, so a failed delete loses nothing. The failure is still reported.
            Console.Error.WriteLine($"Could not delete {WorkingFolder}: {exception.Message}");
        }
    }
}
