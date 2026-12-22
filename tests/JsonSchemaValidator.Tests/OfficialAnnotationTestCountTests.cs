using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Checks the annotation runner's own counts of test cases, tests and assertions, the same way
/// <see cref="OfficialTestCountTests"/> checks the validation runner's counts. These read the official test data and
/// need nothing of the library. A different count means the runner is wrong, or the pin of the test data has moved.
/// </summary>
public class OfficialAnnotationTestCountTests
{
    [Fact]
    public void The_counts_for_2020_12_are_44_test_cases_55_tests_and_84_assertions()
    {
        (int testCases, int tests, int assertions, _) = CountFiles(OfficialAnnotationTestSuite.GetFiles(), versionUnderTest: 2020);

        Assert.Equal(44, testCases);
        Assert.Equal(55, tests);
        Assert.Equal(84, assertions);
    }

    [Theory]
    [InlineData("applicators.json", 10, 15, 24, 9)]
    [InlineData("content.json", 4, 7, 7, 4)]
    [InlineData("core.json", 3, 4, 4, 0)]
    [InlineData("format.json", 1, 1, 1, 0)]
    [InlineData("meta-data.json", 7, 7, 7, 0)]
    [InlineData("unevaluated.json", 18, 20, 40, 0)]
    [InlineData("unknown.json", 1, 1, 1, 0)]
    public void Each_file_has_the_expected_counts_for_2020_12(string file, int expectedTestCases, int expectedTests, int expectedAssertions, int expectedAssertionsThatExpectNothing)
    {
        (int testCases, int tests, int assertions, int assertionsThatExpectNothing) = CountFiles([file], versionUnderTest: 2020);

        Assert.Equal(expectedTestCases, testCases);
        Assert.Equal(expectedTests, tests);
        Assert.Equal(expectedAssertions, assertions);
        Assert.Equal(expectedAssertionsThatExpectNothing, assertionsThatExpectNothing);
    }

    [Fact]
    public void The_annotation_tests_are_in_7_files()
    {
        Assert.Equal(
            ["applicators.json", "content.json", "core.json", "format.json", "meta-data.json", "unevaluated.json", "unknown.json"],
            OfficialAnnotationTestSuite.GetFiles());
    }

    [Fact]
    public void The_counts_for_all_versions_are_46_test_cases_58_tests_and_87_assertions()
    {
        int testCases = 0;
        int tests = 0;
        int assertions = 0;
        foreach (string file in OfficialAnnotationTestSuite.GetFiles())
        {
            foreach (JsonElement testCase in OfficialAnnotationTestSuite.GetTestCases(file).EnumerateArray())
            {
                testCases++;
                foreach (JsonElement test in testCase.GetProperty("tests").EnumerateArray())
                {
                    tests++;
                    assertions += test.GetProperty("assertions").GetArrayLength();
                }
            }
        }

        Assert.Equal(46, testCases);
        Assert.Equal(58, tests);
        Assert.Equal(87, assertions);
    }

    [Fact]
    public void The_two_test_cases_left_out_for_2020_12_are_in_core_json_marked_9999()
    {
        List<(string File, int TestCaseIndex, string? Compatibility)> leftOut = [];
        foreach (string file in OfficialAnnotationTestSuite.GetFiles())
        {
            HashSet<int> included = OfficialAnnotationTestSuite.GetTestCases(file, 2020).Select(item => item.TestCaseIndex).ToHashSet();
            int testCaseIndex = 0;
            foreach (JsonElement testCase in OfficialAnnotationTestSuite.GetTestCases(file).EnumerateArray())
            {
                if (!included.Contains(testCaseIndex))
                {
                    leftOut.Add((file, testCaseIndex, testCase.TryGetProperty("compatibility", out JsonElement value) ? value.GetString() : null));
                }

                testCaseIndex++;
            }
        }

        Assert.Equal([("core.json", 1, "9999"), ("core.json", 3, "9999")], leftOut);
    }

    [Fact]
    public void The_xunit_tests_for_2020_12_are_55_annotation_tests()
    {
        Assert.Equal(55, Draft202012AnnotationTests.Tests.Count());
    }

    [Fact]
    public void Every_xunit_annotation_test_for_2020_12_has_a_name_of_its_own()
    {
        List<string> names = Draft202012AnnotationTests.Tests
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_test_case_for_2020_12_has_only_the_members_the_runner_reads()
    {
        string[] testCaseMembers = ["description", "compatibility", "schema", "externalSchemas", "tests"];
        string[] testMembers = ["instance", "assertions"];
        string[] assertionMembers = ["location", "keyword", "expected"];
        foreach (string file in OfficialAnnotationTestSuite.GetFiles())
        {
            foreach ((_, JsonElement testCase) in OfficialAnnotationTestSuite.GetTestCases(file, 2020))
            {
                Assert.All(testCase.EnumerateObject(), member => Assert.Contains(member.Name, testCaseMembers));
                foreach (JsonElement test in testCase.GetProperty("tests").EnumerateArray())
                {
                    Assert.All(test.EnumerateObject(), member => Assert.Contains(member.Name, testMembers));
                    foreach (JsonElement assertion in test.GetProperty("assertions").EnumerateArray())
                    {
                        Assert.All(assertion.EnumerateObject(), member => Assert.Contains(member.Name, assertionMembers));
                        Assert.All(assertion.GetProperty("expected").EnumerateObject(), expected => Assert.StartsWith("#", expected.Name, StringComparison.Ordinal));
                    }
                }
            }
        }
    }

    /// <summary>
    /// The examples the annotation README gives under "compatibility". The versions are 3, 4, 6, 7, 2019 and 2020.
    /// </summary>
    [Theory]
    [InlineData(null, new[] { 3, 4, 6, 7, 2019, 2020 })]
    [InlineData("7", new[] { 7, 2019, 2020 })]
    [InlineData("<=2019", new[] { 3, 4, 6, 7, 2019 })]
    [InlineData("6,<=2019", new[] { 6, 7, 2019 })]
    [InlineData("=2020", new[] { 2020 })]
    [InlineData("9999", new int[0])]
    public void A_compatibility_value_matches_the_versions_the_annotation_readme_says(string? compatibility, int[] expectedVersions)
    {
        int[] versions = new[] { 3, 4, 6, 7, 2019, 2020 }.Where(version => OfficialAnnotationTestSuite.IsCompatible(compatibility, version)).ToArray();

        Assert.Equal(expectedVersions, versions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("seven")]
    [InlineData(">=7")]
    [InlineData("7,")]
    [InlineData("=2020,x")]
    public void A_compatibility_value_that_is_not_in_the_annotation_readme_form_is_refused(string compatibility)
    {
        Assert.Throws<FormatException>(() => OfficialAnnotationTestSuite.IsCompatible(compatibility, 2020));
    }

    /// <summary>
    /// The one 2020-12 test case with schema resources of its own, the <c>=2020</c> <c>$dynamicRef</c> case of
    /// <c>core.json</c>. The runner's map turns each canonical URI into the resource's place in the test document.
    /// </summary>
    [Fact]
    public void The_runner_maps_each_schema_resource_of_the_dynamic_reference_test_case_to_its_place()
    {
        JsonElement testCase = OfficialAnnotationTestSuite.GetTestCases("core.json")[4];
        Uri retrievalUri = OfficialAnnotationTestRunner.GetRetrievalUri("core.json", 4);

        IReadOnlyDictionary<string, string> pointersByResource = OfficialAnnotationTestRunner.MapSchemaResources(retrievalUri, testCase.GetProperty("schema"));

        Assert.Equal("=2020", testCase.GetProperty("compatibility").GetString());
        Assert.Equal(
            new Dictionary<string, string>
            {
                ["https://test.json-schema.org/annotations/core.json/4"] = "",
                ["https://test.json-schema.org/dynamic-ref-annotation/main"] = "",
                ["https://test.json-schema.org/dynamic-ref-annotation/genericList"] = "/$defs/genericList",
                ["https://test.json-schema.org/dynamic-ref-annotation/numberList"] = "/$defs/numberList",
                ["https://test.json-schema.org/dynamic-ref-annotation/stringList"] = "/$defs/stringList",
            },
            pointersByResource);
    }

    [Fact]
    public void Every_other_2020_12_test_case_has_no_schema_resource_of_its_own()
    {
        foreach (string file in OfficialAnnotationTestSuite.GetFiles())
        {
            foreach ((int testCaseIndex, JsonElement testCase) in OfficialAnnotationTestSuite.GetTestCases(file, 2020))
            {
                if (file == "core.json" && testCaseIndex == 4)
                {
                    continue;
                }

                Uri retrievalUri = OfficialAnnotationTestRunner.GetRetrievalUri(file, testCaseIndex);
                Assert.Single(OfficialAnnotationTestRunner.MapSchemaResources(retrievalUri, testCase.GetProperty("schema")));
            }
        }
    }

    [Theory]
    [InlineData("/properties/foo/title", "title")]
    [InlineData("/$ref/x-unknown", "x-unknown")]
    [InlineData("/properties/a~1b", "a/b")]
    [InlineData("/properties/a~0b", "a~b")]
    [InlineData("/properties/a~01", "a~1")]
    [InlineData("", null)]
    public void The_runner_reads_the_keyword_from_the_last_reference_token(string keywordLocation, string? expectedKeyword)
    {
        Assert.Equal(expectedKeyword, OfficialAnnotationTestRunner.LastReferenceToken(keywordLocation));
    }

    private static (int TestCases, int Tests, int Assertions, int AssertionsThatExpectNothing) CountFiles(IEnumerable<string> files, int versionUnderTest)
    {
        int testCases = 0;
        int tests = 0;
        int assertions = 0;
        int assertionsThatExpectNothing = 0;
        foreach (string file in files)
        {
            foreach ((_, JsonElement testCase) in OfficialAnnotationTestSuite.GetTestCases(file, versionUnderTest))
            {
                testCases++;
                foreach (JsonElement test in testCase.GetProperty("tests").EnumerateArray())
                {
                    tests++;
                    foreach (JsonElement assertion in test.GetProperty("assertions").EnumerateArray())
                    {
                        assertions++;
                        assertionsThatExpectNothing += assertion.GetProperty("expected").EnumerateObject().Any() ? 0 : 1;
                    }
                }
            }
        }

        return (testCases, tests, assertions, assertionsThatExpectNothing);
    }
}
