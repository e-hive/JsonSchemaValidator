using System.Globalization;
using System.Text;

namespace JsonSchemaValidator.Tools;

/// <summary>
/// For every code point U+0000 to U+10FFFF, compares the answers of the embedded tables with the Unicode 16.0.0 files.
/// Usage: TableChecker &lt;folder with the Unicode files&gt;
/// </summary>
internal static class Program
{
    private const int Count = UnicodeDataFiles.CodePointCount;

    private static int Main(string[] arguments)
    {
        string folder = arguments[0];
        string extracted = Path.Combine(folder, "extracted");
        string[] generalCategory = UnicodeDataFiles.ReadGeneralCategory(Path.Combine(folder, "UnicodeData.txt"));
        int totalDifferences = 0;

        string[] combiningClass = UnicodeDataFiles.ReadProperty(Path.Combine(extracted, "DerivedCombiningClass.txt"), "0");
        totalDifferences += Compare("Virama (Canonical_Combining_Class 9)", codePoint => combiningClass[codePoint] == "9", Checked.IsVirama);

        string[] joiningType = UnicodeDataFiles.ReadProperty(Path.Combine(extracted, "DerivedJoiningType.txt"), "U");
        foreach (string value in new[] { "D", "R", "L", "C", "T" })
        {
            totalDifferences += Compare($"Joining_Type {value}", codePoint => joiningType[codePoint] == value, codePoint => Checked.JoiningType(codePoint) == value);
        }

        string[] scripts = UnicodeDataFiles.ReadProperty(Path.Combine(folder, "Scripts.txt"), "Unknown");
        foreach (string script in new[] { "Greek", "Hebrew", "Hiragana", "Katakana", "Han" })
        {
            totalDifferences += Compare($"Script {script}", codePoint => scripts[codePoint] == script, codePoint => Checked.InScript(script, codePoint));
        }

        string[] uts46Status = UnicodeDataFiles.ReadProperty(Path.Combine(folder, "IdnaMappingTable.txt"), "disallowed");
        string[] uts46Mapping = UnicodeDataFiles.ReadProperty(Path.Combine(folder, "IdnaMappingTable.txt"), string.Empty, 2);
        totalDifferences += Compare("UTS 46 ignored", codePoint => uts46Status[codePoint] == "ignored", Checked.IsUts46Ignored);

        string[] referenceProperty = UnicodeDataFiles.ComputeIdnaProperty(folder, generalCategory);
        string[] bidi = UnicodeDataFiles.ReadProperty(Path.Combine(extracted, "DerivedBidiClass.txt"), "L");
        totalDifferences += Compare("Bidi class, all code points", codePoint => true, codePoint => BidiName(bidi[codePoint]) == Checked.BidiClassName(codePoint), expectedTrue: true);
        Compare("Bidi class, only code points a label can hold (reference PVALID, CONTEXTJ, CONTEXTO)", codePoint => true,
            codePoint => referenceProperty[codePoint] is "DISALLOWED" or "UNASSIGNED" || BidiName(bidi[codePoint]) == Checked.BidiClassName(codePoint), expectedTrue: true);

        string[] mine = new string[Count];
        for (int codePoint = 0; codePoint < Count; codePoint++)
        {
            mine[codePoint] = Checked.Property(codePoint);
        }

        string[] iana = UnicodeDataFiles.ReadIanaProperties(Path.Combine(folder, "idna-tables-properties-12.0.0.csv"));
        totalDifferences += Compare("IDNA2008 property vs IANA 12.0.0, code points assigned there", codePoint => true,
            codePoint => iana[codePoint] == "UNASSIGNED" || iana[codePoint] == mine[codePoint], expectedTrue: true, describe: codePoint => $"IANA {iana[codePoint]}, mine {mine[codePoint]}");
        Compare("Reference computed from UCD 16.0.0 vs IANA 12.0.0, code points assigned there (checks the reference)", codePoint => true,
            codePoint => iana[codePoint] == "UNASSIGNED" || iana[codePoint] == referenceProperty[codePoint], expectedTrue: true, describe: codePoint => $"IANA {iana[codePoint]}, reference {referenceProperty[codePoint]}");
        totalDifferences += Compare("IDNA2008 property vs reference computed from UCD 16.0.0 (RFC 5892 section 3), all code points", codePoint => true,
            codePoint => referenceProperty[codePoint] == mine[codePoint], expectedTrue: true, describe: codePoint => $"reference {referenceProperty[codePoint]}, mine {mine[codePoint]}");

        CompareMapping(uts46Status, uts46Mapping, referenceProperty);
        Console.WriteLine($"TOTAL differing code points over the checked tables: {totalDifferences}");
        return 0;
    }

    private static string BidiName(string value) => value switch
    {
        "L" => "LeftToRight",
        "R" => "RightToLeft",
        "AL" => "ArabicLetter",
        "EN" => "EuropeanNumber",
        "ES" => "EuropeanSeparator",
        "ET" => "EuropeanTerminator",
        "AN" => "ArabicNumber",
        "CS" => "CommonSeparator",
        "NSM" => "NonspacingMark",
        "BN" => "BoundaryNeutral",
        "ON" => "OtherNeutral",
        _ => "Other",
    };

    private static int Compare(string name, Func<int, bool> expected, Func<int, bool> actual, bool expectedTrue = false, Func<int, string>? describe = null)
    {
        int differences = 0;
        List<string> examples = [];
        for (int codePoint = 0; codePoint < Count; codePoint++)
        {
            if (expected(codePoint) != actual(codePoint))
            {
                differences++;
                if (examples.Count < 12)
                {
                    string detail = describe is null ? (expectedTrue ? string.Empty : $" (file says {expected(codePoint)})") : $" ({describe(codePoint)})";
                    examples.Add($"U+{codePoint:X4}{detail}");
                }
            }
        }

        Console.WriteLine($"{name}: {differences} differing code points{(examples.Count > 0 ? ", for example " + string.Join(", ", examples) : string.Empty)}");
        return differences;
    }

    private static void CompareMapping(string[] status, string[] mapping, string[] referenceProperty)
    {
        int outputDifferences = 0;
        int mineAcceptsUts46Rejects = 0;
        int mineRejectsUts46Accepts = 0;
        List<string> outputExamples = [];
        List<string> acceptExamples = [];
        List<string> rejectExamples = [];
        for (int codePoint = 0; codePoint < Count; codePoint++)
        {
            if ((codePoint >= 0xD800 && codePoint <= 0xDFFF) || codePoint is 0x2E or 0x3002 or 0xFF0E or 0xFF61)
            {
                continue;
            }

            string? reference = status[codePoint] switch
            {
                "valid" or "deviation" => char.ConvertFromUtf32(codePoint),
                "ignored" => string.Empty,
                "mapped" => string.Concat(mapping[codePoint].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(hex => char.ConvertFromUtf32(int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture)))),
                _ => null,
            };
            string? mineOutput = Checked.IsUts46Ignored(codePoint) ? string.Empty : Checked.TryMap(codePoint, out string mapped) ? mapped : null;
            bool referenceAccepts = reference is not null && Acceptable(reference, referenceProperty);
            bool mineAccepts = mineOutput is not null && Acceptable(mineOutput, referenceProperty);
            if (reference is not null && !string.Equals(reference, mineOutput, StringComparison.Ordinal))
            {
                outputDifferences++;
                if (outputExamples.Count < 100)
                {
                    outputExamples.Add($"U+{codePoint:X4} {status[codePoint]} UTS46 [{Hex(reference)}] mine [{(mineOutput is null ? "rejected" : Hex(mineOutput))}]");
                }
            }

            if (mineAccepts && !referenceAccepts)
            {
                mineAcceptsUts46Rejects++;
                if (acceptExamples.Count < 15)
                {
                    acceptExamples.Add($"U+{codePoint:X4} {status[codePoint]} -> mine [{Hex(mineOutput!)}]");
                }
            }

            if (referenceAccepts && !mineAccepts)
            {
                mineRejectsUts46Accepts++;
                if (rejectExamples.Count < 100)
                {
                    rejectExamples.Add($"U+{codePoint:X4} {status[codePoint]} UTS46 [{Hex(reference!)}] mine [{(mineOutput is null ? "rejected" : Hex(mineOutput))}]");
                }
            }
        }

        Console.WriteLine($"UTS 46 mapping: {outputDifferences} code points that UTS 46 does not disallow map differently");
        outputExamples.ForEach(example => Console.WriteLine("    " + example));
        Console.WriteLine($"UTS 46 mapping: {mineAcceptsUts46Rejects} code points my mapping turns into PVALID/CONTEXT code points while UTS 46 rejects them or maps them to something not allowed");
        acceptExamples.ForEach(example => Console.WriteLine("    " + example));
        Console.WriteLine($"UTS 46 mapping: {mineRejectsUts46Accepts} code points UTS 46 turns into PVALID/CONTEXT code points while my mapping does not");
        rejectExamples.ForEach(example => Console.WriteLine("    " + example));
    }

    /// <summary>Whether every code point of a mapped text is PVALID, CONTEXTJ or CONTEXTO by the reference property.</summary>
    private static bool Acceptable(string text, string[] referenceProperty)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (referenceProperty[rune.Value] is not ("PVALID" or "CONTEXTJ" or "CONTEXTO"))
            {
                return false;
            }
        }

        return true;
    }

    private static string Hex(string text) => string.Join(" ", text.EnumerateRunes().Select(rune => rune.Value.ToString("X4", CultureInfo.InvariantCulture)));
}
