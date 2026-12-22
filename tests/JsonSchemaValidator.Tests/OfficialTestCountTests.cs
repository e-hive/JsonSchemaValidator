using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Checks the runner's own counts of test cases and tests, for each version of the standard.
/// A different count means the runner is wrong, or the pin of the test data has moved.
/// </summary>
public class OfficialTestCountTests
{
    [Theory]
    [InlineData(OfficialTestSuite.RequiredFolder, 2020, 450, 2172)]
    [InlineData(OfficialTestSuite.RequiredFolder, 2019, 434, 2129)]
    [InlineData(OfficialTestSuite.RequiredFolder, 7, 317, 1732)]
    [InlineData(OfficialTestSuite.RequiredFolder, 6, 276, 1265)]
    [InlineData(OfficialTestSuite.RequiredFolder, 4, 205, 942)]
    [InlineData(OfficialTestSuite.RequiredFolder, 3, 183, 974)]
    [InlineData(OfficialTestSuite.OptionalFolder, 2020, 63, 211)]
    [InlineData(OfficialTestSuite.OptionalFolder, 2019, 56, 192)]
    [InlineData(OfficialTestSuite.OptionalFolder, 7, 47, 157)]
    [InlineData(OfficialTestSuite.OptionalFolder, 6, 35, 117)]
    [InlineData(OfficialTestSuite.OptionalFolder, 4, 34, 112)]
    [InlineData(OfficialTestSuite.OptionalFolder, 3, 36, 115)]
    public void Each_version_has_the_expected_counts_of_test_cases_and_tests(string folder, int versionUnderTest, int expectedTestCases, int expectedTests)
    {
        int testCases = OfficialTestSuite.GetFiles(folder)
            .Sum(file => OfficialTestSuite.GetTestCases(folder, file, versionUnderTest).Count());
        int tests = OfficialTestSuite.GetTests(folder, versionUnderTest).Count();

        Assert.Equal(expectedTestCases, testCases);
        Assert.Equal(expectedTests, tests);
    }

    [Fact]
    public void The_xunit_tests_for_2020_12_are_2172_required_and_211_optional()
    {
        Assert.Equal(2172, Draft202012RequiredTests.Tests.Count());
        Assert.Equal(211, Draft202012OptionalTests.Tests.Count());
    }

    [Fact]
    public void The_required_tests_for_2020_12_are_in_59_of_69_files()
    {
        IReadOnlyList<string> files = OfficialTestSuite.GetFiles(OfficialTestSuite.RequiredFolder);
        int filesWithTests = files.Count(file => OfficialTestSuite.GetTestCases(OfficialTestSuite.RequiredFolder, file, 2020).Any());

        Assert.Equal(69, files.Count);
        Assert.Equal(59, filesWithTests);
    }

    [Fact]
    public void The_required_tests_for_2020_12_split_into_1222_outside_the_format_files_and_950_inside()
    {
        List<OfficialTest> tests = OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, 2020).ToList();

        Assert.Equal(950, tests.Count(test => test.File.StartsWith("format", StringComparison.Ordinal)));
        Assert.Equal(1222, tests.Count(test => !test.File.StartsWith("format", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(OfficialTestSuite.RequiredFolder, 810, 19, 53)]
    [InlineData(OfficialTestSuite.OptionalFolder, 26, 0, 6)]
    public void The_tags_and_external_schemas_for_2020_12_have_the_expected_counts(string folder, int expectedFormatAssertionTests, int expectedFormatAnnotationTests, int expectedExternalSchemasTests)
    {
        int formatAssertionTests = 0;
        int formatAnnotationTests = 0;
        int externalSchemasTests = 0;
        foreach (string file in OfficialTestSuite.GetFiles(folder))
        {
            foreach ((_, JsonElement testCase) in OfficialTestSuite.GetTestCases(folder, file, 2020))
            {
                int tests = testCase.GetProperty("tests").GetArrayLength();
                IReadOnlyList<string> tags = OfficialTestSuite.GetTags(testCase);
                formatAssertionTests += tags.Contains(OfficialTestSuite.FormatAssertionTag) ? tests : 0;
                formatAnnotationTests += tags.Contains(OfficialTestSuite.FormatAnnotationTag) ? tests : 0;
                externalSchemasTests += testCase.TryGetProperty("externalSchemas", out _) ? tests : 0;
            }
        }

        Assert.Equal(expectedFormatAssertionTests, formatAssertionTests);
        Assert.Equal(expectedFormatAnnotationTests, formatAnnotationTests);
        Assert.Equal(expectedExternalSchemasTests, externalSchemasTests);
    }

    [Fact]
    public void Every_test_case_for_2020_12_has_only_tags_the_runner_knows()
    {
        foreach (string folder in new[] { OfficialTestSuite.RequiredFolder, OfficialTestSuite.OptionalFolder })
        {
            foreach (string file in OfficialTestSuite.GetFiles(folder))
            {
                foreach ((_, JsonElement testCase) in OfficialTestSuite.GetTestCases(folder, file, 2020))
                {
                    OfficialTestRunner.GetAssertFormat(testCase);
                }
            }
        }
    }

    [Fact]
    public void Every_xunit_test_for_2020_12_has_a_name_of_its_own()
    {
        List<string> names = Draft202012RequiredTests.Tests.Concat(Draft202012OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
