namespace JsonSchemaValidator.Tests;

/// <summary>
/// Checks that the official tests of draft-07 and draft-06 give the expected number of xUnit rows, the same way
/// <see cref="DialectTestCountTests"/> checks the rows for 2019-09. These read the official
/// test data.
/// </summary>
public class DialectTestCountTests07And06
{
    [Fact]
    public void The_xunit_tests_for_draft_07_are_1732_required_and_157_optional()
    {
        Assert.Equal(1732, Draft07RequiredTests.Tests.Count());
        Assert.Equal(157, Draft07OptionalTests.Tests.Count());
    }

    [Fact]
    public void The_xunit_tests_for_draft_06_are_1265_required_and_117_optional()
    {
        Assert.Equal(1265, Draft06RequiredTests.Tests.Count());
        Assert.Equal(117, Draft06OptionalTests.Tests.Count());
    }

    [Fact]
    public void Every_xunit_test_for_draft_07_has_a_name_of_its_own()
    {
        List<string> names = Draft07RequiredTests.Tests.Concat(Draft07OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_xunit_test_for_draft_06_has_a_name_of_its_own()
    {
        List<string> names = Draft06RequiredTests.Tests.Concat(Draft06OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
