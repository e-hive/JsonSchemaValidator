using System.Text.Json;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The output formats never disagree about one evaluation. This is checked between Basic and Verbose, and between Basic and
/// Detailed, on every instance of every official validation test the validation runner runs, for each of its six
/// dialects, required and optional. They use only the public API.
/// They read the official test data but are not official tests, so they carry no <c>OfficialTests</c> trait and run
/// with the project's own tests. Run only these with: dotnet test --filter "CrossCheck=BasicAndVerbose" or
/// dotnet test --filter "CrossCheck=BasicAndDetailed"
/// </summary>
public class OutputFormatCrossCheckTests
{
    private const int MostFailuresShown = 50;

    private readonly ITestOutputHelper output;

    public OutputFormatCrossCheckTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>
    /// The rows of both cross-checks: each dialect the validation runner covers, with the number of official
    /// validation tests, required and optional, that the runner has for it. Each test has one instance.
    /// </summary>
    public static TheoryData<Dialect, int> Dialects => new()
    {
        { Dialect.Draft202012, 2172 + 211 },
        { Dialect.Draft201909, 2129 + 192 },
        { Dialect.Draft07, 1732 + 157 },
        { Dialect.Draft06, 1265 + 117 },
        { Dialect.Draft04, 942 + 112 },
        { Dialect.Draft03, 974 + 115 },
    };

    [Theory]
    [MemberData(nameof(Dialects))]
    [Trait("CrossCheck", "BasicAndVerbose")]
    public void Basic_and_Verbose_agree_on_every_official_validation_test_instance(Dialect dialect, int expectedInstances)
    {
        CheckEveryInstance(dialect, expectedInstances, OutputFormat.Verbose, CheckBasicAndVerbose);
    }

    [Theory]
    [MemberData(nameof(Dialects))]
    [Trait("CrossCheck", "BasicAndDetailed")]
    public void Basic_and_Detailed_agree_on_every_official_validation_test_instance(Dialect dialect, int expectedInstances)
    {
        CheckEveryInstance(dialect, expectedInstances, OutputFormat.Detailed, CheckBasicAndDetailed);
    }

    /// <summary>
    /// For each instance, three calls on one validator: the two-argument <c>Evaluate</c>, the overload with
    /// <see cref="OutputFormat.Basic"/>, and the overload with <paramref name="treeFormat"/>. The formats are compared only
    /// for an evaluation that completes in each of them. The library does not specify whether a format meets an
    /// <see cref="InvalidSchemaException"/> for a loop found during evaluation, or an
    /// <see cref="InsufficientExecutionStackException"/>, that another format meets. So when the overload throws one
    /// of those two, the instance is not compared, and it is named in the test output. The official tests need the
    /// two-argument call to complete on every instance, so any exception from it fails the check, as does any other
    /// exception from the overload.
    /// </summary>
    private void CheckEveryInstance(
        Dialect dialect,
        int expectedInstances,
        OutputFormat treeFormat,
        Action<EvaluationResult, EvaluationResult, EvaluationResult, IReadOnlyList<string>, List<string>> check)
    {
        int compared = 0;
        int notCompleted = 0;
        List<string> failures = [];
        foreach (string folder in new[] { OfficialTestSuite.RequiredFolder, OfficialTestSuite.OptionalFolder })
        {
            foreach (OfficialTest officialTest in OfficialTestSuite.GetTests(folder, OfficialTestSuite.VersionOf(dialect)))
            {
                try
                {
                    JsonElement testCase = OfficialTestSuite.GetTestCases(officialTest.Folder, officialTest.File)[officialTest.TestCaseIndex];
                    JsonElement instance = testCase.GetProperty("tests")[officialTest.TestIndex].GetProperty("data");
                    Validator validator = OfficialTestRunner.CreateValidator(testCase, dialect);
                    Uri schemaUri = OfficialTestRunner.TestCaseSchemaRetrievalUri;

                    EvaluationResult basicWithoutAnnotations = validator.Evaluate(schemaUri, instance);
                    EvaluationResult? basic = EvaluateUnlessNotCompleted(validator, schemaUri, instance, OutputFormat.Basic, officialTest);
                    EvaluationResult? tree = EvaluateUnlessNotCompleted(validator, schemaUri, instance, treeFormat, officialTest);
                    if (basic is null || tree is null)
                    {
                        notCompleted++;
                        continue;
                    }

                    List<string> instanceFailures = [];
                    check(basicWithoutAnnotations, basic, tree, InstanceLocations(instance), instanceFailures);
                    failures.AddRange(instanceFailures.Select(failure => $"{officialTest}: {failure}"));
                    compared++;
                }
                catch (Exception) when (NoteWhereItFailed(officialTest, dialect))
                {
                    throw;
                }
            }
        }

        output.WriteLine($"{dialect}: {compared} instances compared, {notCompleted} not completed in every format, {expectedInstances} expected.");

        Assert.Equal(expectedInstances, compared + notCompleted);
        Assert.True(
            failures.Count == 0,
            $"{failures.Count} differences between the formats in {dialect}. The first {Math.Min(failures.Count, MostFailuresShown)}:{Environment.NewLine}"
                + string.Join(Environment.NewLine, failures.Take(MostFailuresShown)));
    }

    private EvaluationResult? EvaluateUnlessNotCompleted(Validator validator, Uri schemaUri, JsonElement instance, OutputFormat outputFormat, OfficialTest officialTest)
    {
        try
        {
            return validator.Evaluate(schemaUri, instance, outputFormat);
        }
        catch (Exception exception) when (exception is InvalidSchemaException or InsufficientExecutionStackException)
        {
            output.WriteLine($"Not compared, {outputFormat} did not complete: {officialTest}: {exception.GetType().Name}: {exception.Message}");
            return null;
        }
    }

    private bool NoteWhereItFailed(OfficialTest officialTest, Dialect dialect)
    {
        output.WriteLine($"The check stopped at {officialTest}, in {dialect}.");
        return false;
    }

    /// <summary>
    /// The agreement between the two Basic calls and Verbose.
    /// </summary>
    private static void CheckBasicAndVerbose(EvaluationResult basicWithoutAnnotations, EvaluationResult basic, EvaluationResult verbose, IReadOnlyList<string> instanceLocations, List<string> failures)
    {
        CheckValidAndCollection(basicWithoutAnnotations, basic, verbose, failures);
        List<OutputUnit> verboseUnits = AllUnits(verbose);

        // Every unit of Basic Errors, from either Basic call, is a unit of the Verbose tree with Valid false and the
        // same KeywordLocation, AbsoluteKeywordLocation, InstanceLocation and Error.
        foreach ((string call, EvaluationResult result) in new[] { ("the two-argument Evaluate", basicWithoutAnnotations), ("Evaluate with Basic", basic) })
        {
            foreach (OutputUnit error in result.Errors)
            {
                if (!verboseUnits.Any(unit => !unit.Valid && SameFourValues(unit, error)))
                {
                    failures.Add($"The error unit {Describe(error)} of {call} is not a unit of the Verbose tree with Valid false and the same four values.");
                }
            }
        }

        // Annotations are compared only between results whose AnnotationsCollected is true. Each unit of Basic
        // Annotations is in the Verbose tree with the same three locations and value. GetExamples gives the same array.
        if (basic.AnnotationsCollected && verbose.AnnotationsCollected)
        {
            foreach (OutputUnit annotation in basic.Annotations)
            {
                if (annotation.Annotation is not JsonElement value)
                {
                    failures.Add($"The unit {Describe(annotation)} of Basic Annotations has no Annotation.");
                    continue;
                }

                if (!verboseUnits.Any(unit => SameThreeLocations(unit, annotation) && unit.Annotation is JsonElement verboseValue && JsonElement.DeepEquals(verboseValue, value)))
                {
                    failures.Add($"The annotation unit {Describe(annotation)} of Basic is not in the Verbose tree with the same three locations and value.");
                }
            }

            CheckSameExamples(basic, verbose, OutputFormat.Verbose, instanceLocations, failures);
        }

        CheckNoRetainedAnnotationWhenNotValid(basic, OutputFormat.Basic, instanceLocations, failures);
        CheckNoRetainedAnnotationWhenNotValid(verbose, OutputFormat.Verbose, instanceLocations, failures);
    }

    /// <summary>
    /// The agreement between the two Basic calls and Detailed.
    /// </summary>
    private static void CheckBasicAndDetailed(EvaluationResult basicWithoutAnnotations, EvaluationResult basic, EvaluationResult detailed, IReadOnlyList<string> instanceLocations, List<string> failures)
    {
        CheckValidAndCollection(basicWithoutAnnotations, basic, detailed, failures);
        List<OutputUnit> detailedUnits = AllUnits(detailed);

        // Every unit of a Detailed tree whose Valid is false and that has no nested results is a unit of Basic Errors,
        // with the same four values. That holds for both Basic calls, so the unit is looked for in each.
        foreach (OutputUnit unit in detailedUnits.Where(unit => !unit.Valid && unit.Errors.Count == 0 && unit.Annotations.Count == 0))
        {
            foreach ((string call, EvaluationResult result) in new[] { ("the two-argument Evaluate", basicWithoutAnnotations), ("Evaluate with Basic", basic) })
            {
                if (!result.Errors.Any(error => SameFourValues(error, unit)))
                {
                    failures.Add($"The failed Detailed unit {Describe(unit)}, which has no nested results, is not a unit of Errors of {call} with the same four values.");
                }
            }
        }

        // The units with an Annotation in a Detailed tree are exactly the units of Basic Annotations, with the same
        // three locations and value. Exactly: each is matched once, in any order.
        if (basic.AnnotationsCollected && detailed.AnnotationsCollected)
        {
            List<OutputUnit> basicLeft = [.. basic.Annotations];
            foreach (OutputUnit unit in detailedUnits.Where(unit => unit.Annotation is not null))
            {
                JsonElement value = unit.Annotation!.Value;
                int found = basicLeft.FindIndex(annotation => SameThreeLocations(annotation, unit) && annotation.Annotation is JsonElement basicValue && JsonElement.DeepEquals(basicValue, value));
                if (found < 0)
                {
                    failures.Add($"The Detailed unit {Describe(unit)} with an Annotation is not a unit of Basic Annotations with the same three locations and value, or is there once too often.");
                    continue;
                }

                basicLeft.RemoveAt(found);
            }

            foreach (OutputUnit annotation in basicLeft)
            {
                failures.Add($"The unit {Describe(annotation)} of Basic Annotations is not a unit with an Annotation in the Detailed tree.");
            }

            CheckSameExamples(basic, detailed, OutputFormat.Detailed, instanceLocations, failures);
        }

        CheckNoRetainedAnnotationWhenNotValid(basic, OutputFormat.Basic, instanceLocations, failures);
        CheckNoRetainedAnnotationWhenNotValid(detailed, OutputFormat.Detailed, instanceLocations, failures);
    }

    /// <summary>
    /// Valid is the same in all four formats. The two-argument Evaluate collects no annotations, and the overload with
    /// Basic, Detailed or Verbose does. Without that check, a library that collected nothing would pass the annotation
    /// comparisons by skipping them.
    /// </summary>
    private static void CheckValidAndCollection(EvaluationResult basicWithoutAnnotations, EvaluationResult basic, EvaluationResult tree, List<string> failures)
    {
        if (basic.Valid != basicWithoutAnnotations.Valid || tree.Valid != basicWithoutAnnotations.Valid)
        {
            failures.Add($"Valid differs: the two-argument Evaluate {basicWithoutAnnotations.Valid}, Basic {basic.Valid}, {tree.OutputFormat} {tree.Valid}.");
        }

        if (basicWithoutAnnotations.AnnotationsCollected || basicWithoutAnnotations.Annotations.Count != 0)
        {
            failures.Add($"The two-argument Evaluate collected annotations: AnnotationsCollected is {basicWithoutAnnotations.AnnotationsCollected}, with {basicWithoutAnnotations.Annotations.Count} units in Annotations.");
        }

        if (!basic.AnnotationsCollected || !tree.AnnotationsCollected)
        {
            failures.Add($"AnnotationsCollected is not true for the overload: Basic {basic.AnnotationsCollected}, {tree.OutputFormat} {tree.AnnotationsCollected}.");
        }
    }

    /// <summary>
    /// GetExamples gives the same array for all three formats that collect annotations, at every place in the instance. The
    /// order between schema locations is not fixed, so the items are compared in any order.
    /// </summary>
    private static void CheckSameExamples(EvaluationResult basic, EvaluationResult tree, OutputFormat treeFormat, IReadOnlyList<string> instanceLocations, List<string> failures)
    {
        foreach (string instanceLocation in instanceLocations)
        {
            JsonElement? basicExamples = basic.GetExamples(instanceLocation);
            JsonElement? treeExamples = tree.GetExamples(instanceLocation);
            if (!SameItemsInAnyOrder(basicExamples, treeExamples))
            {
                failures.Add($"GetExamples(\"{instanceLocation}\") differs: Basic {basicExamples?.GetRawText() ?? "null"}, {treeFormat} {treeExamples?.GetRawText() ?? "null"}.");
            }
        }
    }

    /// <summary>
    /// A result whose Valid is false has no retained annotation. Retained annotations are what the top object's
    /// Annotations and GetExamples show.
    /// </summary>
    private static void CheckNoRetainedAnnotationWhenNotValid(EvaluationResult result, OutputFormat outputFormat, IReadOnlyList<string> instanceLocations, List<string> failures)
    {
        if (result.Valid)
        {
            return;
        }

        if (result.Annotations.Count != 0)
        {
            failures.Add($"{outputFormat} has Valid false and {result.Annotations.Count} units in Annotations.");
        }

        foreach (string instanceLocation in instanceLocations)
        {
            if (result.GetExamples(instanceLocation) is JsonElement examples)
            {
                failures.Add($"{outputFormat} has Valid false and GetExamples(\"{instanceLocation}\") gives {examples.GetRawText()}.");
            }
        }
    }

    private static bool SameItemsInAnyOrder(JsonElement? first, JsonElement? second)
    {
        if (first is null || second is null)
        {
            return first is null && second is null;
        }

        if (first.Value.ValueKind != JsonValueKind.Array || second.Value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        List<JsonElement> secondLeft = [.. second.Value.EnumerateArray()];
        foreach (JsonElement item in first.Value.EnumerateArray())
        {
            int found = secondLeft.FindIndex(candidate => JsonElement.DeepEquals(candidate, item));
            if (found < 0)
            {
                return false;
            }

            secondLeft.RemoveAt(found);
        }

        return secondLeft.Count == 0;
    }

    private static bool SameThreeLocations(OutputUnit first, OutputUnit second)
    {
        return first.KeywordLocation == second.KeywordLocation
            && first.AbsoluteKeywordLocation == second.AbsoluteKeywordLocation
            && first.InstanceLocation == second.InstanceLocation;
    }

    private static bool SameFourValues(OutputUnit first, OutputUnit second)
    {
        return SameThreeLocations(first, second) && first.Error == second.Error;
    }

    /// <summary>
    /// Every unit of a result's tree: the units of its Errors and Annotations, and their nested results, at every depth.
    /// The walk keeps its own stack, so a deep tree cannot exhaust the thread's stack.
    /// </summary>
    private static List<OutputUnit> AllUnits(EvaluationResult result)
    {
        List<OutputUnit> units = [];
        Stack<OutputUnit> pending = new(result.Errors.Concat(result.Annotations));
        while (pending.Count > 0)
        {
            OutputUnit unit = pending.Pop();
            units.Add(unit);
            foreach (OutputUnit nested in unit.Errors.Concat(unit.Annotations))
            {
                pending.Push(nested);
            }
        }

        return units;
    }

    /// <summary>
    /// The JSON Pointer of every place in an instance, the whole instance first.
    /// </summary>
    private static List<string> InstanceLocations(JsonElement instance)
    {
        List<string> locations = [];
        Stack<(JsonElement Value, string Pointer)> pending = new();
        pending.Push((instance, ""));
        while (pending.Count > 0)
        {
            (JsonElement value, string pointer) = pending.Pop();
            locations.Add(pointer);
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty member in value.EnumerateObject())
                {
                    string token = member.Name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
                    pending.Push((member.Value, pointer + "/" + token));
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    pending.Push((item, pointer + "/" + index));
                    index++;
                }
            }
        }

        return locations;
    }

    private static string Describe(OutputUnit unit)
    {
        return $"(keyword location '{unit.KeywordLocation}', absolute keyword location '{unit.AbsoluteKeywordLocation}', instance location '{unit.InstanceLocation}', error '{unit.Error}', annotation {unit.Annotation?.GetRawText() ?? "none"})";
    }
}
