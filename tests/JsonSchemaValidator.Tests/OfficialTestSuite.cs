using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Reads the official test data in <c>tests/JSON-Schema-Test-Suite/validation/tests</c>.
/// It reads only. It never changes the data.
/// The rules it follows are in <c>tests/JSON-Schema-Test-Suite/validation/README.md</c>.
/// </summary>
internal static class OfficialTestSuite
{
    /// <summary>The folder name for the required tests: the files directly in <c>validation/tests</c>.</summary>
    internal const string RequiredFolder = "";

    /// <summary>The folder name for the optional tests.</summary>
    internal const string OptionalFolder = "optional";

    /// <summary>The tag for a test case that runs with format assertion on.</summary>
    internal const string FormatAssertionTag = "format-assertion";

    /// <summary>The tag for a test case that runs with format assertion off.</summary>
    internal const string FormatAnnotationTag = "format-annotation";

    private static readonly Lazy<string> ValidationTestsDirectory = new(FindValidationTestsDirectory);
    private static readonly ConcurrentDictionary<string, JsonElement> TestCasesByFile = new(StringComparer.Ordinal);

    /// <summary>
    /// The number the test data uses for a dialect in <c>compatibility</c>.
    /// </summary>
    internal static int VersionOf(Dialect dialect) => dialect switch
    {
        Dialect.Draft202012 => 2020,
        Dialect.Draft201909 => 2019,
        Dialect.Draft07 => 7,
        Dialect.Draft06 => 6,
        Dialect.Draft04 => 4,
        Dialect.Draft03 => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "The test runner has no version number for this dialect."),
    };

    /// <summary>
    /// The algorithm printed in the README under "Compatibility matching", line for line.
    /// </summary>
    internal static bool IsCompatible(string? compatibility, int versionUnderTest)
    {
        if (compatibility is null)
        {
            return true;
        }

        bool isValid = true;
        foreach (string rawConstraint in compatibility.Split(','))
        {
            string constraint = rawConstraint.Trim();
            string constraintOperator = constraint.StartsWith("<=", StringComparison.Ordinal) ? "<="
                : constraint.StartsWith('=') ? "="
                : "";
            string versionText = constraint[constraintOperator.Length..];
            if (!int.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out int version))
            {
                throw new FormatException($"The compatibility value '{compatibility}' has the constraint '{constraint}', which is not an operator and a whole number.");
            }

            isValid = constraintOperator switch
            {
                "" => versionUnderTest >= version,
                "<=" => versionUnderTest <= version,
                _ => versionUnderTest == version,
            };

            // IMPORTANT, says the README.
            if (versionUnderTest <= version)
            {
                break;
            }
        }

        return isValid;
    }

    /// <summary>
    /// The names of the <c>.json</c> files directly in a folder, in ordinal order.
    /// </summary>
    internal static IReadOnlyList<string> GetFiles(string folder)
    {
        string directory = Path.Combine(ValidationTestsDirectory.Value, folder);
        return Directory.EnumerateFiles(directory)
            .Select(path => Path.GetFileName(path))
            .Where(name => name.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The <c>tests</c> array of a file. Each item is one test case.
    /// </summary>
    internal static JsonElement GetTestCases(string folder, string file)
    {
        return TestCasesByFile.GetOrAdd($"{folder}/{file}", _ =>
        {
            string path = Path.Combine(ValidationTestsDirectory.Value, folder, file);
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.GetProperty("tests").Clone();
        });
    }

    /// <summary>
    /// The test cases of a file that apply to a version, with their position in the file.
    /// </summary>
    internal static IEnumerable<(int TestCaseIndex, JsonElement TestCase)> GetTestCases(string folder, string file, int versionUnderTest)
    {
        int testCaseIndex = 0;
        foreach (JsonElement testCase in GetTestCases(folder, file).EnumerateArray())
        {
            string? compatibility = testCase.TryGetProperty("compatibility", out JsonElement value) ? value.GetString() : null;
            if (IsCompatible(compatibility, versionUnderTest))
            {
                yield return (testCaseIndex, testCase);
            }

            testCaseIndex++;
        }
    }

    /// <summary>
    /// Every official test in a folder that applies to a version.
    /// </summary>
    internal static IEnumerable<OfficialTest> GetTests(string folder, int versionUnderTest)
    {
        foreach (string file in GetFiles(folder))
        {
            foreach ((int testCaseIndex, JsonElement testCase) in GetTestCases(folder, file, versionUnderTest))
            {
                string testCaseDescription = testCase.GetProperty("description").GetString()!;
                int testIndex = 0;
                foreach (JsonElement test in testCase.GetProperty("tests").EnumerateArray())
                {
                    yield return new OfficialTest(folder, file, testCaseIndex, testCaseDescription, testIndex, test.GetProperty("description").GetString()!);
                    testIndex++;
                }
            }
        }
    }

    /// <summary>
    /// The tags of a test case. Empty when it has none.
    /// </summary>
    internal static IReadOnlyList<string> GetTags(JsonElement testCase)
    {
        if (!testCase.TryGetProperty("tags", out JsonElement tags))
        {
            return [];
        }

        return tags.EnumerateArray().Select(tag => tag.GetString()!).ToList();
    }

    private static string FindValidationTestsDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "JSON-Schema-Test-Suite", "validation", "tests");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(
            "The official test data was not found. It is the git submodule at tests/JSON-Schema-Test-Suite. "
            + "Run 'git submodule update --init' in the repository.");
    }
}
