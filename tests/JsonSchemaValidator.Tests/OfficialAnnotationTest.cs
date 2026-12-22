using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The place of one official annotation test in the test data: a file, a test case and a test.
/// A test in <c>annotations/tests</c> has no <c>description</c>, so it is named by its position.
/// xUnit shows <see cref="ToString"/> as the name of the test.
/// </summary>
public sealed class OfficialAnnotationTest : IXunitSerializable
{
    /// <summary>xUnit needs this constructor to read a test back from text.</summary>
    public OfficialAnnotationTest()
    {
    }

    internal OfficialAnnotationTest(string file, int testCaseIndex, string testCaseDescription, int testIndex)
    {
        File = file;
        TestCaseIndex = testCaseIndex;
        TestCaseDescription = testCaseDescription;
        TestIndex = testIndex;
    }

    /// <summary>The name of the file, such as <c>applicators.json</c>.</summary>
    public string File { get; private set; } = "";

    /// <summary>The position of the test case in the file's <c>suite</c> array, from 0.</summary>
    public int TestCaseIndex { get; private set; }

    /// <summary>The <c>description</c> of the test case.</summary>
    public string TestCaseDescription { get; private set; } = "";

    /// <summary>The position of the test in the test case, from 0.</summary>
    public int TestIndex { get; private set; }

    public void Serialize(IXunitSerializationInfo info)
    {
        info.AddValue(nameof(File), File);
        info.AddValue(nameof(TestCaseIndex), TestCaseIndex);
        info.AddValue(nameof(TestCaseDescription), TestCaseDescription);
        info.AddValue(nameof(TestIndex), TestIndex);
    }

    public void Deserialize(IXunitSerializationInfo info)
    {
        File = info.GetValue<string>(nameof(File));
        TestCaseIndex = info.GetValue<int>(nameof(TestCaseIndex));
        TestCaseDescription = info.GetValue<string>(nameof(TestCaseDescription));
        TestIndex = info.GetValue<int>(nameof(TestIndex));
    }

    public override string ToString()
    {
        return $"{File} | {TestCaseDescription} | test {TestIndex}";
    }
}
