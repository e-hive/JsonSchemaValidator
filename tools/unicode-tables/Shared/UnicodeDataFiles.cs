using System.Globalization;

namespace JsonSchemaValidator.Tools;

/// <summary>
/// Reads Unicode Character Database files as text. Each data line is "first[..last] ; field ; field # comment".
/// </summary>
internal static class UnicodeDataFiles
{
    public const int CodePointCount = 0x110000;

    /// <summary>Reads a property file into one value per code point; code points not listed get the default value.</summary>
    public static string[] ReadProperty(string path, string defaultValue, int field = 1)
    {
        string[] values = new string[CodePointCount];
        Array.Fill(values, defaultValue);
        foreach ((int first, int last, string[] fields) in ReadLines(path))
        {
            for (int codePoint = first; codePoint <= last; codePoint++)
            {
                values[codePoint] = fields.Length > field ? fields[field] : string.Empty;
            }
        }

        return values;
    }

    /// <summary>Reads a binary property (lines "range ; Name") into a set for one property name.</summary>
    public static bool[] ReadBinaryProperty(string path, string propertyName)
    {
        bool[] values = new bool[CodePointCount];
        foreach ((int first, int last, string[] fields) in ReadLines(path))
        {
            if (fields[1] == propertyName)
            {
                for (int codePoint = first; codePoint <= last; codePoint++)
                {
                    values[codePoint] = true;
                }
            }
        }

        return values;
    }

    /// <summary>General category from UnicodeData.txt, with "First"/"Last" ranges filled. Unlisted code points are Cn.</summary>
    public static string[] ReadGeneralCategory(string path)
    {
        string[] values = new string[CodePointCount];
        Array.Fill(values, "Cn");
        int rangeStart = -1;
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0)
            {
                continue;
            }

            string[] fields = line.Split(';');
            int codePoint = int.Parse(fields[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (fields[1].EndsWith(", First>", StringComparison.Ordinal))
            {
                rangeStart = codePoint;
                continue;
            }

            if (fields[1].EndsWith(", Last>", StringComparison.Ordinal))
            {
                for (int inRange = rangeStart; inRange <= codePoint; inRange++)
                {
                    values[inRange] = fields[2];
                }

                continue;
            }

            values[codePoint] = fields[2];
        }

        return values;
    }

    /// <summary>Yields every data line as a code point range and its trimmed fields (field 0 is the range text).</summary>
    public static IEnumerable<(int First, int Last, string[] Fields)> ReadLines(string path)
    {
        foreach (string rawLine in File.ReadLines(path))
        {
            int hash = rawLine.IndexOf('#', StringComparison.Ordinal);
            string line = (hash >= 0 ? rawLine.Substring(0, hash) : rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            string[] fields = line.Split(';').Select(field => field.Trim()).ToArray();
            string range = fields[0];
            int dots = range.IndexOf("..", StringComparison.Ordinal);
            int first = int.Parse(dots >= 0 ? range.Substring(0, dots) : range, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int last = dots >= 0 ? int.Parse(range.Substring(dots + 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : first;
            yield return (first, last, fields);
        }
    }

    /// <summary>Reads the IANA IDNA property CSV ("Codepoint,Property,Status,Description").</summary>
    public static string[] ReadIanaProperties(string path)
    {
        string[] values = new string[CodePointCount];
        Array.Fill(values, "UNASSIGNED");
        foreach (string line in File.ReadLines(path).Skip(1))
        {
            string[] fields = line.Split(',');
            if (fields.Length < 2 || fields[0].Length == 0)
            {
                continue;
            }

            string range = fields[0];
            int dash = range.IndexOf('-', StringComparison.Ordinal);
            int first = int.Parse(dash >= 0 ? range.Substring(0, dash) : range, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int last = dash >= 0 ? int.Parse(range.Substring(dash + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : first;
            for (int codePoint = first; codePoint <= last; codePoint++)
            {
                values[codePoint] = fields[1];
            }
        }

        return values;
    }

    /// <summary>The RFC 5892 section 3 derived property computed from the Unicode 16.0.0 files.</summary>
    public static string[] ComputeIdnaProperty(string folder, string[] generalCategory)
    {
        bool[] defaultIgnorable = ReadBinaryProperty(Path.Combine(folder, "DerivedCoreProperties.txt"), "Default_Ignorable_Code_Point");
        bool[] whiteSpace = ReadBinaryProperty(Path.Combine(folder, "PropList.txt"), "White_Space");
        bool[] noncharacter = ReadBinaryProperty(Path.Combine(folder, "PropList.txt"), "Noncharacter_Code_Point");
        bool[] joinControl = ReadBinaryProperty(Path.Combine(folder, "PropList.txt"), "Join_Control");
        bool[] unstable = ReadBinaryProperty(Path.Combine(folder, "DerivedNormalizationProps.txt"), "Changes_When_NFKC_Casefolded");
        string[] blocks = ReadProperty(Path.Combine(folder, "Blocks.txt"), "No_Block");
        string[] hangul = ReadProperty(Path.Combine(folder, "HangulSyllableType.txt"), "NA");
        Dictionary<int, string> exceptions = new()
        {
            [0x00DF] = "PVALID", [0x03C2] = "PVALID", [0x06FD] = "PVALID", [0x06FE] = "PVALID", [0x0F0B] = "PVALID", [0x3007] = "PVALID",
            [0x00B7] = "CONTEXTO", [0x0375] = "CONTEXTO", [0x05F3] = "CONTEXTO", [0x05F4] = "CONTEXTO", [0x30FB] = "CONTEXTO",
            [0x0640] = "DISALLOWED", [0x07FA] = "DISALLOWED", [0x302E] = "DISALLOWED", [0x302F] = "DISALLOWED",
            [0x3031] = "DISALLOWED", [0x3032] = "DISALLOWED", [0x3033] = "DISALLOWED", [0x3034] = "DISALLOWED", [0x3035] = "DISALLOWED", [0x303B] = "DISALLOWED",
        };
        for (int codePoint = 0x0660; codePoint <= 0x0669; codePoint++)
        {
            exceptions[codePoint] = "CONTEXTO";
        }

        for (int codePoint = 0x06F0; codePoint <= 0x06F9; codePoint++)
        {
            exceptions[codePoint] = "CONTEXTO";
        }

        string[] result = new string[CodePointCount];
        for (int codePoint = 0; codePoint < CodePointCount; codePoint++)
        {
            string category = generalCategory[codePoint];
            if (exceptions.TryGetValue(codePoint, out string? exception))
            {
                result[codePoint] = exception;
            }
            else if (category == "Cn" && !noncharacter[codePoint])
            {
                result[codePoint] = "UNASSIGNED";
            }
            else if ((codePoint >= 'a' && codePoint <= 'z') || (codePoint >= '0' && codePoint <= '9') || codePoint == '-')
            {
                result[codePoint] = "PVALID";
            }
            else if (joinControl[codePoint])
            {
                result[codePoint] = "CONTEXTJ";
            }
            else if (unstable[codePoint]
                || defaultIgnorable[codePoint] || whiteSpace[codePoint] || noncharacter[codePoint]
                || blocks[codePoint] is "Combining Diacritical Marks for Symbols" or "Musical Symbols" or "Ancient Greek Musical Notation"
                || hangul[codePoint] is "L" or "V" or "T")
            {
                result[codePoint] = "DISALLOWED";
            }
            else if (category is "Ll" or "Lu" or "Lo" or "Nd" or "Lm" or "Mn" or "Mc")
            {
                result[codePoint] = "PVALID";
            }
            else
            {
                result[codePoint] = "DISALLOWED";
            }
        }

        return result;
    }
}
