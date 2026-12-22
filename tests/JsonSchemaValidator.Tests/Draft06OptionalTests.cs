namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each optional official test for draft-06.
/// Run only these with: dotnet test --filter "OfficialTests=Optional&amp;Dialect=draft-06"
/// </summary>
public class Draft06OptionalTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.OptionalFolder, OfficialTestSuite.VersionOf(Dialect.Draft06))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Optional")]
    [Trait("Dialect", "draft-06")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft06);
    }
}
