namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each required official test for 2020-12.
/// Run only these with: dotnet test --filter "OfficialTests=Required"
/// </summary>
public class Draft202012RequiredTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.RequiredFolder, OfficialTestSuite.VersionOf(Dialect.Draft202012))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Required")]
    [Trait("Dialect", "2020-12")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft202012);
    }
}
