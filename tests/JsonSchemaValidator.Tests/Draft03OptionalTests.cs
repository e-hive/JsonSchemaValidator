namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each optional official test for draft-03.
/// Run only these with: dotnet test --filter "OfficialTests=Optional&amp;Dialect=draft-03"
/// </summary>
public class Draft03OptionalTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.OptionalFolder, OfficialTestSuite.VersionOf(Dialect.Draft03))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Optional")]
    [Trait("Dialect", "draft-03")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft03);
    }
}
