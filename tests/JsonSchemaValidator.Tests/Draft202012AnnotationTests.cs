namespace JsonSchemaValidator.Tests;

/// <summary>
/// One xUnit test for each official annotation test for 2020-12.
/// Run only these with: dotnet test --filter "OfficialTests=Annotations"
/// </summary>
public class Draft202012AnnotationTests
{
    public static IEnumerable<object[]> Tests =>
        OfficialAnnotationTestSuite.GetTests(OfficialTestSuite.VersionOf(Dialect.Draft202012))
            .Select(officialAnnotationTest => new object[] { officialAnnotationTest });

    [Theory]
    [MemberData(nameof(Tests))]
    [Trait("OfficialTests", "Annotations")]
    [Trait("Dialect", "2020-12")]
    public void Test(OfficialAnnotationTest officialAnnotationTest)
    {
        OfficialAnnotationTestRunner.Run(officialAnnotationTest, Dialect.Draft202012);
    }
}
