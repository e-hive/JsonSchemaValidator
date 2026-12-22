using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Reads the official annotation test data in <c>tests/JSON-Schema-Test-Suite/annotations/tests</c>.
/// It reads only. It never changes the data.
/// The rules it follows are in <c>tests/JSON-Schema-Test-Suite/annotations/README.md</c>, which differ from the
/// rules of <c>validation/README.md</c> that <see cref="OfficialTestSuite"/> follows.
/// </summary>
internal static class OfficialAnnotationTestSuite
{
    private static readonly Lazy<string> AnnotationTestsDirectory = new(FindAnnotationTestsDirectory);
    private static readonly ConcurrentDictionary<string, JsonElement> TestCasesByFile = new(StringComparer.Ordinal);

    /// <summary>
    /// The rule the README gives under "Test Case Components", "compatibility". No value means every release.
    /// A plain number is the oldest release the test case applies to, <c>&lt;=</c> the newest, and <c>=</c> the
    /// only one. Comma-separated constraints must all hold: the README's example <c>6,&lt;=2019</c> means
    /// "between draft-06 and 2019-09". Date-based releases use the year, so 2020-12 is 2020.
    /// </summary>
    internal static bool IsCompatible(string? compatibility, int versionUnderTest)
    {
        if (compatibility is null)
        {
            return true;
        }

        bool isCompatible = true;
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

            // Every constraint is read, so that a value in the wrong form is refused wherever it stands.
            isCompatible &= constraintOperator switch
            {
                "" => versionUnderTest >= version,
                "<=" => versionUnderTest <= version,
                _ => versionUnderTest == version,
            };
        }

        return isCompatible;
    }

    /// <summary>
    /// The names of the <c>.json</c> files directly in <c>annotations/tests</c>, in ordinal order.
    /// </summary>
    internal static IReadOnlyList<string> GetFiles()
    {
        return Directory.EnumerateFiles(AnnotationTestsDirectory.Value)
            .Select(path => Path.GetFileName(path))
            .Where(name => name.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The <c>suite</c> array of a file. Each item is one test case.
    /// </summary>
    internal static JsonElement GetTestCases(string file)
    {
        return TestCasesByFile.GetOrAdd(file, _ =>
        {
            string path = Path.Combine(AnnotationTestsDirectory.Value, file);
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.GetProperty("suite").Clone();
        });
    }

    /// <summary>
    /// The test cases of a file that apply to a version, with their position in the file.
    /// </summary>
    internal static IEnumerable<(int TestCaseIndex, JsonElement TestCase)> GetTestCases(string file, int versionUnderTest)
    {
        int testCaseIndex = 0;
        foreach (JsonElement testCase in GetTestCases(file).EnumerateArray())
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
    /// Every official annotation test that applies to a version.
    /// </summary>
    internal static IEnumerable<OfficialAnnotationTest> GetTests(int versionUnderTest)
    {
        foreach (string file in GetFiles())
        {
            foreach ((int testCaseIndex, JsonElement testCase) in GetTestCases(file, versionUnderTest))
            {
                string testCaseDescription = testCase.GetProperty("description").GetString()!;
                int testCount = testCase.GetProperty("tests").GetArrayLength();
                for (int testIndex = 0; testIndex < testCount; testIndex++)
                {
                    yield return new OfficialAnnotationTest(file, testCaseIndex, testCaseDescription, testIndex);
                }
            }
        }
    }

    private static string FindAnnotationTestsDirectory()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "JSON-Schema-Test-Suite", "annotations", "tests");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(
            "The official annotation test data was not found. It is in the git submodule at tests/JSON-Schema-Test-Suite. "
            + "Run 'git submodule update --init' in the repository.");
    }
}
