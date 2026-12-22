using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace JsonSchemaValidator;

/// <summary>
/// Reads JSON strings and property names as .NET strings.
/// JSON allows a string to hold half of a surrogate pair, written as an escape such as \uD800.
/// System.Text.Json parses that text and then refuses to hand it over as a string.
/// These methods hand it over, with the half pair in it, so a valid JSON text never makes evaluation throw.
/// </summary>
internal static class JsonText
{
    // The longest name that is read into a buffer on the stack.
    private const int LongestNameOnStack = 128;

    /// <summary>Reads a JSON element of kind String.</summary>
    public static string GetString(JsonElement element)
    {
        try
        {
            return element.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // The raw text of a string value has its quotes.
            ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(element);
            return Unescape(raw[1..^1]);
        }
    }

    /// <summary>Reads the name of a property.</summary>
    public static string GetName(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            // The raw text of a property name has no quotes.
            return Unescape(JsonMarshal.GetRawUtf8PropertyName(property));
        }
    }

    /// <summary>
    /// Looks up the name of a property in a dictionary that compares its keys by ordinal. It makes no string for a name of up to 128
    /// characters in ASCII with no escape. It is never inlined, so that its buffer takes no stack from the method that calls it.
    /// A name whose bytes are not valid UTF-8, which a document parsed from bytes can hold, is not looked up, and
    /// <paramref name="nameIsValidUtf8"/> is then <see langword="false"/>. <see cref="GetName"/> reads such bytes as U+FFFD, and
    /// <see cref="TryGetProperty(JsonElement, string, bool, out JsonElement)"/> compares the bytes, so the two can differ for it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool TryFindName(JsonProperty property, Dictionary<string, int> valuesByName, out int value, out bool nameIsValidUtf8)
    {
        ReadOnlySpan<byte> rawName = JsonMarshal.GetRawUtf8PropertyName(property);
        nameIsValidUtf8 = true;
        Span<char> buffer = stackalloc char[LongestNameOnStack];
        if (rawName.Length <= buffer.Length
            && !rawName.Contains((byte)'\\')
            && Ascii.ToUtf16(rawName, buffer, out int length) == OperationStatus.Done)
        {
            return valuesByName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(buffer[..length], out value);
        }

        if (!Utf8.IsValid(rawName))
        {
            nameIsValidUtf8 = false;
            value = default;
            return false;
        }

        return valuesByName.TryGetValue(GetName(property), out value);
    }

    /// <summary>
    /// Finds a property of a JSON object by name. When the object has the name more than once, the last one is found,
    /// as System.Text.Json does.
    /// </summary>
    public static bool TryGetProperty(JsonElement instance, string name, bool nameHasHalfSurrogatePair, out JsonElement value)
    {
        if (nameHasHalfSurrogatePair)
        {
            // System.Text.Json cannot look up a name that is not well-formed UTF-16.
            return FindByReadingEveryName(instance, name, out value);
        }

        try
        {
            return instance.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException)
        {
            // Another name in the object holds half of a surrogate pair. System.Text.Json throws when the lookup compares with it,
            // so the names are read one by one, as GetName reads them.
            return FindByReadingEveryName(instance, name, out value);
        }
    }

    /// <summary>The same as <see cref="TryGetProperty(JsonElement, string, bool, out JsonElement)"/> for a name that is well-formed, such as a keyword.</summary>
    public static bool TryGetProperty(JsonElement instance, string name, out JsonElement value)
    {
        return TryGetProperty(instance, name, nameHasHalfSurrogatePair: false, out value);
    }

    private static bool FindByReadingEveryName(JsonElement instance, string name, out JsonElement value)
    {
        bool found = false;
        value = default;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            if (string.Equals(GetName(property), name, StringComparison.Ordinal))
            {
                value = property.Value;
                found = true;
            }
        }

        return found;
    }

    /// <summary>True when the text holds a surrogate that is not part of a pair.</summary>
    public static bool HasHalfSurrogatePair(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (char.IsHighSurrogate(character))
            {
                if (index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    index++;
                    continue;
                }

                return true;
            }

            if (char.IsLowSurrogate(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The length of a string as the standard counts it: in characters as RFC 8259 defines them, which are Unicode code points.
    /// A surrogate pair is one character. Half of a pair is one character.
    /// </summary>
    public static long CountCharacters(string text)
    {
        long count = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }

            count++;
        }

        return count;
    }

    private static string Unescape(ReadOnlySpan<byte> rawUtf8)
    {
        // The parser has already checked the text, so every escape here is complete.
        string raw = Encoding.UTF8.GetString(rawUtf8);
        StringBuilder builder = new(raw.Length);
        for (int index = 0; index < raw.Length; index++)
        {
            char character = raw[index];
            if (character != '\\')
            {
                builder.Append(character);
                continue;
            }

            index++;
            switch (raw[index])
            {
                case 'b':
                    builder.Append('\b');
                    break;
                case 'f':
                    builder.Append('\f');
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'u':
                    builder.Append((char)Convert.ToInt32(raw.Substring(index + 1, 4), 16));
                    index += 4;
                    break;
                default:
                    // A quote, a backslash or a slash.
                    builder.Append(raw[index]);
                    break;
            }
        }

        return builder.ToString();
    }
}
