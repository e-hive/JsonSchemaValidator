namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each required official test for draft-03.
/// Run only these with: dotnet test --filter "OfficialTests=Required&amp;Dialect=draft-03"
/// </summary>
public class Draft03RequiredTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, OfficialTestSuite.VersionOf(Dialect.Draft03))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Required")]
    [Trait("Dialect", "draft-03")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft03);
    }
}
