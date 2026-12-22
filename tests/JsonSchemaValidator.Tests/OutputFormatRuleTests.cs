using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The rules of the output formats and the annotations, by the JSON Schema 2020-12 standard, with the library's choice where the
/// standard leaves one open. Each nested class covers one group of rules: the public members, the members every format
/// uses, the rules that hold in every tree, what is successfully evaluated and what is retained, which keyword produces
/// which annotation, Flag and Basic, <c>examples</c> and <c>default</c>, and compatibility and exceptions.
/// <para>
/// The helpers in this file are private to this class and its nested classes, so they cannot clash with other test files.
/// The order of units in a list is not fixed, so no test depends on it.
/// </para>
/// </summary>
public static partial class OutputFormatRuleTests
{
    private static readonly Uri SchemaUri = new("https://example.com/s");

    private const string AbsolutePrefix = "https://example.com/s#";

    // The four formats, and the three that collect annotations.
    private static readonly OutputFormat[] AllFormats = [OutputFormat.Flag, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    private static readonly OutputFormat[] CollectingFormats = [OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    // A meta-schema whose vocabularies are Core and Applicator only, so Validation, Meta-Data, Format and Content are not in effect.
    private const string CoreAndApplicatorMetaSchemaUri = "https://example.com/m";

    private const string CoreAndApplicatorMetaSchema = """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "https://example.com/m",
          "$vocabulary": {
            "https://json-schema.org/draft/2020-12/vocab/core": true,
            "https://json-schema.org/draft/2020-12/vocab/applicator": true
          }
        }
        """;

    // A meta-schema whose only vocabulary is Core.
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

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    // A JsonElement parsed with comments and trailing commas allowed. Its raw text keeps them.
    private static JsonElement ParseLenient(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        return document.RootElement.Clone();
    }

    // A validator that holds the two meta-schemas above and the schema under test, at https://example.com/s.
    private static Validator CreateValidator(string schemaText, ValidatorOptions? options = null)
    {
        Validator validator = new(options ?? new ValidatorOptions());
        validator.AddSchema(new Uri(CoreAndApplicatorMetaSchemaUri), CoreAndApplicatorMetaSchema);
        validator.AddSchema(new Uri(CoreOnlyMetaSchemaUri), CoreOnlyMetaSchema);
        validator.AddSchema(SchemaUri, schemaText);
        return validator;
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson, OutputFormat outputFormat, ValidatorOptions? options = null)
    {
        return CreateValidator(schemaText, options).Evaluate(SchemaUri, Parse(instanceJson), outputFormat);
    }

    private static EvaluationResult EvaluateTwoArgument(string schemaText, string instanceJson, ValidatorOptions? options = null)
    {
        return CreateValidator(schemaText, options).Evaluate(SchemaUri, Parse(instanceJson));
    }

    /// <summary>
    /// Every unit of the lists and every unit nested under them, with its depth (0 for a unit of the given list) and the
    /// unit that holds it. Walked with a stack, not by recursion.
    /// </summary>
    private static List<(OutputUnit Unit, int Depth, OutputUnit? Parent)> Walk(IReadOnlyList<OutputUnit> units)
    {
        List<(OutputUnit Unit, int Depth, OutputUnit? Parent)> found = [];
        Stack<(OutputUnit Unit, int Depth, OutputUnit? Parent)> pending = new();
        foreach (OutputUnit unit in units)
        {
            pending.Push((unit, 0, null));
        }

        while (pending.Count > 0)
        {
            (OutputUnit unit, int depth, OutputUnit? parent) = pending.Pop();
            found.Add((unit, depth, parent));
            foreach (OutputUnit child in unit.Errors)
            {
                pending.Push((child, depth + 1, unit));
            }

            foreach (OutputUnit child in unit.Annotations)
            {
                pending.Push((child, depth + 1, unit));
            }
        }

        return found;
    }

    /// <summary>
    /// Every unit of the result, in <see cref="EvaluationResult.Errors"/> and <see cref="EvaluationResult.Annotations"/>, at any depth.
    /// </summary>
    private static List<OutputUnit> AllUnits(EvaluationResult result)
    {
        return Walk(result.Errors).Concat(Walk(result.Annotations)).Select(entry => entry.Unit).ToList();
    }

    private static List<OutputUnit> UnitsAt(EvaluationResult result, string keywordLocation, string instanceLocation)
    {
        return AllUnits(result).Where(unit => unit.KeywordLocation == keywordLocation && unit.InstanceLocation == instanceLocation).ToList();
    }

    /// <summary>
    /// The one unit with this keyword location, instance location and absolute keyword location.
    /// </summary>
    private static OutputUnit SingleUnit(EvaluationResult result, string keywordLocation, string instanceLocation, string absoluteKeywordLocation)
    {
        return Assert.Single(UnitsAt(result, keywordLocation, instanceLocation), unit => unit.AbsoluteKeywordLocation == absoluteKeywordLocation);
    }

    /// <summary>
    /// The nested results of a unit: <see cref="OutputUnit.Errors"/> when it failed, <see cref="OutputUnit.Annotations"/> when it passed.
    /// </summary>
    private static IReadOnlyList<OutputUnit> NestedResults(OutputUnit unit)
    {
        return unit.Valid ? unit.Annotations : unit.Errors;
    }

    /// <summary>
    /// The top-level units of a result: <see cref="EvaluationResult.Errors"/> when it failed, <see cref="EvaluationResult.Annotations"/> when it passed.
    /// </summary>
    private static IReadOnlyList<OutputUnit> TopLevelUnits(EvaluationResult result)
    {
        return result.Valid ? result.Annotations : result.Errors;
    }

    /// <summary>
    /// The keyword a unit stands for: the last reference token of its keyword location, with ~1 read as / and ~0 as ~.
    /// </summary>
    private static string KeywordName(OutputUnit unit)
    {
        string location = unit.KeywordLocation;
        string lastToken = location[(location.LastIndexOf('/') + 1)..];
        return lastToken.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
    }

    /// <summary>
    /// The raw text of a unit's annotation. Every annotation is in its strict form, so the raw text is
    /// compact RFC 8259 JSON and two equal values built from the same text have the same raw text.
    /// </summary>
    private static string AnnotationText(OutputUnit unit)
    {
        Assert.True(unit.Annotation.HasValue, $"The unit {unit.KeywordLocation} at '{unit.InstanceLocation}' has no annotation.");
        return unit.Annotation.Value.GetRawText();
    }

    private static string ErrorKey(OutputUnit unit)
    {
        return $"{unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {unit.Error}";
    }

    private static string AnnotationKey(OutputUnit unit)
    {
        return $"{unit.KeywordLocation} | {unit.AbsoluteKeywordLocation} | {unit.InstanceLocation} | {AnnotationText(unit)}";
    }

    private static List<string> Sorted(IEnumerable<string> values)
    {
        return values.OrderBy(value => value, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The pairs of keyword location and instance location of the units, sorted, so that two lists can be compared in any order.
    /// </summary>
    private static List<string> LocationPairs(IEnumerable<OutputUnit> units)
    {
        return Sorted(units.Select(unit => $"{unit.KeywordLocation} @ {unit.InstanceLocation}"));
    }

    /// <summary>
    /// The pairs of keyword name and annotation raw text of the retained annotations in Basic, sorted.
    /// </summary>
    private static List<string> BasicAnnotationTriples(EvaluationResult result)
    {
        return Sorted(result.Annotations.Select(unit => $"{unit.KeywordLocation} @ {unit.InstanceLocation} = {AnnotationText(unit)}"));
    }

    /// <summary>
    /// Checks the rules in <see cref="TreeRules"/> on a Verbose result, as far as they can be read from the tree alone, and
    /// the rules of every member of a unit. In Verbose the top-level units are keyword nodes of the root schema, their nested
    /// results are schema nodes, and those hold keyword nodes again. The one exception is a root schema that is a
    /// boolean: for <c>false</c> the result holds one unit, the boolean schema itself, and for <c>true</c> none.
    /// </summary>
    private static void AssertVerboseTreeRules(EvaluationResult result)
    {
        Assert.Equal(OutputFormat.Verbose, result.OutputFormat);
        Assert.True(result.AnnotationsCollected);
        Assert.NotNull(result.Errors);
        Assert.NotNull(result.Annotations);

        // At the top too, Annotations is empty when Valid is false, and Errors is empty when Valid is true.
        Assert.Empty(result.Valid ? result.Errors : result.Annotations);

        IReadOnlyList<OutputUnit> top = TopLevelUnits(result);

        // The root schema passed when every one of its keyword nodes passed.
        Assert.Equal(result.Valid, top.All(unit => unit.Valid));

        bool rootIsBooleanFalse = top.Count == 1 && top[0].KeywordLocation.Length == 0;
        if (rootIsBooleanFalse)
        {
            OutputUnit root = top[0];
            Assert.False(result.Valid);
            Assert.False(root.Valid);
            Assert.False(string.IsNullOrEmpty(root.Error));
            Assert.Empty(root.Errors);
            Assert.Empty(root.Annotations);
            Assert.Null(root.Annotation);
            return;
        }

        foreach ((OutputUnit unit, int depth, OutputUnit? parent) in Walk(top))
        {
            bool isKeywordNode = depth % 2 == 0;
            IReadOnlyList<OutputUnit> nested = NestedResults(unit);

            Assert.NotNull(unit.KeywordLocation);
            Assert.NotNull(unit.InstanceLocation);
            Assert.False(string.IsNullOrEmpty(unit.AbsoluteKeywordLocation));
            Assert.Contains('#', unit.AbsoluteKeywordLocation);
            Assert.NotNull(unit.Errors);
            Assert.NotNull(unit.Annotations);

            // Nested results are in Errors when the unit failed and in Annotations when it passed.
            Assert.Empty(unit.Valid ? unit.Errors : unit.Annotations);

            // An annotation is never a JsonElement with no value.
            if (unit.Annotation is JsonElement annotation)
            {
                Assert.NotEqual(JsonValueKind.Undefined, annotation.ValueKind);
            }

            // A unit that passed has no Error. "Error" is never empty.
            if (unit.Valid)
            {
                Assert.Null(unit.Error);
            }

            if (unit.Error is not null)
            {
                Assert.NotEqual(string.Empty, unit.Error);
            }

            if (isKeywordNode)
            {
                // A failed keyword node has Error.
                if (!unit.Valid)
                {
                    Assert.False(string.IsNullOrEmpty(unit.Error), $"The failed keyword node {unit.KeywordLocation} at '{unit.InstanceLocation}' has no Error.");
                }

                // A keyword node is one reference token below its schema node, at the same place in the instance.
                string schemaKeywordLocation = parent?.KeywordLocation ?? string.Empty;
                string schemaInstanceLocation = parent?.InstanceLocation ?? string.Empty;
                Assert.StartsWith(schemaKeywordLocation + "/", unit.KeywordLocation, StringComparison.Ordinal);
                Assert.DoesNotContain('/', unit.KeywordLocation[(schemaKeywordLocation.Length + 1)..]);
                Assert.Equal(schemaInstanceLocation, unit.InstanceLocation);
            }
            else
            {
                // A schema node stands for a schema, not a keyword, so it has no annotation of its own.
                Assert.Null(unit.Annotation);

                // A schema node sits at or below the keyword location of the keyword node that applied it.
                Assert.StartsWith(parent!.KeywordLocation, unit.KeywordLocation, StringComparison.Ordinal);

                if (nested.Count > 0)
                {
                    // An object schema's node passed when every one of its keyword nodes passed.
                    Assert.Equal(nested.All(child => child.Valid), unit.Valid);

                    // An object schema node never has Error.
                    Assert.Null(unit.Error);
                }
                else if (!unit.Valid)
                {
                    // A schema node with no keyword nodes that failed is the boolean schema false, which has Error.
                    Assert.False(string.IsNullOrEmpty(unit.Error), $"The failed schema node {unit.KeywordLocation} at '{unit.InstanceLocation}' has no Error.");
                }
            }
        }
    }

    /// <summary>
    /// Checks on a Detailed result that its units all passed or all failed, that nested results are in the right list, that every
    /// failed unit with no nested results has a message, and that a failed unit has no annotation.
    /// </summary>
    private static void AssertDetailedTreeRules(EvaluationResult result)
    {
        Assert.Equal(OutputFormat.Detailed, result.OutputFormat);
        Assert.True(result.AnnotationsCollected);
        Assert.Empty(result.Valid ? result.Errors : result.Annotations);
        if (!result.Valid)
        {
            Assert.NotEmpty(result.Errors);
        }

        foreach ((OutputUnit unit, _, _) in Walk(TopLevelUnits(result)))
        {
            Assert.NotNull(unit.Errors);
            Assert.NotNull(unit.Annotations);

            // Every unit of a failed Detailed result failed, and a valid one keeps only units that passed.
            Assert.Equal(result.Valid, unit.Valid);

            // Nested results are in Errors when the unit failed and in Annotations when it passed.
            Assert.Empty(unit.Valid ? unit.Errors : unit.Annotations);

            if (unit.Valid)
            {
                Assert.Null(unit.Error);
            }
            else
            {
                // In Detailed an annotation is shown only when it is retained, and a failed result retains none.
                Assert.Null(unit.Annotation);

                // Every failed unit with no nested results has a message.
                if (unit.Errors.Count == 0)
                {
                    Assert.False(string.IsNullOrEmpty(unit.Error));
                }
            }

            if (unit.Error is not null)
            {
                Assert.NotEqual(string.Empty, unit.Error);
            }
        }
    }

    /// <summary>
    /// The formats never disagree about one evaluation. Evaluates the instance with the two-argument call and in
    /// each of the four formats, on one validator, and checks the validity, the errors and the annotations.
    /// </summary>
    private static void AssertFormatsAgree(string schemaText, string instanceJson, ValidatorOptions? options = null)
    {
        Validator validator = CreateValidator(schemaText, options);
        JsonElement instance = Parse(instanceJson);

        EvaluationResult twoArgument = validator.Evaluate(SchemaUri, instance);
        EvaluationResult flag = validator.Evaluate(SchemaUri, instance, OutputFormat.Flag);
        EvaluationResult basic = validator.Evaluate(SchemaUri, instance, OutputFormat.Basic);
        EvaluationResult detailed = validator.Evaluate(SchemaUri, instance, OutputFormat.Detailed);
        EvaluationResult verbose = validator.Evaluate(SchemaUri, instance, OutputFormat.Verbose);

        // Valid is the same in all four formats, and from the two-argument call.
        Assert.Equal(twoArgument.Valid, flag.Valid);
        Assert.Equal(twoArgument.Valid, basic.Valid);
        Assert.Equal(twoArgument.Valid, detailed.Valid);
        Assert.Equal(twoArgument.Valid, verbose.Valid);

        // Every unit of Basic Errors, from either Basic call, is a unit of the Verbose tree with Valid false and the same four values.
        List<OutputUnit> verboseUnits = AllUnits(verbose);
        HashSet<string> failedVerboseKeys = verboseUnits.Where(unit => !unit.Valid).Select(ErrorKey).ToHashSet(StringComparer.Ordinal);
        foreach (OutputUnit unit in twoArgument.Errors.Concat(basic.Errors))
        {
            Assert.Contains(ErrorKey(unit), failedVerboseKeys);
        }

        // Every unit of a Detailed tree whose Valid is false and that has no nested results is a unit of Basic Errors.
        HashSet<string> basicErrorKeys = basic.Errors.Select(ErrorKey).ToHashSet(StringComparer.Ordinal);
        foreach (OutputUnit unit in AllUnits(detailed).Where(unit => !unit.Valid && unit.Errors.Count == 0 && unit.Annotations.Count == 0))
        {
            Assert.Contains(ErrorKey(unit), basicErrorKeys);
        }

        // The units with an Annotation in a Detailed tree are exactly the units of Basic Annotations, with the same three
        // locations and value, and each is in the Verbose tree with the same value.
        List<string> detailedAnnotationKeys = Sorted(AllUnits(detailed).Where(unit => unit.Annotation.HasValue).Select(AnnotationKey));
        List<string> basicAnnotationKeys = Sorted(basic.Annotations.Select(AnnotationKey));
        Assert.Equal(basicAnnotationKeys, detailedAnnotationKeys);
        HashSet<string> verboseAnnotationKeys = verboseUnits.Where(unit => unit.Annotation.HasValue).Select(AnnotationKey).ToHashSet(StringComparer.Ordinal);
        foreach (string key in basicAnnotationKeys)
        {
            Assert.Contains(key, verboseAnnotationKeys);
        }

        // GetExamples gives the same array for all three formats that collect annotations, at every place a unit names.
        IEnumerable<string> places = verboseUnits.Select(unit => unit.InstanceLocation).Append(string.Empty).Distinct(StringComparer.Ordinal);
        foreach (string place in places)
        {
            string? fromBasic = basic.GetExamples(place)?.GetRawText();
            Assert.Equal(fromBasic, detailed.GetExamples(place)?.GetRawText());
            Assert.Equal(fromBasic, verbose.GetExamples(place)?.GetRawText());
        }

        // A result whose Valid is false has no retained annotation.
        if (!basic.Valid)
        {
            Assert.Empty(basic.Annotations);
            Assert.DoesNotContain(AllUnits(detailed), unit => unit.Annotation.HasValue);
        }
    }
}
