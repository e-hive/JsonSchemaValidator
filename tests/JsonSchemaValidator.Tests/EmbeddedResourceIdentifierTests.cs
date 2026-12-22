using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Which keyword identifies the root of a schema resource embedded in a resource of another dialect, through the public API only.
/// The identifier keyword of the enclosing resource's dialect identifies the root of an
/// embedded resource, and the embedded resource's own <c>$schema</c> decides the dialect inside it. 2020-12 Core 9.3.1: "Each
/// embedded JSON Schema Resource MUST identify itself with a URI using the "$id" keyword, and SHOULD make use of the "$schema"
/// keyword to identify the dialect it is using, in the root of the schema resource." No test depends on the order of units or reads
/// exception message text.
/// </summary>
public class EmbeddedResourceIdentifierTests
{
    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

    private const string Draft201909 = "https://json-schema.org/draft/2019-09/schema";

    private const string Draft04 = "http://json-schema.org/draft-04/schema#";

    private const string Draft03 = "http://json-schema.org/draft-03/schema#";

    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static Validator NewValidator(Dialect defaultDialect, string schemaText)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = defaultDialect, AssertFormat = false });
        validator.AddSchema(SchemaUri, schemaText);
        return validator;
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson)
    {
        return NewValidator(Dialect.Draft202012, schemaText).Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static void AssertValid(EvaluationResult result)
    {
        Assert.True(result.Valid);
        Assert.Empty(result.Errors);
    }

    private static void AssertHasUnit(EvaluationResult result, string keywordLocation, string instanceLocation)
    {
        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation == instanceLocation);
    }

    // "$id" is the identifier keyword of 2020-12, the dialect around the resource, so it names the
    // resource old.json. Inside the resource "$schema" makes draft-04, where "exclusiveMinimum": true makes "minimum" strict
    // (draft-04 Validation 5.1.3). Under 2020-12 a boolean "exclusiveMinimum" is refused by the meta-schema, so a result at all
    // shows the resource is read as draft-04.
    private const string EmbeddedDraft04 = $$"""
        {
          "$schema": "{{Draft202012}}",
          "properties": { "n": { "$ref": "old.json" } },
          "$defs": {
            "old": { "$id": "old.json", "$schema": "{{Draft04}}", "minimum": 5, "exclusiveMinimum": true }
          }
        }
        """;

    [Fact]
    public void A_2020_12_document_embeds_a_draft_04_resource_identified_by_dollar_id_and_6_is_valid()
    {
        AssertValid(Evaluate(EmbeddedDraft04, """{ "n": 6 }"""));
    }

    [Fact]
    public void A_2020_12_document_embeds_a_draft_04_resource_identified_by_dollar_id_and_5_is_not_valid()
    {
        EvaluationResult result = Evaluate(EmbeddedDraft04, """{ "n": 5 }""");

        AssertHasUnit(result, "/properties/n/$ref", "/n");
        Assert.All(result.Errors, unit => Assert.StartsWith("/properties", unit.KeywordLocation, StringComparison.Ordinal));
    }

    [Fact]
    public void The_embedded_draft_04_resource_is_named_by_its_dollar_id()
    {
        Validator validator = NewValidator(Dialect.Draft202012, EmbeddedDraft04);
        Uri old = new("https://example.com/old.json");

        AssertValid(validator.Evaluate(old, Parse("6")));
        Assert.False(validator.Evaluate(old, Parse("5")).Valid);
    }

    // "id" is not the identifier keyword of 2020-12, so a subschema with "id" and no "$id" is not the root of an embedded resource.
    // The reference to old.json names nothing.
    [Fact]
    public void A_draft_04_id_does_not_identify_a_resource_embedded_in_a_2020_12_resource()
    {
        string schemaText = EmbeddedDraft04.Replace("\"$id\": \"old.json\"", "\"id\": \"old.json\"", StringComparison.Ordinal);
        Validator validator = NewValidator(Dialect.Draft202012, schemaText);

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "n": 6 }""")));
    }

    // The same subschema with no reference to it. It is a 2020-12 subschema, and 2020-12 Core 8.1.1 allows "$schema" only in the
    // root of a schema resource.
    [Fact]
    public void A_schema_keyword_beside_a_draft_04_id_in_a_2020_12_subschema_is_refused()
    {
        string schemaText = $$"""
            {
              "$schema": "{{Draft202012}}",
              "$defs": { "old": { "id": "old.json", "$schema": "{{Draft04}}", "minimum": 5 } }
            }
            """;
        Validator validator = NewValidator(Dialect.Draft202012, schemaText);

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse("1")));
    }

    // A 2019-09 document embeds a draft-03 resource. "$id" is the identifier keyword of 2019-09, so it names the resource. Inside
    // it "$schema" makes draft-03, where "divisibleBy" is a keyword (draft-03 5.24). In 2019-09 "divisibleBy" is an unknown keyword
    // and checks nothing, so a failure for 4 shows the resource is read as draft-03.
    private const string EmbeddedDraft03In201909 = $$"""
        {
          "$schema": "{{Draft201909}}",
          "properties": { "n": { "$ref": "old.json" } },
          "$defs": {
            "old": { "$id": "old.json", "$schema": "{{Draft03}}", "divisibleBy": 3 }
          }
        }
        """;

    [Fact]
    public void A_2019_09_document_embeds_a_draft_03_resource_identified_by_dollar_id()
    {
        AssertValid(Evaluate(EmbeddedDraft03In201909, """{ "n": 3 }"""));
        AssertHasUnit(Evaluate(EmbeddedDraft03In201909, """{ "n": 4 }"""), "/properties/n/$ref", "/n");
    }

    // A draft-03 document embeds a 2020-12 resource. "id" is the identifier keyword of draft-03, so it names the resource. Inside
    // it "$schema" makes 2020-12, where "exclusiveMinimum" is a number (2020-12 Validation 6.2.5). In draft-03 it is a boolean.
    private const string Embedded202012InDraft03 = $$"""
        {
          "$schema": "{{Draft03}}",
          "properties": { "n": { "$ref": "new.json" } },
          "definitions": {
            "new": { "id": "new.json", "$schema": "{{Draft202012}}", "exclusiveMinimum": 5 }
          }
        }
        """;

    [Fact]
    public void A_draft_03_document_embeds_a_2020_12_resource_identified_by_id()
    {
        AssertValid(Evaluate(Embedded202012InDraft03, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(Embedded202012InDraft03, """{ "n": 5 }"""), "/properties/n/$ref", "/n");
    }

    // "$id" is not the identifier keyword of draft-03, so in a draft-03 resource a subschema with "$id" and no "id" is not the root
    // of an embedded resource. The reference to new.json names nothing.
    [Fact]
    public void A_dollar_id_does_not_identify_a_resource_embedded_in_a_draft_03_resource()
    {
        string schemaText = Embedded202012InDraft03.Replace("\"id\": \"new.json\"", "\"$id\": \"new.json\"", StringComparison.Ordinal);
        Validator validator = NewValidator(Dialect.Draft202012, schemaText);

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "n": 6 }""")));
    }

    // Inside the embedded draft-04 resource, draft-04 decides. A nested schema is identified by "id" (draft-04 Core 7.2.2), resolved
    // against the base URI the enclosing "$id" gave the resource: sub/old.json, so inner.json is sub/inner.json.
    private const string NestedInEmbeddedDraft04 = $$"""
        {
          "$schema": "{{Draft202012}}",
          "properties": {
            "n": { "$ref": "sub/inner.json" }
          },
          "$defs": {
            "old": {
              "$id": "sub/old.json",
              "$schema": "{{Draft04}}",
              "definitions": {
                "inner": { "id": "inner.json", "minimum": 10, "exclusiveMinimum": true },
                "notAResource": { "$id": "other.json", "type": "string" }
              }
            }
          }
        }
        """;

    [Fact]
    public void A_schema_nested_in_the_embedded_draft_04_resource_is_identified_by_id()
    {
        AssertValid(Evaluate(NestedInEmbeddedDraft04, """{ "n": 11 }"""));
        AssertHasUnit(Evaluate(NestedInEmbeddedDraft04, """{ "n": 10 }"""), "/properties/n/$ref", "/n");
    }

    [Fact]
    public void A_dollar_id_nested_in_the_embedded_draft_04_resource_identifies_nothing()
    {
        string schemaText = NestedInEmbeddedDraft04.Replace("\"$ref\": \"sub/inner.json\"", "\"$ref\": \"sub/other.json\"", StringComparison.Ordinal);
        Validator validator = NewValidator(Dialect.Draft202012, schemaText);

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "n": 1 }""")));
    }

    // An embedded resource of the same dialect as the resource around it: 2020-12 in 2020-12 by "$id", and draft-04 in
    // draft-04 by "id".
    [Fact]
    public void A_2020_12_resource_embedded_in_a_2020_12_resource_is_identified_by_dollar_id()
    {
        string schemaText = $$"""
            {
              "$schema": "{{Draft202012}}",
              "properties": { "n": { "$ref": "same.json" } },
              "$defs": { "same": { "$id": "same.json", "exclusiveMinimum": 5 } }
            }
            """;

        AssertValid(Evaluate(schemaText, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(schemaText, """{ "n": 5 }"""), "/properties/n/$ref/exclusiveMinimum", "/n");
    }

    [Fact]
    public void A_draft_04_resource_embedded_in_a_draft_04_resource_is_identified_by_id()
    {
        string schemaText = $$"""
            {
              "$schema": "{{Draft04}}",
              "properties": { "n": { "$ref": "same.json" } },
              "definitions": { "same": { "id": "same.json", "minimum": 5, "exclusiveMinimum": true } }
            }
            """;

        AssertValid(Evaluate(schemaText, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(schemaText, """{ "n": 5 }"""), "/properties/n/$ref", "/n");
    }

    // The root of the embedded draft-04 resource has both "$id", the identifier keyword of the enclosing 2020-12 resource, and "id",
    // the identifier keyword of its own dialect, with different values. The standard leaves this open, and the library does this:
    // "$id" names the resource. The root "id" names no resource and does not change the base URI of the schemas
    // inside. A plain-name fragment in the root "id" names the root in the resource "$id" names.
    private static string BothIdentifiers(string idValue, string reference)
    {
        return $$"""
            {
              "$schema": "{{Draft202012}}",
              "properties": { "n": { "$ref": "{{reference}}" } },
              "$defs": {
                "old": {
                  "$id": "old.json",
                  "id": "{{idValue}}",
                  "$schema": "{{Draft04}}",
                  "minimum": 5,
                  "exclusiveMinimum": true,
                  "definitions": { "inner": { "id": "inner.json", "maximum": 7 } }
                }
              }
            }
            """;
    }

    [Fact]
    public void With_both_identifiers_the_dollar_id_names_the_embedded_resource()
    {
        string schemaText = BothIdentifiers("other/x.json", "old.json");

        AssertValid(Evaluate(schemaText, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(schemaText, """{ "n": 5 }"""), "/properties/n/$ref", "/n");
    }

    [Fact]
    public void With_both_identifiers_the_root_id_names_nothing()
    {
        Validator validator = NewValidator(Dialect.Draft202012, BothIdentifiers("other/x.json", "other/x.json"));

        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "n": 6 }""")));
    }

    [Fact]
    public void With_both_identifiers_a_nested_id_resolves_against_the_dollar_id()
    {
        string schemaText = BothIdentifiers("other/x.json", "inner.json");

        AssertValid(Evaluate(schemaText, """{ "n": 7 }"""));
        AssertHasUnit(Evaluate(schemaText, """{ "n": 8 }"""), "/properties/n/$ref/maximum", "/n");
        Validator validator = NewValidator(Dialect.Draft202012, BothIdentifiers("other/x.json", "other/inner.json"));
        Assert.Throws<UnresolvableReferenceException>(() => validator.Evaluate(SchemaUri, Parse("""{ "n": 7 }""")));
    }

    [Fact]
    public void With_both_identifiers_a_plain_name_in_the_root_id_names_the_root_in_the_dollar_id_resource()
    {
        string schemaText = BothIdentifiers("#here", "old.json#here");

        AssertValid(Evaluate(schemaText, """{ "n": 6 }"""));
        AssertHasUnit(Evaluate(schemaText, """{ "n": 5 }"""), "/properties/n/$ref", "/n");
    }

    // A plain name in the identifier of the enclosing dialect, on the root of an embedded resource of another dialect. In draft-03
    // and draft-04 an "id" of the form path#name starts a resource at path and names its schema there (draft-04 Core 7.2.2). The
    // draft-03 "id" names the resource child and its root here. Inside it "$schema" makes 2020-12, which reads plain names only from
    // "$anchor", so the name must come from the enclosing dialect's identifier.
    private static readonly Uri PlainNameRetrievalUri = new("https://example.org/root");

    private static readonly Uri PlainNameUri = new("https://example.org/child#here");

    private static readonly Uri PlainNameResourceUri = new("https://example.org/child");

    private static string PlainNameInEnclosingIdentifier(string enclosingMetaSchema, string embeddedMetaSchema, string constraint = "\"const\": 1")
    {
        return $$"""
            {
              "$schema": "{{enclosingMetaSchema}}",
              "definitions": {
                "s": { "id": "child#here", "$schema": "{{embeddedMetaSchema}}", {{constraint}} }
              }
            }
            """;
    }

    private static Validator NewPlainNameValidator(string schemaText)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        validator.AddSchema(PlainNameRetrievalUri, schemaText);
        return validator;
    }

    [Fact]
    public void A_plain_name_in_a_draft_03_id_names_the_root_of_an_embedded_2020_12_resource_and_1_is_valid()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft03, Draft202012));

        AssertValid(validator.Evaluate(PlainNameUri, Parse("1")));
    }

    [Fact]
    public void A_plain_name_in_a_draft_03_id_names_the_root_of_an_embedded_2020_12_resource_and_2_is_not_valid()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft03, Draft202012));

        AssertHasUnit(validator.Evaluate(PlainNameUri, Parse("2")), "/const", "");
    }

    [Fact]
    public void The_path_of_a_draft_03_id_with_a_plain_name_names_the_embedded_2020_12_resource()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft03, Draft202012));

        AssertValid(validator.Evaluate(PlainNameResourceUri, Parse("1")));
        AssertHasUnit(validator.Evaluate(PlainNameResourceUri, Parse("2")), "/const", "");
    }

    // The same with an embedded 2019-09 resource, which also reads plain names only from "$anchor".
    [Fact]
    public void A_plain_name_in_a_draft_03_id_names_the_root_of_an_embedded_2019_09_resource()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft03, Draft201909));

        AssertValid(validator.Evaluate(PlainNameUri, Parse("1")));
        AssertHasUnit(validator.Evaluate(PlainNameUri, Parse("2")), "/const", "");
    }

    // A draft-04 resource allows "$schema" only at the root of the document, so a subschema with "$schema" is refused, whatever its
    // "id" holds. The "$schema" is not read and the subschema stays draft-04.
    [Fact]
    public void A_schema_keyword_beside_a_draft_04_id_with_a_plain_name_in_a_draft_04_subschema_is_refused()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft04, Draft202012));

        Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(PlainNameUri, Parse("1")));
    }

    // Both resources draft-03, which has no "const", so "enum" checks the value. The
    // embedded resource's own dialect also reads a plain name from "id".
    [Fact]
    public void A_plain_name_in_a_draft_03_id_names_the_root_of_an_embedded_draft_03_resource()
    {
        Validator validator = NewPlainNameValidator(PlainNameInEnclosingIdentifier(Draft03, Draft03, "\"enum\": [1]"));

        AssertValid(validator.Evaluate(PlainNameUri, Parse("1")));
        AssertHasUnit(validator.Evaluate(PlainNameUri, Parse("2")), "/enum", "");
        AssertValid(validator.Evaluate(PlainNameResourceUri, Parse("1")));
    }

    // A document root is never a meta-schema under a URI that only the identifier keyword of another dialect would give it. The root
    // below is draft-03, which reads "id" and not "$id", so its
    // "$id": "m" does not name it https://example.org/m. The definition "m" does. "d" names the meta-schema "b", "b" names the
    // meta-schema "m", and "m" is 2020-12, so "d" is a 2020-12 resource and "const" applies, in both
    // orders of "b" and "m" in "definitions". If "b" took the root as its meta-schema, "b" and "d" would be read as draft-03, which
    // has no "const".

    private static readonly Uri MetaSchemaChainRootUri = new("https://example.org/root");

    private static readonly Uri MetaSchemaChainSchemaUri = new("https://example.org/d");

    private static readonly Uri MetaSchemaChainMetaSchemaUri = new("https://example.org/m");

    private const string MetaSchemaChainB = "\"b\": { \"id\": \"b#here\", \"$schema\": \"https://example.org/m\" }";

    private const string MetaSchemaChainM = "\"m\": { \"id\": \"m\", \"$schema\": \"https://json-schema.org/draft/2020-12/schema\" }";

    private const string MetaSchemaChainD = "\"d\": { \"id\": \"d\", \"$schema\": \"https://example.org/b#here\", \"const\": 1, \"examples\": [1] }";

    private static string MetaSchemaChain(bool rootIdentifier, bool bBeforeM)
    {
        string identifier = rootIdentifier ? "\"$id\": \"m\", " : string.Empty;
        string definitions = bBeforeM
            ? $"{MetaSchemaChainB}, {MetaSchemaChainM}, {MetaSchemaChainD}"
            : $"{MetaSchemaChainM}, {MetaSchemaChainB}, {MetaSchemaChainD}";
        return $$"""{ "$schema": "{{Draft03}}", {{identifier}}"definitions": { {{definitions}} } }""";
    }

    private static Validator NewMetaSchemaChainValidator(bool rootIdentifier, bool bBeforeM)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        validator.AddSchema(MetaSchemaChainRootUri, MetaSchemaChain(rootIdentifier, bBeforeM));
        return validator;
    }

    private static void AssertMetaSchemaChainBasic(Validator oneValidator, Validator twoValidator)
    {
        EvaluationResult one = oneValidator.Evaluate(MetaSchemaChainSchemaUri, Parse("1"), OutputFormat.Basic);
        AssertValid(one);
        JsonElement? examples = one.GetExamples("");
        Assert.NotNull(examples);
        Assert.Equal("[1]", examples.Value.GetRawText());

        AssertHasUnit(twoValidator.Evaluate(MetaSchemaChainSchemaUri, Parse("2"), OutputFormat.Basic), "/const", "");
    }

    private static void AssertMetaSchemaChainTwoArguments(Validator validator)
    {
        AssertValid(validator.Evaluate(MetaSchemaChainSchemaUri, Parse("1")));
        AssertHasUnit(validator.Evaluate(MetaSchemaChainSchemaUri, Parse("2")), "/const", "");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_draft_03_root_is_not_a_meta_schema_under_its_dollar_id_with_basic_output(bool rootIdentifier, bool bBeforeM)
    {
        AssertMetaSchemaChainBasic(NewMetaSchemaChainValidator(rootIdentifier, bBeforeM), NewMetaSchemaChainValidator(rootIdentifier, bBeforeM));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void A_draft_03_root_is_not_a_meta_schema_under_its_dollar_id_with_two_argument_evaluate(bool rootIdentifier, bool bBeforeM)
    {
        AssertMetaSchemaChainTwoArguments(NewMetaSchemaChainValidator(rootIdentifier, bBeforeM));
    }

    // The same across two documents. The meta-schema "m" is its own document at https://example.org/m. The "$id" of the draft-03
    // root does not name the root https://example.org/m, so "b" takes the document "m" as its meta-schema, also when the draft-03
    // root is added first.

    private const string MetaSchemaChainSplitRoot = $$"""{ "$schema": "{{Draft03}}", "$id": "m", "definitions": { {{MetaSchemaChainB}}, {{MetaSchemaChainD}} } }""";

    private const string MetaSchemaChainSplitMetaSchema = """{ "$schema": "https://json-schema.org/draft/2020-12/schema" }""";

    private static Validator NewMetaSchemaChainSplitValidator(bool rootFirst)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        if (rootFirst)
        {
            validator.AddSchema(MetaSchemaChainRootUri, MetaSchemaChainSplitRoot);
            validator.AddSchema(MetaSchemaChainMetaSchemaUri, MetaSchemaChainSplitMetaSchema);
        }
        else
        {
            validator.AddSchema(MetaSchemaChainMetaSchemaUri, MetaSchemaChainSplitMetaSchema);
            validator.AddSchema(MetaSchemaChainRootUri, MetaSchemaChainSplitRoot);
        }

        return validator;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_draft_03_root_in_another_document_is_not_a_meta_schema_under_its_dollar_id_with_basic_output(bool rootFirst)
    {
        AssertMetaSchemaChainBasic(NewMetaSchemaChainSplitValidator(rootFirst), NewMetaSchemaChainSplitValidator(rootFirst));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_draft_03_root_in_another_document_is_not_a_meta_schema_under_its_dollar_id_with_two_argument_evaluate(bool rootFirst)
    {
        AssertMetaSchemaChainTwoArguments(NewMetaSchemaChainSplitValidator(rootFirst));
    }

    // The same with one more meta-schema between. A 2020-12 document names https://example.org/x as its
    // meta-schema, and the document x names https://example.org/m. The draft-03 root is not at https://example.org/m, so the document
    // "m" decides, and x and the schema are 2020-12, in every order of adding the four documents.
    public static TheoryData<int> OrdersOfFourDocuments()
    {
        TheoryData<int> orders = [];
        for (int order = 0; order < 24; order++)
        {
            orders.Add(order);
        }

        return orders;
    }

    [Theory]
    [MemberData(nameof(OrdersOfFourDocuments))]
    public void A_draft_03_root_not_walked_yet_is_not_a_meta_schema_under_its_dollar_id_in_any_order_of_adding(int order)
    {
        Uri schemaUri = new("https://example.org/s");
        List<(Uri Uri, string Text)> remaining =
        [
            (schemaUri, """{ "$schema": "https://example.org/x", "const": 1 }"""),
            (new Uri("https://example.org/x"), """{ "$schema": "https://example.org/m" }"""),
            (MetaSchemaChainRootUri, $$"""{ "$schema": "{{Draft03}}", "$id": "m" }"""),
            (MetaSchemaChainMetaSchemaUri, MetaSchemaChainSplitMetaSchema),
        ];

        // The order is the permutation with this index in the factorial number system.
        Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft202012, AssertFormat = false });
        int rest = order;
        for (int count = remaining.Count; count > 0; count--)
        {
            int factorial = Enumerable.Range(1, count - 1).Aggregate(1, (product, factor) => product * factor);
            (Uri uri, string text) = remaining[rest / factorial];
            remaining.RemoveAt(rest / factorial);
            rest %= factorial;
            validator.AddSchema(uri, text);
        }

        AssertValid(validator.Evaluate(schemaUri, Parse("1")));
        AssertHasUnit(validator.Evaluate(schemaUri, Parse("2")), "/const", "");
    }
}
