using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// A member of an object schema whose only effect is to produce an annotation whose value is the member's value: the
/// Meta-Data keywords, the Content keywords, <c>format</c> when it does not assert, and an unknown keyword where section 4.3.1
/// of the Core standard makes it an annotation. The compiler makes one for each, in <see cref="CompiledSchema.AnnotationKeywords"/>.
/// Evaluation reads them only when annotations are collected.
/// </summary>
internal sealed class AnnotationKeyword
{
    /// <summary>The keywords that produce their value as an annotation when a vocabulary in effect defines them.</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        // Section 9 of the Validation standard.
        "title", "description", "default", "deprecated", "readOnly", "writeOnly", "examples",

        // Section 8 of the Validation standard.
        "contentEncoding", "contentMediaType", "contentSchema",

        // Section 7.2 of the Validation standard, when format does not assert.
        "format",
    };

    /// <summary>
    /// The keywords that produce an annotation only for a string. Section 8.2 of the Validation standard: "All keywords in this
    /// section apply only to strings".
    /// </summary>
    public static readonly IReadOnlySet<string> StringOnlyNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "contentEncoding", "contentMediaType", "contentSchema",
    };

    /// <param name="name">The member's name.</param>
    /// <param name="value">The member's value as RFC 8259 JSON, made once when the schema is compiled.</param>
    /// <param name="appliesOnlyToStrings">Whether the annotation is produced only when the instance is a string.</param>
    /// <param name="isMetaDataExamples">
    /// Whether the member is <c>examples</c> as the Meta-Data vocabulary defines it, so that
    /// <see cref="EvaluationResult.GetExamples"/> combines its values. Section 9.5 of the Validation standard.
    /// </param>
    public AnnotationKeyword(string name, JsonElement value, bool appliesOnlyToStrings, bool isMetaDataExamples)
    {
        Name = name;
        Value = value;
        AppliesOnlyToStrings = appliesOnlyToStrings;
        IsMetaDataExamples = isMetaDataExamples;
    }

    public string Name { get; }

    public JsonElement Value { get; }

    public bool AppliesOnlyToStrings { get; }

    public bool IsMetaDataExamples { get; }
}

/// <summary>
/// Builds the values of annotations. Every value is RFC 8259 JSON: its tokens in order, with no comments, no trailing commas and
/// no whitespace. Every string and property name keeps its bytes as written, escapes included, so half of a surrogate pair
/// written as <c>\uD800</c> stays as it is. No value depends on the <see cref="JsonDocument"/> of the instance or of the schema.
/// </summary>
internal static class AnnotationValues
{
    private static readonly JsonReaderOptions UnlimitedDepth = new() { MaxDepth = int.MaxValue };

    /// <summary>The annotation <c>true</c>, of <c>items</c> and <c>unevaluatedItems</c>.</summary>
    public static readonly JsonElement True = Parse("true"u8.ToArray());

    /// <summary>
    /// The value as RFC 8259 JSON. A schema given to <see cref="Validator.AddSchema(Uri, JsonElement)"/> may have been parsed with
    /// comments or trailing commas allowed, and its raw text keeps them. This gives the same value with comments, trailing commas
    /// and whitespace left out. It has no depth limit.
    /// </summary>
    public static JsonElement ToRfc8259Json(JsonElement value)
    {
        ReadOnlySpan<byte> raw = JsonMarshal.GetRawUtf8Value(value);
        Utf8JsonReader reader = new(raw, new JsonReaderOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
            MaxDepth = int.MaxValue,
        });

        ArrayBufferWriter<byte> output = new(Math.Max(raw.Length, 1));

        // One entry for each object or array that is open: whether a member or item has been written in it.
        Stack<bool> hasContent = new();
        bool afterPropertyName = false;
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
            {
                output.Write(reader.TokenType == JsonTokenType.EndObject ? "}"u8 : "]"u8);
                hasContent.Pop();
                continue;
            }

            if (!afterPropertyName && hasContent.Count > 0)
            {
                if (hasContent.Pop())
                {
                    output.Write(","u8);
                }

                hasContent.Push(true);
            }

            afterPropertyName = false;
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    output.Write("{"u8);
                    hasContent.Push(false);
                    break;
                case JsonTokenType.StartArray:
                    output.Write("["u8);
                    hasContent.Push(false);
                    break;
                case JsonTokenType.PropertyName:
                    output.Write("\""u8);
                    output.Write(reader.ValueSpan);
                    output.Write("\":"u8);
                    afterPropertyName = true;
                    break;
                case JsonTokenType.String:
                    output.Write("\""u8);
                    output.Write(reader.ValueSpan);
                    output.Write("\""u8);
                    break;
                default:
                    // A number, true, false or null: its text as written.
                    output.Write(reader.ValueSpan);
                    break;
            }
        }

        return Parse(output.WrittenSpan);
    }

    /// <summary>
    /// A JSON array of the names of the properties, each copied from the instance's raw text, still escaped, so that two different
    /// names stay different also when one holds half of a surrogate pair. Returns <see langword="null"/>, with the size the array
    /// would have, when it would be larger than a <see cref="JsonElement"/> can hold.
    /// </summary>
    public static JsonElement? FromPropertyNames(IReadOnlyList<JsonProperty> properties, out long size)
    {
        size = 2 + Math.Max(0, properties.Count - 1);
        foreach (JsonProperty property in properties)
        {
            size += JsonMarshal.GetRawUtf8PropertyName(property).Length + 2;
        }

        if (size > Array.MaxLength)
        {
            return null;
        }

        byte[] text = new byte[size];
        int position = 0;
        text[position++] = (byte)'[';
        for (int index = 0; index < properties.Count; index++)
        {
            if (index > 0)
            {
                text[position++] = (byte)',';
            }

            ReadOnlySpan<byte> name = JsonMarshal.GetRawUtf8PropertyName(properties[index]);
            text[position++] = (byte)'"';
            name.CopyTo(text.AsSpan(position));
            position += name.Length;
            text[position++] = (byte)'"';
        }

        text[position] = (byte)']';
        return Parse(text);
    }

    /// <summary>
    /// A JSON array of indexes, in the order given. Returns <see langword="null"/>, with the size the array would have, when it
    /// would be larger than a <see cref="JsonElement"/> can hold.
    /// </summary>
    public static JsonElement? FromIndexes(IReadOnlyList<int> indexes, out long size)
    {
        size = 2 + Math.Max(0, indexes.Count - 1);
        foreach (int index in indexes)
        {
            size += CountDigits(index);
        }

        if (size > Array.MaxLength)
        {
            return null;
        }

        byte[] text = new byte[size];
        int position = 0;
        text[position++] = (byte)'[';
        for (int item = 0; item < indexes.Count; item++)
        {
            if (item > 0)
            {
                text[position++] = (byte)',';
            }

            indexes[item].TryFormat(text.AsSpan(position), out int written, default, CultureInfo.InvariantCulture);
            position += written;
        }

        text[position] = (byte)']';
        return Parse(text);
    }

    /// <summary>A whole number that is not negative, as a JSON number.</summary>
    public static JsonElement FromIndex(int index)
    {
        return Parse(System.Text.Encoding.UTF8.GetBytes(index.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Parses JSON text the library made, with no depth limit, into a value that owns its own copy of the text.</summary>
    public static JsonElement Parse(ReadOnlySpan<byte> text)
    {
        Utf8JsonReader reader = new(text, UnlimitedDepth);
        return JsonElement.ParseValue(ref reader);
    }

    private static int CountDigits(int value)
    {
        int digits = 1;
        while (value >= 10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }
}
