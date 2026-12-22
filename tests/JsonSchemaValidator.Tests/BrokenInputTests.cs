using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Broken input to <see cref="Validator"/> is refused, each kind with its own type of exception.
/// </summary>
public class BrokenInputTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void Options_that_are_null_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new Validator(null!));
    }

    [Fact]
    public void A_retrieval_uri_that_is_null_is_refused()
    {
        Validator validator = new();

        Assert.Throws<ArgumentNullException>(() => validator.AddSchema(null!, Parse("{}")));
        Assert.Throws<ArgumentNullException>(() => validator.AddSchema(null!, "{}"));
    }

    [Fact]
    public void Schema_text_that_is_null_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new Validator().AddSchema(SchemaUri, (string)null!));
    }

    [Theory]
    [InlineData("schema.json")]
    [InlineData("/schemas/schema.json")]
    public void A_retrieval_uri_that_is_relative_is_refused(string relativeUri)
    {
        Validator validator = new();
        Uri retrievalUri = new(relativeUri, UriKind.Relative);

        Assert.Throws<ArgumentException>(() => validator.AddSchema(retrievalUri, Parse("{}")));
        Assert.Throws<ArgumentException>(() => validator.AddSchema(retrievalUri, "{}"));
    }

    [Theory]
    [InlineData("https://example.com/schema.json#/$defs/point")]
    [InlineData("https://example.com/schema.json#")]
    public void A_retrieval_uri_that_has_a_fragment_is_refused(string uriWithFragment)
    {
        Validator validator = new();
        Uri retrievalUri = new(uriWithFragment);

        Assert.Throws<ArgumentException>(() => validator.AddSchema(retrievalUri, Parse("{}")));
        Assert.Throws<ArgumentException>(() => validator.AddSchema(retrievalUri, "{}"));
    }

    [Fact]
    public void A_second_schema_with_the_same_retrieval_uri_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");

        Assert.Throws<ArgumentException>(() => validator.AddSchema(SchemaUri, """{ "type": "string" }"""));
        Assert.Throws<ArgumentException>(() => validator.AddSchema(SchemaUri, Parse("true")));
    }

    [Fact]
    public void A_schema_that_is_a_json_element_with_no_value_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new Validator().AddSchema(SchemaUri, default(JsonElement)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"type\": ")]
    [InlineData("{ 'type': 'string' }")]
    [InlineData("not json")]
    public void Schema_text_that_is_not_json_is_refused(string schemaText)
    {
        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => new Validator().AddSchema(SchemaUri, schemaText));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Empty(exception.Errors);
        Assert.IsAssignableFrom<JsonException>(exception.InnerException);
    }

    [Fact]
    public void Schema_text_that_holds_half_of_a_surrogate_pair_is_refused()
    {
        string schemaText = "{ \"title\": \"" + '\uD800' + "\" }";

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => new Validator().AddSchema(SchemaUri, schemaText));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Empty(exception.Errors);
        Assert.IsAssignableFrom<ArgumentException>(exception.InnerException);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("\"type\"")]
    [InlineData("[]")]
    public void A_schema_that_is_not_an_object_or_a_boolean_is_refused(string schemaText)
    {
        InvalidSchemaException fromText = Assert.Throws<InvalidSchemaException>(() => new Validator().AddSchema(SchemaUri, schemaText));
        InvalidSchemaException fromElement = Assert.Throws<InvalidSchemaException>(() => new Validator().AddSchema(SchemaUri, Parse(schemaText)));

        Assert.Equal(SchemaUri, fromText.RetrievalUri);
        Assert.Equal(SchemaUri, fromElement.RetrievalUri);
        Assert.Empty(fromText.Errors);
        Assert.Null(fromText.InnerException);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("true")]
    [InlineData("false")]
    public void A_schema_that_is_an_object_or_a_boolean_is_accepted(string schemaText)
    {
        new Validator().AddSchema(SchemaUri, schemaText);
        new Validator().AddSchema(SchemaUri, Parse(schemaText));
    }

    [Theory]
    [InlineData(65)]
    [InlineData(1000)]
    public void Schema_text_that_is_nested_deeper_than_64_levels_is_accepted_like_the_same_schema_as_a_json_element(int levels)
    {
        // { "not": { "not": ... { "not": {} } ... } }, with the given number of objects inside each other.
        string schemaText = string.Concat(Enumerable.Repeat("{\"not\":", levels - 1)) + "{}" + new string('}', levels - 1);
        using JsonDocument document = JsonDocument.Parse(schemaText, new JsonDocumentOptions { MaxDepth = levels });

        new Validator().AddSchema(SchemaUri, schemaText);
        new Validator().AddSchema(SchemaUri, document.RootElement);
    }

    [Theory]
    [InlineData("{ \"type\": \"string\", }")]
    [InlineData("{ /* a comment */ \"type\": \"string\" }")]
    public void Schema_text_with_a_trailing_comma_or_a_comment_is_refused(string schemaText)
    {
        Assert.Throws<InvalidSchemaException>(() => new Validator().AddSchema(SchemaUri, schemaText));
    }

    [Fact]
    public void A_schema_uri_that_is_null_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");

        Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1")));
    }

    [Fact]
    public void A_schema_uri_that_is_relative_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");

        Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("schema.json", UriKind.Relative), Parse("1")));
    }

    [Fact]
    public void An_instance_that_is_a_json_element_with_no_value_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");

        Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default));
    }

    [Fact]
    public void A_schema_added_after_evaluate_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");
        validator.Evaluate(SchemaUri, Parse("1"));

        Assert.Throws<InvalidOperationException>(() => validator.AddSchema(new Uri("https://example.com/other.json"), "{}"));
    }

    [Fact]
    public void A_call_to_evaluate_that_is_refused_for_its_arguments_does_not_stop_schemas_being_added()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");
        Assert.Throws<ArgumentNullException>(() => validator.Evaluate(null!, Parse("1")));
        Assert.Throws<ArgumentException>(() => validator.Evaluate(new Uri("schema.json", UriKind.Relative), Parse("1")));
        Assert.Throws<ArgumentException>(() => validator.Evaluate(SchemaUri, default));

        validator.AddSchema(new Uri("https://example.com/other.json"), "{}");
    }

    [Fact]
    public void A_schema_uri_that_names_no_schema_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, "{}");
        Uri missing = new("https://example.com/missing.json");

        UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(missing, Parse("1")));

        Assert.Equal("https://example.com/missing.json", exception.Reference);
        Assert.Null(exception.AbsoluteKeywordLocation);
    }

    [Fact]
    public void A_reference_to_a_schema_that_was_not_added_is_refused_whatever_the_instance_is()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, """{ "properties": { "point": { "$ref": "point.json" } } }""");

        // The instance has no "point", so evaluation never reaches the reference. It is refused all the same.
        UnresolvableReferenceException exception = Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("{}")));

        Assert.Equal("https://example.com/point.json", exception.Reference);
        Assert.Equal("https://example.com/schema.json#/properties/point/$ref", exception.AbsoluteKeywordLocation);
    }

    [Fact]
    public void A_schema_that_is_not_valid_against_its_meta_schema_is_refused()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, """{ "$schema": "https://json-schema.org/draft/2020-12/schema", "type": 5 }""");

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));

        Assert.Equal(SchemaUri, exception.RetrievalUri);
        Assert.Contains(exception.Errors, unit => unit.InstanceLocation == "/type");
    }

    [Fact]
    public void Two_different_schemas_that_claim_the_same_uri_are_refused()
    {
        Validator validator = new();
        validator.AddSchema(new Uri("https://example.com/first.json"), """{ "$id": "https://example.com/shared.json" }""");
        Uri second = new("https://example.com/second.json");
        validator.AddSchema(second, """{ "$id": "https://example.com/shared.json", "type": "string" }""");

        InvalidSchemaException exception = Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(second, Parse("1")));

        Assert.Equal(second, exception.RetrievalUri);
        Assert.Empty(exception.Errors);
    }
}
