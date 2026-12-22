namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each optional official test for draft-07.
/// Run only these with: dotnet test --filter "OfficialTests=Optional&amp;Dialect=draft-07"
/// </summary>
public class Draft07OptionalTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialTestSuite.GetTests(OfficialTestSuite.OptionalFolder, OfficialTestSuite.VersionOf(Dialect.Draft07))
            .Select(officialTest => new object[] { officialTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Optional")]
    [Trait("Dialect", "draft-07")]
    public void Test(OfficialTest officialTest)
    {
        OfficialTestRunner.Run(officialTest, Dialect.Draft07);
    }
}
