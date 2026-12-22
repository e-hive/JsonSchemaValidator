using System.Collections.Concurrent;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Runs one official annotation test against the library. It evaluates the instance with
/// <see cref="OutputFormat.Basic"/> and compares the annotations of the result with each assertion. The meaning of an
/// assertion is the one the README of the annotation test data gives under "Assertions Components".
/// </summary>
internal static class OfficialAnnotationTestRunner
{
    /// <summary>
    /// One validator for each test case, shared by the tests of that test case. A test case can declare its own
    /// <c>$id</c>, and two schemas that claim one URI throw, so test cases never share a validator.
    /// </summary>
    private static readonly ConcurrentDictionary<string, Lazy<Validator>> ValidatorsByTestCase = new(StringComparer.Ordinal);

    /// <summary>
    /// The retrieval URI the runner gives the schema of a test case, such as
    /// <c>https://test.json-schema.org/annotations/applicators.json/0</c>. The test data gives it none.
    /// </summary>
    internal static Uri GetRetrievalUri(string file, int testCaseIndex)
    {
        return new Uri($"https://test.json-schema.org/annotations/{file}/{testCaseIndex}", UriKind.Absolute);
    }

    internal static void Run(OfficialAnnotationTest officialTest, Dialect dialect)
    {
        JsonElement testCase = OfficialAnnotationTestSuite.GetTestCases(officialTest.File)[officialTest.TestCaseIndex];
        JsonElement test = testCase.GetProperty("tests")[officialTest.TestIndex];
        Uri retrievalUri = GetRetrievalUri(officialTest.File, officialTest.TestCaseIndex);
        JsonElement schema = testCase.GetProperty("schema");

        Validator validator = ValidatorsByTestCase.GetOrAdd(
            $"{dialect}/{officialTest.File}/{officialTest.TestCaseIndex}",
            _ => new Lazy<Validator>(() => CreateValidator(testCase, retrievalUri, dialect))).Value;

        EvaluationResult result = validator.Evaluate(retrievalUri, test.GetProperty("instance"), OutputFormat.Basic);

        IReadOnlyDictionary<string, string> pointersByResource = MapSchemaResources(retrievalUri, schema);

        List<string> failures = [];
        foreach (JsonElement assertion in test.GetProperty("assertions").EnumerateArray())
        {
            CheckAssertion(assertion, result, pointersByResource, failures);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static Validator CreateValidator(JsonElement testCase, Uri retrievalUri, Dialect dialect)
    {
        Validator validator = new(new ValidatorOptions { DefaultDialect = dialect });

        if (testCase.TryGetProperty("externalSchemas", out JsonElement externalSchemas))
        {
            foreach (JsonProperty externalSchema in externalSchemas.EnumerateObject())
            {
                validator.AddSchema(new Uri(externalSchema.Name, UriKind.Absolute), externalSchema.Value);
            }
        }

        validator.AddSchema(retrievalUri, testCase.GetProperty("schema"));
        return validator;
    }

    /// <summary>
    /// One assertion: the units of <see cref="EvaluationResult.Annotations"/> at <c>location</c> whose keyword is
    /// <c>keyword</c> must be exactly the members of <c>expected</c>, matched by schema location and value, in any
    /// order. An empty <c>expected</c> passes only when no such unit is there.
    /// </summary>
    private static void CheckAssertion(JsonElement assertion, EvaluationResult result, IReadOnlyDictionary<string, string> pointersByResource, List<string> failures)
    {
        string location = assertion.GetProperty("location").GetString()!;
        string keyword = assertion.GetProperty("keyword").GetString()!;
        string context = $"At location '{location}', keyword '{keyword}':";

        List<(string SchemaLocation, OutputUnit Unit)> left = [];
        foreach (OutputUnit unit in result.Annotations)
        {
            if (unit.InstanceLocation == location && LastReferenceToken(unit.KeywordLocation) == keyword)
            {
                left.Add((SchemaLocationOf(unit, pointersByResource), unit));
            }
        }

        foreach (JsonProperty expected in assertion.GetProperty("expected").EnumerateObject())
        {
            string expectedSchemaLocation = DecodeFragment(expected.Name);
            int found = left.FindIndex(candidate =>
                candidate.SchemaLocation == expectedSchemaLocation
                && candidate.Unit.Annotation is JsonElement value
                && JsonElement.DeepEquals(expected.Value, value));
            if (found < 0)
            {
                string actual = string.Join("; ", left.Select(candidate => $"'{candidate.SchemaLocation}' = {DescribeAnnotation(candidate.Unit)}"));
                failures.Add($"{context} expected the annotation {expected.Value.GetRawText()} from the schema location '{expected.Name}'. The units left are: [{actual}].");
                continue;
            }

            left.RemoveAt(found);
        }

        foreach ((string schemaLocation, OutputUnit unit) in left)
        {
            failures.Add($"{context} the unit from the schema location '{schemaLocation}', with the annotation {DescribeAnnotation(unit)}, is not expected. Its absolute keyword location is '{unit.AbsoluteKeywordLocation}'.");
        }
    }

    private static string DescribeAnnotation(OutputUnit unit)
    {
        return unit.Annotation is JsonElement value ? value.GetRawText() : "(none)";
    }

    /// <summary>
    /// The schema object a unit's annotation came from, as a JSON Pointer into the test case's <c>schema</c>.
    /// The last reference token of <see cref="OutputUnit.AbsoluteKeywordLocation"/> is the keyword, so it is
    /// dropped. The URI before the fragment is the canonical URI of a schema resource, which the map turns into
    /// that resource's place in the test document.
    /// </summary>
    private static string SchemaLocationOf(OutputUnit unit, IReadOnlyDictionary<string, string> pointersByResource)
    {
        string absoluteKeywordLocation = unit.AbsoluteKeywordLocation;
        int hash = absoluteKeywordLocation.IndexOf('#');
        if (hash < 0)
        {
            return $"(the absolute keyword location '{absoluteKeywordLocation}' has no fragment)";
        }

        string resource = WithoutFragment(new Uri(absoluteKeywordLocation[..hash], UriKind.Absolute));
        if (!pointersByResource.TryGetValue(resource, out string? resourcePointer))
        {
            return $"(the absolute keyword location '{absoluteKeywordLocation}' is in no schema resource of the test case)";
        }

        string keywordPointer = DecodeFragment(absoluteKeywordLocation[hash..]);
        int lastSeparator = keywordPointer.LastIndexOf('/');
        if (lastSeparator < 0)
        {
            return $"(the absolute keyword location '{absoluteKeywordLocation}' has no keyword token)";
        }

        return resourcePointer + keywordPointer[..lastSeparator];
    }

    /// <summary>
    /// A URI fragment such as <c>#/patternProperties/%5Ea</c> as a plain JSON Pointer, <c>/patternProperties/^a</c>.
    /// The test data and <see cref="OutputUnit.AbsoluteKeywordLocation"/> both percent-encode by RFC 6901 section 6,
    /// so both are decoded before they are compared.
    /// </summary>
    private static string DecodeFragment(string fragment)
    {
        if (!fragment.StartsWith('#'))
        {
            throw new FormatException($"The schema location '{fragment}' is not a URI fragment.");
        }

        return Uri.UnescapeDataString(fragment[1..]);
    }

    /// <summary>
    /// The last reference token of a plain JSON Pointer, with <c>~1</c> read as <c>/</c> and <c>~0</c> as <c>~</c>.
    /// <see langword="null"/> for the empty pointer, which has no token.
    /// </summary>
    internal static string? LastReferenceToken(string pointer)
    {
        int lastSeparator = pointer.LastIndexOf('/');
        if (lastSeparator < 0)
        {
            return null;
        }

        return pointer[(lastSeparator + 1)..].Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
    }

    /// <summary>
    /// Walks the test case's schema for <c>$id</c> and gives, for the canonical URI of each schema resource, the plain
    /// JSON Pointer to that resource in the test document. The retrieval URI is the root's too.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> MapSchemaResources(Uri retrievalUri, JsonElement schema)
    {
        Dictionary<string, string> pointersByResource = new(StringComparer.Ordinal)
        {
            [WithoutFragment(retrievalUri)] = "",
        };

        // The walk keeps its own stack, so a deep schema cannot exhaust the thread's stack.
        Stack<(JsonElement Value, string Pointer, Uri BaseUri)> pending = new();
        pending.Push((schema, "", retrievalUri));
        while (pending.Count > 0)
        {
            (JsonElement value, string pointer, Uri baseUri) = pending.Pop();
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (value.TryGetProperty("$id", out JsonElement id) && id.ValueKind == JsonValueKind.String)
                {
                    baseUri = new Uri(baseUri, id.GetString()!);
                    string resource = WithoutFragment(baseUri);
                    if (pointersByResource.TryGetValue(resource, out string? existing) && existing != pointer)
                    {
                        throw new InvalidOperationException($"The schema resource '{resource}' is at both '{existing}' and '{pointer}' in the test case.");
                    }

                    pointersByResource[resource] = pointer;
                }

                foreach (JsonProperty member in value.EnumerateObject())
                {
                    pending.Push((member.Value, pointer + "/" + EscapeReferenceToken(member.Name), baseUri));
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    pending.Push((item, pointer + "/" + index, baseUri));
                    index++;
                }
            }
        }

        return pointersByResource;
    }

    private static string WithoutFragment(Uri uri)
    {
        return uri.GetLeftPart(UriPartial.Query);
    }

    private static string EscapeReferenceToken(string name)
    {
        return name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
    }
}
