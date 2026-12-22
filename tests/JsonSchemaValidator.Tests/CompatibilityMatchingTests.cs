namespace JsonSchemaValidator.Tests;

/// <summary>
/// The examples the README of the test data gives under "Defining Test Case Compatibility".
/// The versions are 3, 4, 6, 7, 2019 and 2020.
/// </summary>
public class CompatibilityMatchingTests
{
    private static readonly int[] Versions = [3, 4, 6, 7, 2019, 2020];

    [Theory]
    [InlineData(null, new[] { 3, 4, 6, 7, 2019, 2020 })]
    [InlineData("7", new[] { 7, 2019, 2020 })]
    [InlineData("<=2019", new[] { 3, 4, 6, 7, 2019 })]
    [InlineData("6,<=2019", new[] { 6, 7, 2019 })]
    [InlineData("=2020", new[] { 2020 })]
    [InlineData("=3,7,<=2020", new[] { 3, 7, 2019, 2020 })]
    [InlineData("<=3,7", new[] { 3, 7, 2019, 2020 })]
    [InlineData("9999", new int[0])]
    public void A_compatibility_value_matches_the_versions_the_readme_says(string? compatibility, int[] expectedVersions)
    {
        int[] versions = Versions.Where(version => OfficialTestSuite.IsCompatible(compatibility, version)).ToArray();

        Assert.Equal(expectedVersions, versions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("seven")]
    [InlineData(">=7")]
    [InlineData("7,")]
    public void A_compatibility_value_that_is_not_in_the_readme_form_is_refused(string compatibility)
    {
        Assert.Throws<FormatException>(() => OfficialTestSuite.IsCompatible(compatibility, 2020));
    }
}
