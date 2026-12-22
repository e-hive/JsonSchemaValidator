using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// "required" on an instance parsed from bytes that has a member name whose bytes are not valid UTF-8. The library reads the
/// instance in another way when the schema has at least 20 names. That must not show, so every case runs on both sides of 20 names.
/// Such a name is not the name U+FFFD, though .NET reads its bytes as that character.
/// </summary>
public class RequiredNameNotValidUtf8Tests
{
    private static readonly Uri SchemaUri = new("https://example.com/schema.json");

    // The two-argument call is null.
    private static readonly OutputFormat?[] Calls = [null, OutputFormat.Flag, OutputFormat.Basic, OutputFormat.Detailed, OutputFormat.Verbose];

    // The number of names the schema requires, on both sides of the change.
    private static readonly int[] NameCounts = [19, 20, 21, 40];

    /// <summary>
    /// Requires <paramref name="lastName"/> after enough plain names to reach each count, and evaluates an object that has those
    /// plain names and then the given members. Returns whether each call passed, after it has checked the unit of each that did not.
    /// </summary>
    private static List<bool> Run(string lastName, byte[] otherMembers)
    {
        List<bool> results = [];
        foreach (int nameCount in NameCounts)
        {
            string[] plainNames = Enumerable.Range(0, nameCount - 1).Select(index => $"name{index}").ToArray();
            string schemaText = JsonSerializer.Serialize(new { required = plainNames.Append(lastName) });
            byte[] instanceBytes =
            [
                .. Encoding.UTF8.GetBytes("{" + string.Concat(plainNames.Select(name => $"\"{name}\":1,"))),
                .. otherMembers,
                .. "}"u8,
            ];
            using JsonDocument instance = JsonDocument.Parse(instanceBytes);
            Validator validator = new();
            validator.AddSchema(SchemaUri, schemaText);
            foreach (OutputFormat? call in Calls)
            {
                EvaluationResult result = call is null
                    ? validator.Evaluate(SchemaUri, instance.RootElement)
                    : validator.Evaluate(SchemaUri, instance.RootElement, call.Value);
                results.Add(result.Valid);
                if (!result.Valid && call != OutputFormat.Flag)
                {
                    OutputUnit unit = Assert.Single(result.Errors, unit => unit.Error is not null);
                    Assert.Equal("/required", unit.KeywordLocation);
                    Assert.Equal($"The object does not have the required property(ies) '{lastName}'.", unit.Error);
                }
            }
        }

        return results;
    }

    private static byte[] Member(byte[] name)
    {
        return [(byte)'"', .. name, .. "\":1"u8];
    }

    /// <summary>The single byte FF, the overlong form of a slash, and half of a surrogate pair written as bytes. Then two with text beside them.</summary>
    public static TheoryData<byte[]> NamesNotValidUtf8 => new()
    {
        new byte[] { 0xFF },
        new byte[] { 0xC0, 0xAF },
        new byte[] { 0xED, 0xA0, 0x80 },
        new byte[] { (byte)'p', 0xFF },

        // \u0070 is the letter p, so this name also has an escape.
        new byte[] { (byte)'\\', (byte)'u', (byte)'0', (byte)'0', (byte)'7', (byte)'0', 0xFF },
    };

    [Theory]
    [MemberData(nameof(NamesNotValidUtf8))]
    public void Such_a_name_is_not_a_required_name(byte[] name)
    {
        // The character .NET puts in place of bytes that are not valid, as often as it does so for these names, and plain names.
        foreach (string required in new[] { "\uFFFD", "\uFFFD\uFFFD", "\uFFFD\uFFFD\uFFFD", "p\uFFFD", "p", "/" })
        {
            Assert.All(Run(required, Member(name)), Assert.False);
        }
    }

    [Theory]
    [MemberData(nameof(NamesNotValidUtf8))]
    public void Such_a_name_does_not_hide_a_required_name_that_is_there(byte[] name)
    {
        foreach (string required in new[] { "\uFFFD", "p", "/" })
        {
            byte[] requiredMember = Member(Encoding.UTF8.GetBytes(required));

            Assert.All(Run(required, [.. Member(name), .. ","u8, .. requiredMember]), Assert.True);
            Assert.All(Run(required, [.. requiredMember, .. ","u8, .. Member(name)]), Assert.True);
        }
    }

    [Theory]
    [MemberData(nameof(NamesNotValidUtf8))]
    public void The_number_of_names_does_not_decide_when_another_name_is_half_of_a_surrogate_pair(byte[] name)
    {
        foreach (string required in new[] { "\uFFFD", "p" })
        {
            Assert.Single(Run(required, [.. "\"\\ud800\":1,"u8, .. Member(name)]).Distinct());
            Assert.Single(Run(required, [.. Member(name), .. ",\"\\ud800\":1"u8]).Distinct());
        }
    }
}
