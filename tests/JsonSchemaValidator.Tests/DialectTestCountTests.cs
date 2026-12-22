namespace JsonSchemaValidator.Tests;

/// <summary>
/// Checks that the official tests of 2019-09 give the expected number of xUnit rows, the same way
/// <see cref="OfficialTestCountTests"/> checks the rows for 2020-12. These read the official test data.
/// </summary>
public class DialectTestCountTests
{
    [Fact]
    public void The_xunit_tests_for_2019_09_are_2129_required_and_192_optional()
    {
        Assert.Equal(2129, Draft201909RequiredTests.Tests.Count());
        Assert.Equal(192, Draft201909OptionalTests.Tests.Count());
    }

    [Fact]
    public void Every_xunit_test_for_2019_09_has_a_name_of_its_own()
    {
        List<string> names = Draft201909RequiredTests.Tests.Concat(Draft201909OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
