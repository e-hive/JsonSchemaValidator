using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <c>dependencies</c> in 2020-12 and 2019-09. No vocabulary of these dialects defines it, and their meta-schemas still describe it.
/// The standard leaves open whether it applies. In the library it works as in draft-07 under the dialect's own meta-schema, and is
/// an unknown keyword under any other meta-schema. Section 6.5.7 of the draft-07 Validation standard:
/// "If the dependency value is a subschema, and the dependency key is a property in the instance, the entire instance must validate
/// against the dependency value. If the dependency value is an array, each element in the array, if any, MUST be a string, and MUST
/// be unique. If the dependency key is a property in the instance, each of the items in the dependency value must be a property that
/// exists in the instance."
/// </summary>
public class DependenciesKeywordTests
{
    private const string Base = "https://example.com/schema.json";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft07 = "http://json-schema.org/draft-07/schema#";

    private const string ApplicatorMetaSchema202012 = "https://example.com/meta/2020-12-applicator";

    private const string ApplicatorMetaSchema201909 = "https://example.com/meta/2019-09-applicator";

    private const string NoVocabularyMetaSchema202012 = "https://example.com/meta/2020-12-no-vocabulary";

    private const string NoVocabularyMetaSchema201909 = "https://example.com/meta/2019-09-no-vocabulary";

    private static readonly Uri SchemaUri = new(Base);

    public static TheoryData<string> StandardMetaSchemas => new() { Draft202012, Draft201909 };

    public static TheoryData<string> CustomMetaSchemas => new()
    {
        ApplicatorMetaSchema202012,
        ApplicatorMetaSchema201909,
        NoVocabularyMetaSchema202012,
        NoVocabularyMetaSchema201909,
    };

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>A validator with the four custom meta-schemas and one schema, whose members are given without the braces.</summary>
    private static Validator NewValidator(string metaSchema, string members)
    {
        Validator validator = new();
        foreach ((string metaSchemaUri, string dialectMetaSchema, string? vocabularyFolder) in new[]
        {
            (ApplicatorMetaSchema202012, Draft202012, "https://json-schema.org/draft/2020-12/vocab/"),
            (ApplicatorMetaSchema201909, Draft201909, "https://json-schema.org/draft/2019-09/vocab/"),
            (NoVocabularyMetaSchema202012, Draft202012, null),
            (NoVocabularyMetaSchema201909, Draft201909, (string?)null),
        })
        {
            string vocabulary = vocabularyFolder is null
                ? ""
                : $$""", "$vocabulary": { "{{vocabularyFolder}}core": true, "{{vocabularyFolder}}applicator": true, "{{vocabularyFolder}}validation": true }""";
            validator.AddSchema(new Uri(metaSchemaUri), $$"""{ "$schema": "{{dialectMetaSchema}}", "$id": "{{metaSchemaUri}}"{{vocabulary}} }""");
        }

        validator.AddSchema(SchemaUri, $$"""{ "$schema": "{{metaSchema}}", {{members}} }""");
        return validator;
    }

    private static EvaluationResult Evaluate(string metaSchema, string members, string instanceJson)
    {
        return NewValidator(metaSchema, members).Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static void AssertValid(string metaSchema, string members, string instanceJson)
    {
        EvaluationResult result = Evaluate(metaSchema, members, instanceJson);

        Assert.True(result.Valid, $"{instanceJson} is not valid: {string.Join(", ", result.Errors.Select(unit => unit.KeywordLocation))}");
        Assert.Empty(result.Errors);
    }

    private static void AssertNotValid(string metaSchema, string members, string instanceJson, params string[] keywordLocations)
    {
        EvaluationResult result = Evaluate(metaSchema, members, instanceJson);

        Assert.False(result.Valid);
        Assert.Equal(
            keywordLocations.Order(StringComparer.Ordinal),
            result.Errors.Select(unit => unit.KeywordLocation).Order(StringComparer.Ordinal));
    }

    // The forms of a member, under the dialect's own meta-schema.

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void An_array_member_requires_the_names_it_lists_when_the_instance_has_the_property(string metaSchema)
    {
        const string members = """ "dependencies": { "a": [ "b", "c" ], "empty": [] } """;

        AssertValid(metaSchema, members, """{ "a": 1, "b": 2, "c": 3 }""");
        AssertValid(metaSchema, members, """{ "b": 2 }""");
        AssertValid(metaSchema, members, """{ "empty": 1 }""");
        AssertValid(metaSchema, members, "{}");
        AssertNotValid(metaSchema, members, """{ "a": 1, "b": 2 }""", "/dependencies");
        AssertNotValid(metaSchema, members, """{ "a": null }""", "/dependencies");
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void A_schema_member_checks_the_whole_instance_when_the_instance_has_the_property(string metaSchema)
    {
        const string members = """ "dependencies": { "a": { "properties": { "b": { "type": "integer" } }, "minProperties": 2 } } """;

        AssertValid(metaSchema, members, """{ "a": 1, "b": 2 }""");
        AssertValid(metaSchema, members, """{ "b": "text" }""");
        AssertValid(metaSchema, members, "{}");
        AssertNotValid(metaSchema, members, """{ "a": 1 }""", "/dependencies", "/dependencies/a/minProperties");
        Assert.Contains(
            Evaluate(metaSchema, members, """{ "a": 1, "b": "text" }""").Errors,
            unit => unit.KeywordLocation == "/dependencies/a/properties/b/type" && unit.InstanceLocation == "/b");
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void One_dependencies_can_hold_both_forms(string metaSchema)
    {
        const string members = """ "dependencies": { "a": [ "b" ], "c": { "required": [ "d" ] } } """;

        AssertValid(metaSchema, members, """{ "a": 1, "b": 1, "c": 1, "d": 1 }""");
        AssertNotValid(metaSchema, members, """{ "a": 1, "c": 1, "d": 1 }""", "/dependencies");
        AssertNotValid(metaSchema, members, """{ "a": 1, "b": 1, "c": 1 }""", "/dependencies", "/dependencies/c/required");
        AssertNotValid(metaSchema, members, """{ "a": 1, "c": 1 }""", "/dependencies", "/dependencies", "/dependencies/c/required");
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void A_member_can_be_a_boolean_schema(string metaSchema)
    {
        const string members = """ "dependencies": { "yes": true, "no": false } """;

        AssertValid(metaSchema, members, """{ "yes": 1 }""");
        AssertValid(metaSchema, members, "{}");
        AssertNotValid(metaSchema, members, """{ "no": 1 }""", "/dependencies", "/dependencies/no");
        AssertNotValid(metaSchema, members, """{ "yes": 1, "no": 1 }""", "/dependencies", "/dependencies/no");
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void An_instance_that_is_not_an_object_passes(string metaSchema)
    {
        const string members = """ "dependencies": { "a": [ "b" ], "c": false } """;

        foreach (string instanceJson in new[] { "[ \"a\", \"c\" ]", "\"a\"", "12", "true", "null" })
        {
            AssertValid(metaSchema, members, instanceJson);
        }
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void Names_with_escaped_characters_are_compared_as_the_text_they_stand_for(string metaSchema)
    {
        // \u0061 is "a". "/" and "~" are escaped in a JSON Pointer, and "%" in the fragment of a URI.
        const string members = """ "dependencies": { "\u0061\n": [ "\"q\"" ], "x/y~z%": { "required": [ "k" ] } } """;

        AssertValid(metaSchema, members, """{ "a\n": 1, "\u0022q\u0022": 1 }""");
        AssertNotValid(metaSchema, members, """{ "a\u000A": 1, "q": 1 }""", "/dependencies");
        AssertValid(metaSchema, members, """{ "x\/y~z%": 1, "k": 1 }""");

        EvaluationResult result = Evaluate(metaSchema, members, """{ "\u0078/y~z%": 1 }""");
        Assert.Contains(result.Errors, unit =>
            unit.KeywordLocation == "/dependencies/x~1y~0z%/required"
            && unit.AbsoluteKeywordLocation == Base + "#/dependencies/x~1y~0z%25/required");
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void Dependencies_applies_beside_the_two_keywords_that_replace_it(string metaSchema)
    {
        const string members = """
            "dependencies": { "a": [ "b" ] },
            "dependentRequired": { "a": [ "c" ] },
            "dependentSchemas": { "a": { "required": [ "d" ] } }
            """;

        AssertValid(metaSchema, members, """{ "a": 1, "b": 1, "c": 1, "d": 1 }""");
        AssertNotValid(metaSchema, members, """{ "a": 1, "c": 1, "d": 1 }""", "/dependencies");
    }

    [Theory]
    [InlineData(Draft202012, "5")]
    [InlineData(Draft201909, "5")]
    [InlineData(Draft202012, """{ "a": 5 }""")]
    [InlineData(Draft201909, """{ "a": 5 }""")]
    [InlineData(Draft202012, """{ "a": "b" }""")]
    [InlineData(Draft201909, """{ "a": "b" }""")]
    [InlineData(Draft202012, """{ "a": [ 1 ] }""")]
    [InlineData(Draft201909, """{ "a": [ 1 ] }""")]
    [InlineData(Draft202012, """{ "a": [ "b", "b" ] }""")]
    [InlineData(Draft201909, """{ "a": [ "b", "b" ] }""")]
    public void A_value_the_meta_schema_refuses_throws(string metaSchema, string value)
    {
        Validator validator = NewValidator(metaSchema, $$""" "dependencies": {{value}} """);

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("{}")));
    }

    // unevaluatedProperties.

    [Theory]
    [InlineData(Draft202012, "dependencies")]
    [InlineData(Draft201909, "dependencies")]
    [InlineData(Draft202012, "dependentSchemas")]
    [InlineData(Draft201909, "dependentSchemas")]
    public void The_properties_a_schema_member_evaluates_count_as_evaluated_as_for_dependentSchemas(string metaSchema, string keyword)
    {
        string members = $$""" "{{keyword}}": { "a": { "properties": { "a": true, "b": true } } }, "unevaluatedProperties": false """;

        AssertValid(metaSchema, members, """{ "a": 1, "b": 1 }""");

        // The schema applies only when the instance has "a".
        EvaluationResult withoutProperty = Evaluate(metaSchema, members, """{ "b": 1 }""");
        Assert.False(withoutProperty.Valid);
        Assert.Contains(withoutProperty.Errors, unit => unit.KeywordLocation == "/unevaluatedProperties" && unit.InstanceLocation == "/b");

        EvaluationResult oneMore = Evaluate(metaSchema, members, """{ "a": 1, "b": 1, "c": 1 }""");
        Assert.False(oneMore.Valid);
        Assert.Equal(["/c"], oneMore.Errors.Select(unit => unit.InstanceLocation).Where(location => location.Length > 0));
    }

    [Theory]
    [MemberData(nameof(StandardMetaSchemas))]
    public void The_names_in_an_array_member_do_not_count_as_evaluated(string metaSchema)
    {
        const string members = """ "dependencies": { "a": [ "b" ] }, "unevaluatedProperties": false """;

        EvaluationResult result = Evaluate(metaSchema, members, """{ "a": 1, "b": 1 }""");

        Assert.False(result.Valid);
        Assert.Equal(["/a", "/b"], result.Errors.Select(unit => unit.InstanceLocation).Where(location => location.Length > 0).Order(StringComparer.Ordinal));
    }

    // Identifiers and references.

    [Theory]
    [InlineData(Draft202012, "https://example.com/inner.json")]
    [InlineData(Draft201909, "https://example.com/inner.json")]
    [InlineData(Draft202012, "inner.json#/$defs/number")]
    [InlineData(Draft201909, "inner.json#/$defs/number")]
    [InlineData(Draft202012, "#/dependencies/anchored")]
    [InlineData(Draft201909, "#/dependencies/anchored")]
    [InlineData(Draft202012, "#here")]
    [InlineData(Draft201909, "#here")]
    public void An_identifier_and_a_reference_target_inside_a_schema_member_are_found(string metaSchema, string reference)
    {
        // The reference inside inner.json is resolved against the $id beside it.
        string members = $$"""
            "dependencies": {
              "identified": { "$id": "inner.json", "$ref": "#/$defs/number", "$defs": { "number": { "type": "number" } } },
              "anchored": { "$anchor": "here", "type": "number" }
            },
            "properties": { "p": { "$ref": "{{reference}}" } }
            """;

        AssertValid(metaSchema, members, """{ "p": 1 }""");
        Assert.Contains(Evaluate(metaSchema, members, """{ "p": "text" }""").Errors, unit => unit.InstanceLocation == "/p");
    }

    [Theory]
    [MemberData(nameof(CustomMetaSchemas))]
    public void An_identifier_inside_dependencies_is_not_found_under_another_meta_schema(string metaSchema)
    {
        Validator validator = NewValidator(metaSchema, """
            "dependencies": { "identified": { "$id": "inner.json" } },
            "properties": { "p": { "$ref": "inner.json" } }
            """);

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "p": 1 }""")));
    }

    // Under any other meta-schema dependencies is an unknown keyword.

    [Theory]
    [MemberData(nameof(CustomMetaSchemas))]
    public void Dependencies_applies_nothing_under_another_meta_schema(string metaSchema)
    {
        const string members = """ "dependencies": { "a": [ "b" ], "c": false } """;

        AssertValid(metaSchema, members, """{ "a": 1, "c": 1 }""");

        // The two keywords that replace it do apply under the same meta-schemas.
        AssertNotValid(metaSchema, """ "dependentRequired": { "a": [ "b" ] } """, """{ "a": 1 }""", "/dependentRequired");
        AssertNotValid(metaSchema, """ "dependentSchemas": { "c": false } """, """{ "c": 1 }""", "/dependentSchemas", "/dependentSchemas/c");

        // The value of an unknown keyword can be anything.
        AssertValid(metaSchema, """ "dependencies": 5 """, """{ "a": 1 }""");
    }

    [Theory]
    [InlineData(ApplicatorMetaSchema202012, true)]
    [InlineData(NoVocabularyMetaSchema202012, true)]
    [InlineData(ApplicatorMetaSchema201909, false)]
    [InlineData(NoVocabularyMetaSchema201909, false)]
    public void Under_another_meta_schema_dependencies_gives_an_annotation_in_2020_12_only(string metaSchema, bool givesAnnotation)
    {
        Validator validator = NewValidator(metaSchema, """ "dependencies": { "a": [ "b" ] } """);

        foreach (OutputFormat outputFormat in new[] { OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
        {
            EvaluationResult result = validator.Evaluate(SchemaUri, Parse("""{ "a": 1 }"""), outputFormat);

            Assert.True(result.Valid);
            if (givesAnnotation)
            {
                OutputUnit unit = Assert.Single(result.Annotations);
                Assert.Equal("/dependencies", unit.KeywordLocation);
                Assert.True(JsonElement.DeepEquals(Parse("""{ "a": [ "b" ] }"""), unit.Annotation!.Value));
            }
            else
            {
                Assert.Empty(result.Annotations);
            }
        }
    }

    [Theory]
    [InlineData(Draft202012, ApplicatorMetaSchema202012)]
    [InlineData(Draft201909, ApplicatorMetaSchema201909)]
    public void The_meta_schema_of_each_schema_resource_decides(string standardMetaSchema, string customMetaSchema)
    {
        const string embedded = """ "$id": "embedded.json", "dependencies": { "a": [ "b" ] } """;
        string underCustom = $$""" "properties": { "p": { "$schema": "{{customMetaSchema}}", {{embedded}} } } """;
        string underStandard = $$""" "properties": { "p": { "$schema": "{{standardMetaSchema}}", {{embedded}} } } """;
        string withoutItsOwn = $$""" "properties": { "p": { {{embedded}} } } """;
        const string instanceJson = """{ "p": { "a": 1 } }""";

        AssertValid(standardMetaSchema, underCustom, instanceJson);
        AssertNotValid(customMetaSchema, underStandard, instanceJson, "/properties", "/properties/p/dependencies");
        AssertNotValid(standardMetaSchema, withoutItsOwn, instanceJson, "/properties", "/properties/p/dependencies");
        AssertValid(customMetaSchema, withoutItsOwn, instanceJson);
    }

    // Output. A dependencies that holds both arrays and schemas has one unit, whose Valid is true only when both kinds passed, and
    // two units when both kinds failed.

    public static TheoryData<string, string, bool[]> MemberUnits => new()
    {
        // The meta-schema, the instance, and the Valid of each unit Verbose has at /dependencies.
        { Draft202012, """{ "a": 1, "b": 1, "c": 1, "d": 1 }""", [true] },
        { Draft202012, """{ "a": 1, "c": 1, "d": 1 }""", [false] },
        { Draft202012, """{ "a": 1, "b": 1, "c": 1 }""", [false] },
        { Draft202012, """{ "a": 1, "c": 1 }""", [false, false] },
        { Draft202012, "7", [true] },
        { Draft201909, """{ "a": 1, "b": 1, "c": 1, "d": 1 }""", [true] },
        { Draft201909, """{ "a": 1, "c": 1, "d": 1 }""", [false] },
        { Draft201909, """{ "a": 1, "b": 1, "c": 1 }""", [false] },
        { Draft201909, """{ "a": 1, "c": 1 }""", [false, false] },
        { Draft201909, "7", [true] },
    };

    [Theory]
    [MemberData(nameof(MemberUnits))]
    public void The_units_have_the_shape_they_have_in_draft_07(string metaSchema, string instanceJson, bool[] validOfMemberUnits)
    {
        const string members = """ "dependencies": { "a": [ "b" ], "c": { "required": [ "d" ], "title": "T" } } """;
        Validator validator = NewValidator(metaSchema, members);
        Validator draft07 = NewValidator(Draft07, members);
        JsonElement instance = Parse(instanceJson);

        foreach (OutputFormat outputFormat in new[] { OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose })
        {
            EvaluationResult result = validator.Evaluate(SchemaUri, instance, outputFormat);
            EvaluationResult expected = draft07.Evaluate(SchemaUri, instance, outputFormat);

            Assert.Equal(expected.Valid, result.Valid);
            Assert.Equal(Shape(expected.Errors), Shape(result.Errors));
            Assert.Equal(Shape(expected.Annotations), Shape(result.Annotations));
        }

        EvaluationResult verbose = validator.Evaluate(SchemaUri, instance, OutputFormat.Verbose);
        OutputUnit[] memberUnits = verbose.Errors.Concat(verbose.Annotations).ToArray();
        Assert.All(memberUnits, unit => Assert.Equal("/dependencies", unit.KeywordLocation));
        Assert.All(memberUnits, unit => Assert.Null(unit.Annotation));
        Assert.Equal(validOfMemberUnits, memberUnits.Select(unit => unit.Valid));
    }

    /// <summary>The units and their nested units as text, sorted, because the order of units is not promised.</summary>
    private static string Shape(IReadOnlyList<OutputUnit> units)
    {
        return "[" + string.Join(", ", units.Select(unit =>
            $"{unit.Valid} {unit.KeywordLocation} {unit.AbsoluteKeywordLocation} {unit.InstanceLocation} {unit.Error} {unit.Annotation?.GetRawText()}"
            + $" errors {Shape(unit.Errors)} annotations {Shape(unit.Annotations)}").Order(StringComparer.Ordinal)) + "]";
    }

    // The embedded resource is checked against the draft-04 meta-schema, where "exclusiveMaximum" is a boolean, and not against the
    // 2020-12 meta-schema, which would refuse it.
    [Fact]
    public void A_resource_of_another_dialect_in_dependencies_is_read_with_its_own_dialect()
    {
        const string Members = """
            "dependencies": { "a": { "$id": "e", "$schema": "http://json-schema.org/draft-04/schema#", "properties": { "n": { "maximum": 5, "exclusiveMaximum": true } } } }
            """;

        AssertValid(Draft202012, Members, """{ "a": 1, "n": 4 }""");
        AssertNotValid(Draft202012, Members, """{ "a": 1, "n": 5 }""", "/dependencies", "/dependencies/a/properties", "/dependencies/a/properties/n/maximum");
    }
}
