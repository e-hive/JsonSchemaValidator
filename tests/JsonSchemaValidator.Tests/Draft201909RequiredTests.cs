namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each required official test for 2019-09.
/// Run only these with: dotnet test --filter "OfficialTests=Required&amp;Dialect=2019-09"
/// </summary>
public class Draft201909RequiredTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, OfficialTestSuite.VersionOf(Dialect.Draft201909))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Required")]
    [Trait("Dialect", "2019-09")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft201909);
    }
}
