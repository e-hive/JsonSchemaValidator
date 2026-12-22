using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Numbers and text, by the JSON Schema Validation and Core standards for 2020-12. Two numbers are equal when
/// they are mathematically equal (Core section 4.2.2). The type "integer" matches any number with a zero
/// fractional part (Validation section 6.1.1). String length counts characters as RFC 8259 defines them, which are code points
/// (Validation section 6.3.1). A pattern is not anchored (Core section 6.4).
/// </summary>
public class NumberAndTextTests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static void AssertValid(string schemaText, string instanceJson)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson);

        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    private static void AssertNotValid(string schemaText, string instanceJson)
    {
        EvaluationResult result = Evaluate(schemaText, instanceJson);

        Assert.False(result.Valid);
        Assert.NotEmpty(result.Errors);
    }

    // Equality of numbers in enum, const and uniqueItems.

    [Theory]
    [InlineData("""{ "enum": [ 1 ] }""", "1.0")]
    [InlineData("""{ "enum": [ 1.0 ] }""", "1")]
    [InlineData("""{ "const": 1 }""", "1.0")]
    [InlineData("""{ "const": 1.0 }""", "1")]
    [InlineData("""{ "const": 100 }""", "1E+2")]
    [InlineData("""{ "const": 1E+2 }""", "100")]
    [InlineData("""{ "enum": [ 100 ] }""", "1e2")]
    [InlineData("""{ "const": 0 }""", "-0")]
    [InlineData("""{ "const": -0 }""", "0")]
    [InlineData("""{ "const": 0 }""", "0.0")]
    [InlineData("""{ "enum": [ [ 1 ] ] }""", "[ 1.0 ]")]
    [InlineData("""{ "const": { "a": 1, "b": [ 1 ] } }""", """{ "b": [ 1.0 ], "a": 1.0 }""")]
    [InlineData("""{ "const": { "a": 1, "b": 2 } }""", """{ "b": 2, "a": 1 }""")]
    public void Equal_numbers_written_differently_are_equal_in_enum_and_const(string schemaText, string instanceJson)
    {
        AssertValid(schemaText, instanceJson);
    }

    [Theory]
    [InlineData("""{ "const": 1 }""", "1.5")]
    [InlineData("""{ "const": 1 }""", "\"1\"")]
    [InlineData("""{ "const": 1 }""", "true")]
    [InlineData("""{ "const": 0 }""", "false")]
    [InlineData("""{ "enum": [ [ 1 ] ] }""", "[ 1, 1 ]")]
    [InlineData("""{ "const": { "a": 1 } }""", """{ "a": 1, "b": 1 }""")]
    public void Values_that_are_not_equal_are_not_equal_in_enum_and_const(string schemaText, string instanceJson)
    {
        AssertNotValid(schemaText, instanceJson);
    }

    [Theory]
    [InlineData("[ 1, 1.0 ]")]
    [InlineData("[ 100, 1E+2 ]")]
    [InlineData("[ 0, -0 ]")]
    [InlineData("[ [ 1 ], [ 1.0 ] ]")]
    [InlineData("""[ { "a": 1 }, { "a": 1.0 } ]""")]
    [InlineData("""[ { "a": 1, "b": 2 }, { "b": 2, "a": 1 } ]""")]
    [InlineData("""[ { "a": [ 1, { "b": 2 } ] }, { "a": [ 1.0, { "b": 2.0 } ] } ]""")]
    public void Unique_items_finds_equal_values_written_differently(string instanceJson)
    {
        AssertNotValid("""{ "uniqueItems": true }""", instanceJson);
    }

    [Theory]
    [InlineData("[ 1, 1.5 ]")]
    [InlineData("""[ 1, "1" ]""")]
    [InlineData("[ 1, true ]")]
    [InlineData("[ 0, false ]")]
    [InlineData("[ [ 1 ], [ 1, 1 ] ]")]
    [InlineData("""[ { "a": 1 }, { "a": 1, "b": 1 } ]""")]
    public void Unique_items_accepts_values_that_are_not_equal(string instanceJson)
    {
        AssertValid("""{ "uniqueItems": true }""", instanceJson);
    }

    [Fact]
    public void Unique_items_accepts_two_thousand_distinct_numbers()
    {
        string instanceJson = "[" + string.Join(",", Enumerable.Range(0, 2000)) + "]";

        AssertValid("""{ "uniqueItems": true }""", instanceJson);
    }

    [Fact]
    public void Unique_items_refuses_two_thousand_distinct_numbers_with_one_duplicate_at_the_end()
    {
        string instanceJson = "[" + string.Join(",", Enumerable.Range(0, 2000)) + ",1999]";

        AssertNotValid("""{ "uniqueItems": true }""", instanceJson);
    }

    // type integer.

    [Theory]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("1e2")]
    [InlineData("1.5e1")]
    [InlineData("-0")]
    public void Type_integer_accepts_a_number_with_a_zero_fractional_part(string instanceJson)
    {
        AssertValid("""{ "type": "integer" }""", instanceJson);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("1e-1")]
    public void Type_integer_refuses_a_number_with_a_fractional_part(string instanceJson)
    {
        AssertNotValid("""{ "type": "integer" }""", instanceJson);
    }

    // multipleOf.

    [Theory]
    [InlineData("""{ "multipleOf": 0.0001 }""", "0.0075")]
    [InlineData("""{ "multipleOf": 0.01 }""", "0.07")]
    [InlineData("""{ "multipleOf": 0.5 }""", "1e308")]
    public void Multiple_of_accepts_an_exact_multiple(string schemaText, string instanceJson)
    {
        AssertValid(schemaText, instanceJson);
    }

    [Theory]
    [InlineData("""{ "multipleOf": 0.01 }""", "0.075")]
    [InlineData("""{ "multipleOf": 0.123456789 }""", "1e308")]
    public void Multiple_of_refuses_a_number_that_is_not_an_exact_multiple(string schemaText, string instanceJson)
    {
        AssertNotValid(schemaText, instanceJson);
    }

    // maximum, minimum and their exclusive forms, with numbers beyond the range or the precision of a double.

    private const string FortyDigits = "1234567890123456789012345678901234567890";

    private const string FortyDigitsOneMore = "1234567890123456789012345678901234567891";

    [Theory]
    [InlineData("""{ "maximum": 1e399 }""", "1e399")]
    [InlineData("""{ "maximum": 1e400 }""", "1e399")]
    [InlineData("""{ "exclusiveMaximum": 1e400 }""", "1e399")]
    [InlineData("""{ "minimum": 1e399 }""", "1e400")]
    [InlineData("""{ "minimum": 1e399 }""", "1e399")]
    [InlineData("""{ "exclusiveMinimum": 1e399 }""", "1e400")]
    [InlineData("""{ "maximum": -1e399 }""", "-1e400")]
    [InlineData("{ \"maximum\": " + FortyDigits + " }", FortyDigits)]
    [InlineData("{ \"exclusiveMaximum\": " + FortyDigitsOneMore + " }", FortyDigits)]
    [InlineData("{ \"minimum\": " + FortyDigits + " }", FortyDigitsOneMore)]
    [InlineData("{ \"exclusiveMinimum\": " + FortyDigits + " }", FortyDigitsOneMore)]
    public void A_limit_beyond_a_double_accepts_a_number_on_the_right_side(string schemaText, string instanceJson)
    {
        AssertValid(schemaText, instanceJson);
    }

    [Theory]
    [InlineData("""{ "maximum": 1e399 }""", "1e400")]
    [InlineData("""{ "exclusiveMaximum": 1e399 }""", "1e399")]
    [InlineData("""{ "exclusiveMaximum": 1e399 }""", "1e400")]
    [InlineData("""{ "minimum": 1e400 }""", "1e399")]
    [InlineData("""{ "exclusiveMinimum": 1e400 }""", "1e400")]
    [InlineData("""{ "exclusiveMinimum": 1e400 }""", "1e399")]
    [InlineData("""{ "minimum": -1e399 }""", "-1e400")]
    [InlineData("{ \"maximum\": " + FortyDigits + " }", FortyDigitsOneMore)]
    [InlineData("{ \"exclusiveMaximum\": " + FortyDigits + " }", FortyDigits)]
    [InlineData("{ \"minimum\": " + FortyDigitsOneMore + " }", FortyDigits)]
    [InlineData("{ \"exclusiveMinimum\": " + FortyDigitsOneMore + " }", FortyDigitsOneMore)]
    public void A_limit_beyond_a_double_refuses_a_number_on_the_wrong_side(string schemaText, string instanceJson)
    {
        AssertNotValid(schemaText, instanceJson);
    }

    // minLength and maxLength count code points.

    // U+1F4A9 written as a JSON escape of its surrogate pair.
    private const string PileOfPooEscaped = "\"\\uD83D\\uDCA9\"";

    // U+1F4A9 as the character itself in the JSON text.
    private const string PileOfPooLiteral = "\"\U0001F4A9\"";

    [Theory]
    [InlineData(PileOfPooEscaped)]
    [InlineData(PileOfPooLiteral)]
    public void A_character_outside_the_basic_multilingual_plane_counts_as_one_character(string instanceJson)
    {
        AssertValid("""{ "maxLength": 1 }""", instanceJson);
        AssertValid("""{ "minLength": 1 }""", instanceJson);
        AssertNotValid("""{ "minLength": 2 }""", instanceJson);
    }

    [Fact]
    public void Two_characters_outside_the_basic_multilingual_plane_count_as_two_characters()
    {
        string instanceJson = "\"\U0001F4A9\U0001F4A9\"";

        AssertValid("""{ "maxLength": 2, "minLength": 2 }""", instanceJson);
        AssertNotValid("""{ "maxLength": 1 }""", instanceJson);
        AssertNotValid("""{ "minLength": 3 }""", instanceJson);
    }

    [Fact]
    public void A_string_that_holds_half_of_a_surrogate_pair_does_not_make_evaluate_throw_and_counts_as_one_character()
    {
        const string instanceJson = "\"\\uD800\"";

        AssertValid("""{ "maxLength": 1 }""", instanceJson);
        AssertValid("""{ "minLength": 1 }""", instanceJson);
        AssertNotValid("""{ "minLength": 2 }""", instanceJson);
        AssertNotValid("""{ "maxLength": 0 }""", instanceJson);
    }

    // pattern.

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("\"b\"")]
    [InlineData("\"xxbxx\"")]
    public void Pattern_is_not_anchored(string instanceJson)
    {
        AssertValid("""{ "pattern": "b" }""", instanceJson);
    }

    [Fact]
    public void Pattern_refuses_a_string_with_no_match_anywhere()
    {
        AssertNotValid("""{ "pattern": "b" }""", "\"acd\"");
    }

    [Fact]
    public void Pattern_with_a_unicode_property_escape_matches_a_letter_outside_ascii()
    {
        // U+03C0 is the Greek small letter pi.
        AssertValid("""{ "pattern": "^\\p{Letter}+$" }""", "\"\\u03C0\"");
    }

    [Fact]
    public void Pattern_with_a_unicode_property_escape_refuses_digits()
    {
        AssertNotValid("""{ "pattern": "^\\p{Letter}+$" }""", "\"123\"");
    }

    [Fact]
    public void Pattern_ignores_a_value_that_is_not_a_string()
    {
        AssertValid("""{ "pattern": "^a$" }""", "123");
    }
}
