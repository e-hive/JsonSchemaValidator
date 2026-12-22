namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each required official test for draft-06.
/// Run only these with: dotnet test --filter "OfficialTests=Required&amp;Dialect=draft-06"
/// </summary>
public class Draft06RequiredTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, OfficialTestSuite.VersionOf(Dialect.Draft06))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Required")]
    [Trait("Dialect", "draft-06")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft06);
    }
}
