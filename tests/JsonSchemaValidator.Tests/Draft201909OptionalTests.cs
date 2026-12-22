namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each optional official test for 2019-09.
/// Run only these with: dotnet test --filter "OfficialTests=Optional&amp;Dialect=2019-09"
/// </summary>
public class Draft201909OptionalTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.OptionalFolder, OfficialTestSuite.VersionOf(Dialect.Draft201909))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Optional")]
    [Trait("Dialect", "2019-09")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft201909);
    }
}
