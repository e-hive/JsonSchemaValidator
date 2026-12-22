using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Compares a result of the output formats with an expected result written as the standard's JSON, the shape of
/// section 12.4 of the JSON Schema Core standard for 2020-12. Used by OutputFormatCaseTests, VerboseKeywordTests and
/// DetailedFormatTests only.
/// <para>
/// The JSON maps to the public classes as follows. The top object is the
/// <see cref="EvaluationResult"/>: its <c>valid</c> is <see cref="EvaluationResult.Valid"/>, its <c>errors</c> and
/// <c>annotations</c> are <see cref="EvaluationResult.Errors"/> and <see cref="EvaluationResult.Annotations"/>, and its
/// empty <c>keywordLocation</c> and <c>instanceLocation</c> have no property. Each unit maps field for field to an
/// <see cref="OutputUnit"/>. A missing <c>errors</c> or <c>annotations</c> is an empty list. A missing <c>error</c> is
/// <see langword="null"/>, and a present one is any text that is not empty, because the wording is not part of the
/// contract. A missing <c>annotation</c> is <see langword="null"/>. A present one is compared by value.
/// </para>
/// <para>
/// The order of units in a list is not fixed. So each list is rendered with its units sorted by
/// their own rendered text, and two trees are equal when their rendered texts are equal. Strings are read from raw JSON
/// text and written with every character outside printable ASCII as a \u escape, so that a string that holds half of a
/// surrogate pair is compared without System.Text.Json's GetString, which throws for it.
/// </para>
/// </summary>
internal static class OutputFormatCaseTree
{
    /// <summary>The retrieval URI of the schema of every case.</summary>
    public const string CaseSchemaUri = "https://example.com/s";

    /// <summary>
    /// Renders an expected result. A unit with no <c>absoluteKeywordLocation</c> gets <paramref name="defaultBase"/>
    /// followed by its keyword location, which is allowed only for a keyword location that needs no percent-encoding.
    /// </summary>
    public static string RenderExpected(string expectedJson, string defaultBase = CaseSchemaUri + "#")
    {
        using JsonDocument document = JsonDocument.Parse(expectedJson);
        JsonElement root = document.RootElement;
        StringBuilder text = new();
        text.Append("valid=").Append(root.GetProperty("valid").GetBoolean() ? "true" : "false").Append('\n');
        AppendList(text, "errors", ExpectedChildren(root, "errors", defaultBase, 1));
        AppendList(text, "annotations", ExpectedChildren(root, "annotations", defaultBase, 1));
        return text.ToString();
    }

    /// <summary>Renders an actual result the same way as <see cref="RenderExpected"/>.</summary>
    public static string RenderActual(EvaluationResult result)
    {
        StringBuilder text = new();
        text.Append("valid=").Append(result.Valid ? "true" : "false").Append('\n');
        AppendList(text, "errors", ActualChildren(result.Errors, 1));
        AppendList(text, "annotations", ActualChildren(result.Annotations, 1));
        return text.ToString();
    }

    /// <summary>The canonical text of a JSON value, the same for an expected value and an actual one.</summary>
    public static string CanonicalJson(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                List<(string Name, string Value)> members = [];
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    string name = Unescape(Encoding.UTF8.GetString(JsonMarshal.GetRawUtf8PropertyName(property)));
                    members.Add((name, CanonicalJson(property.Value)));
                }

                return "{" + string.Join(",", members
                    .OrderBy(member => member.Name, StringComparer.Ordinal)
                    .Select(member => Quote(member.Name) + ":" + member.Value)) + "}";
            case JsonValueKind.Array:
                return "[" + string.Join(",", value.EnumerateArray().Select(CanonicalJson)) + "]";
            case JsonValueKind.String:
                return Quote(ReadString(value));
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                return value.GetRawText();
            default:
                return "<a JsonElement with no value>";
        }
    }

    /// <summary>The value of a JSON string, read from its raw text, so that half of a surrogate pair is kept.</summary>
    public static string ReadString(JsonElement value)
    {
        string raw = value.GetRawText();
        return Unescape(raw[1..^1]);
    }

    /// <summary>A string as a JSON string literal with every character outside printable ASCII escaped.</summary>
    public static string Quote(string value)
    {
        StringBuilder literal = new("\"");
        foreach (char character in value)
        {
            if (character == '"' || character == '\\')
            {
                literal.Append('\\').Append(character);
            }
            else if (character < ' ' || character > '~')
            {
                literal.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                literal.Append(character);
            }
        }

        return literal.Append('"').ToString();
    }

    /// <summary>Every unit of a tree, depth first, with the root's own lists first.</summary>
    public static IEnumerable<OutputUnit> AllUnits(EvaluationResult result)
    {
        Stack<OutputUnit> pending = new(result.Errors.Concat(result.Annotations).Reverse());
        while (pending.Count > 0)
        {
            OutputUnit unit = pending.Pop();
            yield return unit;
            foreach (OutputUnit child in unit.Errors.Concat(unit.Annotations).Reverse())
            {
                pending.Push(child);
            }
        }
    }

    private static List<string> ExpectedChildren(JsonElement parent, string listName, string defaultBase, int depth)
    {
        List<string> rendered = [];
        if (parent.TryGetProperty(listName, out JsonElement list))
        {
            foreach (JsonElement unit in list.EnumerateArray())
            {
                rendered.Add(RenderExpectedUnit(unit, defaultBase, depth));
            }
        }

        return rendered;
    }

    private static string RenderExpectedUnit(JsonElement unit, string defaultBase, int depth)
    {
        string keywordLocation = ReadString(unit.GetProperty("keywordLocation"));
        string absoluteKeywordLocation;
        if (unit.TryGetProperty("absoluteKeywordLocation", out JsonElement absolute))
        {
            absoluteKeywordLocation = ReadString(absolute);
        }
        else
        {
            if (!keywordLocation.All(character => char.IsAsciiLetterOrDigit(character) || character is '/' or '$' or '_' or '-'))
            {
                throw new InvalidOperationException($"The expected unit at '{keywordLocation}' needs an explicit absoluteKeywordLocation.");
            }

            absoluteKeywordLocation = defaultBase + keywordLocation;
        }

        string error = unit.TryGetProperty("error", out _) ? "set" : "absent";
        string annotation = unit.TryGetProperty("annotation", out JsonElement value) ? CanonicalJson(value) : "absent";

        StringBuilder text = new();
        AppendUnitLine(
            text,
            depth,
            unit.GetProperty("valid").GetBoolean(),
            keywordLocation,
            absoluteKeywordLocation,
            ReadString(unit.GetProperty("instanceLocation")),
            error,
            annotation);
        AppendList(text, "errors", ExpectedChildren(unit, "errors", defaultBase, depth + 1), depth);
        AppendList(text, "annotations", ExpectedChildren(unit, "annotations", defaultBase, depth + 1), depth);
        return text.ToString();
    }

    private static List<string> ActualChildren(IReadOnlyList<OutputUnit>? units, int depth)
    {
        if (units is null)
        {
            return ["<the list is null>"];
        }

        return units.Select(unit => RenderActualUnit(unit, depth)).ToList();
    }

    private static string RenderActualUnit(OutputUnit unit, int depth)
    {
        string error = unit.Error switch
        {
            null => "absent",
            "" => "empty",
            _ => "set",
        };
        string annotation = unit.Annotation is JsonElement value
            ? value.ValueKind == JsonValueKind.Undefined ? "<a JsonElement with no value>" : CanonicalJson(value)
            : "absent";

        StringBuilder text = new();
        AppendUnitLine(text, depth, unit.Valid, unit.KeywordLocation, unit.AbsoluteKeywordLocation, unit.InstanceLocation, error, annotation);
        AppendList(text, "errors", ActualChildren(unit.Errors, depth + 1), depth);
        AppendList(text, "annotations", ActualChildren(unit.Annotations, depth + 1), depth);
        return text.ToString();
    }

    private static void AppendUnitLine(
        StringBuilder text,
        int depth,
        bool valid,
        string keywordLocation,
        string absoluteKeywordLocation,
        string instanceLocation,
        string error,
        string annotation)
    {
        text.Append(' ', depth * 4)
            .Append("valid=").Append(valid ? "true" : "false")
            .Append(" keywordLocation=").Append(Quote(keywordLocation))
            .Append(" absoluteKeywordLocation=").Append(Quote(absoluteKeywordLocation))
            .Append(" instanceLocation=").Append(Quote(instanceLocation))
            .Append(" error=").Append(error)
            .Append(" annotation=").Append(annotation)
            .Append('\n');
    }

    private static void AppendList(StringBuilder text, string listName, List<string> renderedUnits, int depth = 0)
    {
        if (renderedUnits.Count == 0)
        {
            return;
        }

        text.Append(' ', (depth * 4) + 2).Append(listName).Append(":\n");
        foreach (string rendered in renderedUnits.OrderBy(rendered => rendered, StringComparer.Ordinal))
        {
            text.Append(rendered);
        }
    }

    private static string Unescape(string raw)
    {
        StringBuilder value = new(raw.Length);
        for (int index = 0; index < raw.Length; index++)
        {
            char character = raw[index];
            if (character != '\\')
            {
                value.Append(character);
                continue;
            }

            index++;
            switch (raw[index])
            {
                case 'b': value.Append('\b'); break;
                case 'f': value.Append('\f'); break;
                case 'n': value.Append('\n'); break;
                case 'r': value.Append('\r'); break;
                case 't': value.Append('\t'); break;
                case 'u':
                    value.Append((char)int.Parse(raw.AsSpan(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    index += 4;
                    break;
                default: value.Append(raw[index]); break;
            }
        }

        return value.ToString();
    }
}
