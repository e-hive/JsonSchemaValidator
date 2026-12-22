using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The keyword "format" and the option <see cref="ValidatorOptions.AssertFormat"/>, by section 7 of the JSON Schema
/// Validation standard for 2020-12 and section 8.1.2 of the Core standard.
/// The values for each format name are plain cases from the RFC the Validation standard names in section 7.3.
/// The order of the units is not promised, so no test depends on it.
/// </summary>
public class FormatOptionTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private const string FormatAssertionVocabulary = "https://json-schema.org/draft/2020-12/vocab/format-assertion";

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(bool assertFormat)
    {
        return new Validator(new ValidatorOptions { AssertFormat = assertFormat });
    }

    private static EvaluationResult Evaluate(bool assertFormat, string schemaText, JsonElement instance)
    {
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, instance);
    }

    private static EvaluationResult Evaluate(bool assertFormat, string schemaText, string instanceJson)
    {
        return Evaluate(assertFormat, schemaText, Parse(instanceJson));
    }

    private static string FormatSchema(string formatName)
    {
        return "{ \"format\": " + JsonSerializer.Serialize(formatName) + " }";
    }

    private static void AssertValid(EvaluationResult result)
    {
        Assert.True(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.Empty(result.Errors);
    }

    private static void AssertNotValid(EvaluationResult result)
    {
        Assert.False(result.Valid);
        Assert.NotNull(result.Errors);
        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, unit =>
        {
            Assert.NotNull(unit.KeywordLocation);
            Assert.NotNull(unit.InstanceLocation);
            Assert.NotNull(unit.AbsoluteKeywordLocation);
            Assert.False(string.IsNullOrEmpty(unit.Error));
        });
    }

    /// <summary>
    /// Asserts that the result is not valid and has exactly one unit, at the given locations.
    /// </summary>
    private static void AssertOneUnit(EvaluationResult result, string keywordLocation, string instanceLocation, string absoluteKeywordLocation)
    {
        AssertNotValid(result);
        OutputUnit unit = Assert.Single(result.Errors);
        Assert.Equal(keywordLocation, unit.KeywordLocation);
        Assert.Equal(instanceLocation, unit.InstanceLocation);
        Assert.Equal(absoluteKeywordLocation, unit.AbsoluteKeywordLocation);
    }

    // AssertFormat false with the standard meta-schema: format is an annotation only.

    // The default is null, which means not set. That is the same as false in every dialect but 2019-09, where the meta-schema decides.
    [Fact]
    public void Assert_format_is_not_set_by_default()
    {
        Assert.Null(new ValidatorOptions().AssertFormat);
    }

    [Fact]
    public void A_validator_made_with_no_options_does_not_check_format()
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, FormatSchema("ipv4"));

        AssertValid(validator.Evaluate(SchemaUri, Parse("\"not an address\"")));
    }

    [Theory]
    [InlineData("ipv4", "\"not an address\"")]
    [InlineData("email", "\"no at sign\"")]
    [InlineData("date", "\"06/19/1963\"")]
    [InlineData("no-such-format", "\"anything\"")]
    public void With_assert_format_false_every_instance_is_valid(string formatName, string instanceJson)
    {
        AssertValid(Evaluate(false, FormatSchema(formatName), instanceJson));
    }

    // AssertFormat true with the standard meta-schema.

    [Fact]
    public void With_assert_format_true_a_value_that_does_not_match_gives_one_unit_at_the_format_keyword()
    {
        EvaluationResult result = Evaluate(true, FormatSchema("ipv4"), "\"not an address\"");

        AssertOneUnit(result, "/format", "", Base + "#/format");
    }

    [Fact]
    public void With_assert_format_true_a_value_that_matches_is_valid()
    {
        AssertValid(Evaluate(true, FormatSchema("ipv4"), "\"192.168.0.1\""));
    }

    [Fact]
    public void With_assert_format_true_the_unit_is_at_the_place_in_the_instance()
    {
        EvaluationResult result = Evaluate(true, """{ "properties": { "address": { "format": "ipv4" } } }""", """{ "address": "not an address" }""");

        AssertNotValid(result);
        List<(string, string)> actual = result.Errors
            .Select(unit => (unit.KeywordLocation, unit.InstanceLocation))
            .OrderBy(pair => pair.KeywordLocation, StringComparer.Ordinal)
            .ToList();
        Assert.Equal([("/properties", ""), ("/properties/address/format", "/address")], actual);
    }

    [Fact]
    public void With_assert_format_true_an_unknown_format_name_is_ignored()
    {
        AssertValid(Evaluate(true, FormatSchema("no-such-format"), "\"anything\""));
    }

    [Theory]
    [InlineData("12")]
    [InlineData("1.5")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[ \"not an address\" ]")]
    [InlineData("""{ "a": "not an address" }""")]
    public void With_assert_format_true_an_instance_that_is_not_a_string_is_valid(string instanceJson)
    {
        // Validation 7.1: every format of section 7.3 applies to strings, and other types SHOULD pass.
        AssertValid(Evaluate(true, FormatSchema("ipv4"), instanceJson));
    }

    // A custom meta-schema that lists the Format-Assertion vocabulary.

    private const string FormatAssertionMetaSchemaUri = "https://example.com/meta/format-assertion";

    private static string FormatAssertionMetaSchema(bool required)
    {
        // The same shape as the meta-schemas of format-assertion.json in the official test suite.
        return $$"""
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "{{FormatAssertionMetaSchemaUri}}",
              "$vocabulary": {
                "https://json-schema.org/draft/2020-12/vocab/core": true,
                "{{FormatAssertionVocabulary}}": {{(required ? "true" : "false")}}
              },
              "$dynamicAnchor": "meta",
              "allOf": [
                { "$ref": "https://json-schema.org/draft/2020-12/meta/core" },
                { "$ref": "https://json-schema.org/draft/2020-12/meta/format-assertion" }
              ]
            }
            """;
    }

    private static EvaluationResult EvaluateUnderFormatAssertion(bool vocabularyRequired, bool assertFormat, string formatName, string instanceJson)
    {
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(new Uri(FormatAssertionMetaSchemaUri), FormatAssertionMetaSchema(vocabularyRequired));
        validator.AddSchema(SchemaUri, "{ \"$schema\": \"" + FormatAssertionMetaSchemaUri + "\", \"format\": " + JsonSerializer.Serialize(formatName) + " }");
        return validator.Evaluate(SchemaUri, Parse(instanceJson));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Under_the_format_assertion_vocabulary_a_value_that_does_not_match_is_not_valid_whatever_assert_format_says(bool vocabularyRequired, bool assertFormat)
    {
        EvaluationResult result = EvaluateUnderFormatAssertion(vocabularyRequired, assertFormat, "ipv4", "\"not an address\"");

        AssertOneUnit(result, "/format", "", Base + "#/format");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Under_the_format_assertion_vocabulary_a_value_that_matches_is_valid(bool vocabularyRequired, bool assertFormat)
    {
        AssertValid(EvaluateUnderFormatAssertion(vocabularyRequired, assertFormat, "ipv4", "\"192.168.0.1\""));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Under_the_format_assertion_vocabulary_an_unknown_format_name_makes_the_instance_not_valid(bool vocabularyRequired, bool assertFormat)
    {
        // Validation 7.2.3: an unknown format name fails under the Format-Assertion vocabulary. The units for
        // this case are not set by any rule, so only validity is checked.
        AssertNotValid(EvaluateUnderFormatAssertion(vocabularyRequired, assertFormat, "no-such-format", "\"anything\""));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Under_the_format_assertion_vocabulary_an_instance_that_is_not_a_string_is_valid(bool vocabularyRequired)
    {
        AssertValid(EvaluateUnderFormatAssertion(vocabularyRequired, false, "ipv4", "12"));
    }

    // A custom meta-schema whose "$vocabulary" lists no vocabulary that defines format.

    private const string NoFormatMetaSchemaUri = "https://example.com/meta/no-format";

    private const string NoFormatMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/meta/no-format",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true,
            "https://json-schema.org/draft/2020-12/vocab/validation": true
          },
          "$dynamicAnchor": "meta",
          "allOf": [
            { "$ref": "https://json-schema.org/draft/2020-12/meta/core" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/applicator" },
            { "$ref": "https://json-schema.org/draft/2020-12/meta/validation" }
          ]
        }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_meta_schema_that_lists_no_format_vocabulary_never_checks_format(bool assertFormat)
    {
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(new Uri(NoFormatMetaSchemaUri), NoFormatMetaSchema);
        validator.AddSchema(SchemaUri, """{ "$schema": "https://example.com/meta/no-format", "type": "string", "format": "ipv4" }""");

        AssertValid(validator.Evaluate(SchemaUri, Parse("\"not an address\"")));

        // The validation vocabulary is listed, so "type" still applies. This shows the meta-schema was used.
        Assert.False(validator.Evaluate(SchemaUri, Parse("12")).Valid);
    }

    // A custom meta-schema that lists the Format-Annotation vocabulary: AssertFormat decides.

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_meta_schema_that_lists_the_format_annotation_vocabulary_follows_assert_format(bool assertFormat, bool expectedValid)
    {
        // Validation 7.2.1 lets a validator assert format under the Format-Annotation vocabulary when the user asks.
        // In the library AssertFormat has no effect only when "$vocabulary" lists no vocabulary that defines format.
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(new Uri("https://example.com/meta/format-annotation"), """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/meta/format-annotation",
              "$vocabulary": {
                "https://json-schema.org/draft/2020-12/vocab/core": true,
                "https://json-schema.org/draft/2020-12/vocab/format-annotation": true
              },
              "$dynamicAnchor": "meta",
              "allOf": [
                { "$ref": "https://json-schema.org/draft/2020-12/meta/core" },
                { "$ref": "https://json-schema.org/draft/2020-12/meta/format-annotation" }
              ]
            }
            """);
        validator.AddSchema(SchemaUri, """{ "$schema": "https://example.com/meta/format-annotation", "format": "ipv4" }""");

        Assert.Equal(expectedValid, validator.Evaluate(SchemaUri, Parse("\"not an address\"")).Valid);
    }

    // A custom meta-schema with no "$vocabulary": AssertFormat decides.

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_meta_schema_with_no_vocabulary_keyword_follows_assert_format(bool assertFormat, bool expectedValid)
    {
        Validator validator = NewValidator(assertFormat);
        validator.AddSchema(new Uri("https://example.com/meta/no-vocabulary-keyword"), """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/meta/no-vocabulary-keyword",
              "$dynamicAnchor": "meta",
              "$ref": "https://json-schema.org/draft/2020-12/schema"
            }
            """);
        validator.AddSchema(SchemaUri, """{ "$schema": "https://example.com/meta/no-vocabulary-keyword", "format": "ipv4" }""");

        Assert.Equal(expectedValid, validator.Evaluate(SchemaUri, Parse("\"not an address\"")).Valid);
    }

    // AssertFormat does not change how a schema is checked against its meta-schema.

    [Fact]
    public void Assert_format_true_does_not_check_format_when_a_schema_is_checked_against_its_meta_schema()
    {
        // The core meta-schema says each name in "$vocabulary" has "format": "uri", as an annotation, because the
        // standard meta-schema lists the Format-Annotation vocabulary. "not a uri" is not a URI by RFC 3986: it has
        // no scheme and it has spaces. So the schema is valid against its meta-schema only if format is not asserted
        // there. Core 8.1.2 says "$vocabulary" is ignored in a schema that is not used as a meta-schema, so the name
        // has no other effect.
        Validator validator = NewValidator(true);
        validator.AddSchema(SchemaUri, """{ "$vocabulary": { "not a uri": true }, "type": "string" }""");

        EvaluationResult result = validator.Evaluate(SchemaUri, Parse("\"text\""));

        AssertValid(result);
        Assert.False(validator.Evaluate(SchemaUri, Parse("1")).Valid);
    }

    [Fact]
    public void Ordinary_schemas_that_use_format_checked_keywords_load_with_assert_format_true()
    {
        // The meta-schemas put "format" on "$id", "$schema", "$ref", "$dynamicRef", "pattern" and the names of
        // "patternProperties". Each value here is valid for its format anyway.
        Validator validator = NewValidator(true);
        validator.AddSchema(SchemaUri, """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/schema.json",
              "$defs": { "name": { "$anchor": "name", "type": "string", "pattern": "^a" } },
              "properties": { "name": { "$ref": "#name" } },
              "patternProperties": { "^x-": true }
            }
            """);

        AssertValid(validator.Evaluate(SchemaUri, Parse("""{ "name": "abc", "x-extra": 1 }""")));
        Assert.False(validator.Evaluate(SchemaUri, Parse("""{ "name": "bcd" }""")).Valid);
    }

    // The 19 format names of Validation 7.3. A few plain values each, to prove each name reaches a checker of the
    // right kind. Edge cases are left to the official test suite.

    public static TheoryData<string, string> ValuesThatMatch => new()
    {
        // RFC 3339 section 5.6, date-time, full-date and full-time.
        { "date-time", "1963-06-19T08:30:06.283185Z" },
        { "date-time", "1985-04-12T23:20:50.52Z" },
        { "date-time", "1996-12-19T16:39:57-08:00" },
        { "date", "1963-06-19" },
        { "date", "2020-01-31" },
        { "time", "08:30:06Z" },
        { "time", "16:39:57-08:00" },
        // RFC 3339 appendix A, duration.
        { "duration", "P4DT12H30M5S" },
        { "duration", "PT36H" },
        { "duration", "P2W" },
        // RFC 5321 section 4.1.2, Mailbox.
        { "email", "joe.bloggs@example.com" },
        { "email", "user@example.org" },
        // RFC 6531, Mailbox with UTF-8.
        { "idn-email", "\uC2E4\uB840@\uC2E4\uB840.\uD14C\uC2A4\uD2B8" },
        { "idn-email", "joe.bloggs@example.com" },
        // RFC 1123 section 2.1.
        { "hostname", "www.example.com" },
        { "hostname", "example" },
        // RFC 5890.
        { "idn-hostname", "\uC2E4\uB840.\uD14C\uC2A4\uD2B8" },
        { "idn-hostname", "www.example.com" },
        // RFC 2673 section 3.2, dotted-quad.
        { "ipv4", "192.168.0.1" },
        { "ipv4", "127.0.0.1" },
        // RFC 4291 section 2.2.
        { "ipv6", "::1" },
        { "ipv6", "2001:db8::ff00:42:8329" },
        { "ipv6", "fe80:0:0:0:200:f8ff:fe21:67cf" },
        // RFC 3986, URI and URI-reference.
        { "uri", "http://foo.bar/?baz=qux#quux" },
        { "uri", "urn:isbn:0451450523" },
        { "uri", "mailto:user@example.com" },
        { "uri-reference", "http://foo.bar/?baz=qux#quux" },
        { "uri-reference", "/abc" },
        { "uri-reference", "#fragment" },
        // RFC 3987, IRI and IRI-reference.
        { "iri", "http://\u0192\u00F8\u00F8.\u00DF\u00E5r/?\u2202\u00E9\u0153=\u03C0\u00EEx#\u03C0\u00EE\u00FCx" },
        { "iri", "http://example.com/" },
        { "iri-reference", "http://\u0192\u00F8\u00F8.\u00DF\u00E5r/?\u2202\u00E9\u0153=\u03C0\u00EEx#\u03C0\u00EE\u00FCx" },
        { "iri-reference", "/\u00E2\u03C0\u03C0" },
        { "iri-reference", "#\u0192r\u00E4gm\u00EAnt" },
        // RFC 4122 section 3.
        { "uuid", "2eb8aa08-aa98-11ea-b4aa-73b441d16380" },
        { "uuid", "00000000-0000-0000-0000-000000000000" },
        // RFC 6570.
        { "uri-template", "http://example.com/dictionary/{term:1}/{term}" },
        { "uri-template", "http://example.com/search{?q,lang}" },
        // RFC 6901 section 3.
        { "json-pointer", "" },
        { "json-pointer", "/foo/bar~0/baz~1/%a" },
        { "json-pointer", "/foo/0" },
        // draft-handrews-relative-json-pointer-01.
        { "relative-json-pointer", "1" },
        { "relative-json-pointer", "0/foo/bar" },
        { "relative-json-pointer", "0#" },
        // ECMA-262.
        { "regex", "^[a-z]+$" },
        { "regex", "([abc])+\\s+$" },
    };

    public static TheoryData<string, string> ValuesThatDoNotMatch => new()
    {
        { "date-time", "06/19/1963 08:30:06 PST" },
        { "date-time", "2013-350T01:01:01" },
        { "date-time", "not a date-time" },
        { "date", "06/19/1963" },
        { "date", "2020-13-01" },
        { "date", "1963-06-1" },
        { "time", "08:30" },
        { "time", "25:00:00Z" },
        { "time", "not a time" },
        { "duration", "P" },
        { "duration", "PT1D" },
        { "duration", "1D" },
        { "email", "2962" },
        { "email", "@example.com" },
        { "email", "joe@" },
        { "idn-email", "2962" },
        { "idn-email", "@example.com" },
        { "hostname", "not_a_valid_host_name" },
        { "hostname", "-starts-with-hyphen.com" },
        { "hostname", new string('a', 64) + ".com" },
        { "idn-hostname", "not_a_valid_host_name" },
        { "idn-hostname", "-starts-with-hyphen.com" },
        { "idn-hostname", new string('a', 64) + ".com" },
        { "ipv4", "127.0.0.0.1" },
        { "ipv4", "256.256.256.256" },
        { "ipv4", "192.168.0" },
        { "ipv6", "12345::" },
        { "ipv6", "1:1:1:1:1:1:1:1:1" },
        { "ipv6", "::laptop" },
        { "uri", "//foo.bar/?baz=qux#quux" },
        { "uri", "/abc" },
        { "uri", "http://example.com/a b" },
        { "uri-reference", "\\\\WINDOWS\\fileshare" },
        { "uri-reference", "http://example.com/a b" },
        { "iri", "/abc" },
        { "iri", "http://example.com/a b" },
        { "iri-reference", "\\\\WINDOWS\\fil\u00EB\u00DF\u00E5r\u00E9" },
        { "iri-reference", "http://example.com/a b" },
        { "uuid", "2eb8aa08-aa98-11ea-b4aa-73b441d1638" },
        { "uuid", "2eb8aa08aa9811eab4aa73b441d16380" },
        { "uuid", "zzzzzzzz-aa98-11ea-b4aa-73b441d16380" },
        { "uri-template", "http://example.com/dictionary/{term:1}/{term" },
        { "uri-template", "http://example.com/{}" },
        { "json-pointer", "/foo/bar~" },
        { "json-pointer", "#/foo" },
        { "json-pointer", "foo" },
        { "relative-json-pointer", "/foo/bar" },
        { "relative-json-pointer", "-1/foo" },
        { "relative-json-pointer", "" },
        { "regex", "^(abc]" },
        { "regex", "*a" },
    };

    [Theory]
    [MemberData(nameof(ValuesThatMatch))]
    public void With_assert_format_true_a_value_that_matches_its_format_is_valid(string formatName, string value)
    {
        AssertValid(Evaluate(true, FormatSchema(formatName), JsonSerializer.SerializeToElement(value)));
    }

    [Theory]
    [MemberData(nameof(ValuesThatDoNotMatch))]
    public void With_assert_format_true_a_value_that_does_not_match_its_format_gives_one_unit(string formatName, string value)
    {
        EvaluationResult result = Evaluate(true, FormatSchema(formatName), JsonSerializer.SerializeToElement(value));

        AssertOneUnit(result, "/format", "", Base + "#/format");
    }

    [Theory]
    [MemberData(nameof(ValuesThatDoNotMatch))]
    public void With_assert_format_false_a_value_that_does_not_match_its_format_is_valid(string formatName, string value)
    {
        AssertValid(Evaluate(false, FormatSchema(formatName), JsonSerializer.SerializeToElement(value)));
    }

    [Fact]
    public void The_lists_of_values_cover_all_19_format_names_of_the_standard()
    {
        string[] standardNames =
        [
            "date-time", "date", "time", "duration", "email", "idn-email", "hostname", "idn-hostname", "ipv4", "ipv6",
            "uri", "uri-reference", "iri", "iri-reference", "uuid", "uri-template", "json-pointer",
            "relative-json-pointer", "regex",
        ];

        HashSet<string> matchNames = ValuesThatMatch.Select(row => (string)row[0]).ToHashSet();
        HashSet<string> noMatchNames = ValuesThatDoNotMatch.Select(row => (string)row[0]).ToHashSet();

        Assert.Equal(19, standardNames.Length);
        Assert.True(matchNames.SetEquals(standardNames));
        Assert.True(noMatchNames.SetEquals(standardNames));
    }
}
