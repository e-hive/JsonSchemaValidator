namespace JsonSchemaValidator.Tests;

/// <summary>
/// Checks that the official tests of draft-04 and draft-03 give the expected number of xUnit rows, the same way
/// <see cref="DialectTestCountTests07And06"/> checks the rows for draft-07 and draft-06.
/// These read the official test data.
/// </summary>
public class DialectTestCountTests04And03
{
    [Fact]
    public void The_xunit_tests_for_draft_04_are_942_required_and_112_optional()
    {
        Assert.Equal(942, Draft04RequiredTests.Tests.Count());
        Assert.Equal(112, Draft04OptionalTests.Tests.Count());
    }

    [Fact]
    public void The_xunit_tests_for_draft_03_are_974_required_and_115_optional()
    {
        Assert.Equal(974, Draft03RequiredTests.Tests.Count());
        Assert.Equal(115, Draft03OptionalTests.Tests.Count());
    }

    [Fact]
    public void Every_xunit_test_for_draft_04_has_a_name_of_its_own()
    {
        List<string> names = Draft04RequiredTests.Tests.Concat(Draft04OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Every_xunit_test_for_draft_03_has_a_name_of_its_own()
    {
        List<string> names = Draft03RequiredTests.Tests.Concat(Draft03OptionalTests.Tests)
            .Select(row => row[0].ToString()!)
            .ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
    }
}
