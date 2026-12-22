namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each required official test for draft-07.
/// Run only these with: dotnet test --filter "OfficialTests=Required&amp;Dialect=draft-07"
/// </summary>
public class Draft07RequiredTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, OfficialTestSuite.VersionOf(Dialect.Draft07))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Required")]
    [Trait("Dialect", "draft-07")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft07);
    }
}
