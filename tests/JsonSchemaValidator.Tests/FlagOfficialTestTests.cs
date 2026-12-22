using System.Text.Json;
using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// <see cref="EvaluationResult.Valid"/> with <see cref="OutputFormat.Flag"/>, which may stop as soon as the result is known, against
/// the two-argument call, which evaluates the whole instance. It runs on every instance of every official validation test the
/// validation runner runs, for each of its six dialects, required and optional.
/// Like <see cref="OutputFormatCrossCheckTests"/> it reads the official test data but is not an official test, so it carries no
/// <c>OfficialTests</c> trait.
/// </summary>
public class FlagOfficialTestTests
{
    private readonly ITestOutputHelper output;

    public FlagOfficialTestTests(ITestOutputHelper output)
    {
        this.output = output;
    }

    [Theory]
    [MemberData(nameof(OutputFormatCrossCheckTests.Dialects), MemberType = typeof(OutputFormatCrossCheckTests))]
    public void Flag_gives_the_valid_of_the_two_argument_call_on_every_official_validation_test_instance(Dialect dialect, int expectedInstances)
    {
        int compared = 0;
        List<string> failures = [];
        foreach (string folder in new[] { OfficialTestSuite.RequiredFolder, OfficialTestSuite.OptionalFolder })
        {
            foreach (OfficialTest officialTest in OfficialTestSuite.GetTests(folder, OfficialTestSuite.VersionOf(dialect)))
            {
                try
                {
                    JsonElement testCase = OfficialTestSuite.GetTestCases(officialTest.Folder, officialTest.File)[officialTest.TestCaseIndex];
                    JsonElement instance = testCase.GetProperty("tests")[officialTest.TestIndex].GetProperty("data");

                    // A validator for each call, so that neither call uses anything the other left behind.
                    bool flag = OfficialTestRunner.CreateValidator(testCase, dialect)
                        .Evaluate(OfficialTestRunner.TestCaseSchemaRetrievalUri, instance, OutputFormat.Flag).Valid;
                    bool twoArgument = OfficialTestRunner.CreateValidator(testCase, dialect)
                        .Evaluate(OfficialTestRunner.TestCaseSchemaRetrievalUri, instance).Valid;
                    if (flag != twoArgument)
                    {
                        failures.Add($"{officialTest}: Flag {flag}, the two-argument Evaluate {twoArgument}.");
                    }

                    compared++;
                }
                catch (Exception) when (NoteWhereItFailed(officialTest, dialect))
                {
                    throw;
                }
            }
        }

        Assert.Equal(expectedInstances, compared);
        Assert.Empty(failures);
    }

    private bool NoteWhereItFailed(OfficialTest officialTest, Dialect dialect)
    {
        output.WriteLine($"The check stopped at {officialTest}, in {dialect}.");
        return false;
    }
}
