using Xunit.Abstractions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// The place of one official test in the test data: a folder, a file, a test case and a test.
/// xUnit shows <see cref="ToString"/> as the name of the test.
/// </summary>
public sealed class OfficialTest : IXunitSerializable
{
    /// <summary>xUnit needs this constructor to read a test back from text.</summary>
    public OfficialTest()
    {
    }

    internal OfficialTest(string folder, string file, int testCaseIndex, string testCaseDescription, int testIndex, string testDescription)
    {
        Folder = folder;
        File = file;
        TestCaseIndex = testCaseIndex;
        TestCaseDescription = testCaseDescription;
        TestIndex = testIndex;
        TestDescription = testDescription;
    }

    /// <summary>The folder under <c>validation/tests</c>. Empty for the required tests, <c>optional</c> for the optional ones.</summary>
    public string Folder { get; private set; } = "";

    /// <summary>The name of the file, such as <c>type.json</c>.</summary>
    public string File { get; private set; } = "";

    /// <summary>The position of the test case in the file, from 0.</summary>
    public int TestCaseIndex { get; private set; }

    /// <summary>The <c>description</c> of the test case.</summary>
    public string TestCaseDescription { get; private set; } = "";

    /// <summary>The position of the test in the test case, from 0.</summary>
    public int TestIndex { get; private set; }

    /// <summary>The <c>description</c> of the test.</summary>
    public string TestDescription { get; private set; } = "";

    public void Serialize(IXunitSerializationInfo info)
    {
        info.AddValue(nameof(Folder), Folder);
        info.AddValue(nameof(File), File);
        info.AddValue(nameof(TestCaseIndex), TestCaseIndex);
        info.AddValue(nameof(TestCaseDescription), TestCaseDescription);
        info.AddValue(nameof(TestIndex), TestIndex);
        info.AddValue(nameof(TestDescription), TestDescription);
    }

    public void Deserialize(IXunitSerializationInfo info)
    {
        Folder = info.GetValue<string>(nameof(Folder));
        File = info.GetValue<string>(nameof(File));
        TestCaseIndex = info.GetValue<int>(nameof(TestCaseIndex));
        TestCaseDescription = info.GetValue<string>(nameof(TestCaseDescription));
        TestIndex = info.GetValue<int>(nameof(TestIndex));
        TestDescription = info.GetValue<string>(nameof(TestDescription));
    }

    public override string ToString()
    {
        string file = Folder.Length == 0 ? File : $"{Folder}/{File}";
        return $"{file} | {TestCaseDescription} | {TestDescription}";
    }
}
