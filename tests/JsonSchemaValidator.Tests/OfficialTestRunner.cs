using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Runs one official test against the library, the way the README of the test data describes
/// under "How to Implement a Test Runner".
/// </summary>
internal static class OfficialTestRunner
{
    /// <summary>
    /// The retrieval URI the runner gives the schema of a test case. The test data gives it none.
    /// The host ends in <c>.invalid</c>, which RFC 2606 reserves, so it cannot be the URI of a
    /// schema in the test data.
    /// </summary>
    internal static readonly Uri TestCaseSchemaRetrievalUri = new("https://json-schema-test-suite.invalid/test-case-schema.json");

    internal static void Run(OfficialTest officialTest, Dialect dialect)
    {
        JsonElement testCase = OfficialTestSuite.GetTestCases(officialTest.Folder, officialTest.File)[officialTest.TestCaseIndex];
        JsonElement test = testCase.GetProperty("tests")[officialTest.TestIndex];

        // A new validator for each test, so the schemas of one test case never reach another.
        Validator validator = CreateValidator(testCase, dialect);

        EvaluationResult result = validator.Evaluate(TestCaseSchemaRetrievalUri, test.GetProperty("data"));

        Assert.Equal(test.GetProperty("valid").GetBoolean(), result.Valid);
    }

    /// <summary>
    /// A new validator for a test case, with its external schemas and its schema added, the schema at
    /// <see cref="TestCaseSchemaRetrievalUri"/>.
    /// </summary>
    internal static Validator CreateValidator(JsonElement testCase, Dialect dialect)
    {
        Validator validator = new(new ValidatorOptions
        {
            DefaultDialect = dialect,
            AssertFormat = GetAssertFormat(testCase),
        });

        if (testCase.TryGetProperty("externalSchemas", out JsonElement externalSchemas))
        {
            foreach (JsonProperty externalSchema in externalSchemas.EnumerateObject())
            {
                validator.AddSchema(new Uri(externalSchema.Name, UriKind.Absolute), externalSchema.Value);
            }
        }

        validator.AddSchema(TestCaseSchemaRetrievalUri, testCase.GetProperty("schema"));
        return validator;
    }

    /// <summary>
    /// A test case tagged <c>format-assertion</c> runs with format assertion on. One tagged
    /// <c>format-annotation</c>, or not tagged, runs with it off. Any other tag stops the run,
    /// because the runner does not know what behaviour it asks for.
    /// </summary>
    internal static bool GetAssertFormat(JsonElement testCase)
    {
        IReadOnlyList<string> tags = OfficialTestSuite.GetTags(testCase);
        foreach (string tag in tags)
        {
            if (tag is not (OfficialTestSuite.FormatAssertionTag or OfficialTestSuite.FormatAnnotationTag))
            {
                throw new NotSupportedException($"The test case '{testCase.GetProperty("description").GetString()}' has the tag '{tag}'. The test runner does not know it.");
            }
        }

        bool assertion = tags.Contains(OfficialTestSuite.FormatAssertionTag);
        bool annotation = tags.Contains(OfficialTestSuite.FormatAnnotationTag);
        if (assertion && annotation)
        {
            throw new NotSupportedException($"The test case '{testCase.GetProperty("description").GetString()}' has both format tags.");
        }

        return assertion;
    }
}
