using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// The result of evaluating one instance against one schema, in the output format that <see cref="OutputFormat"/> names,
/// section 12.4 of the JSON Schema Core standard for 2020-12. It stands for the top object of the standard's output, whose
/// <c>keywordLocation</c> and <c>instanceLocation</c> are always the empty string. Only the library makes one.
/// </summary>
public sealed class EvaluationResult
{
    // The retained annotations of the Meta-Data vocabulary's examples, which GetExamples combines. Empty when annotations
    // were not collected.
    private readonly IReadOnlyList<OutputUnit> examplesAnnotations;

    /// <summary>Makes the result of the two-argument <see cref="Validator.Evaluate(Uri, JsonElement)"/>.</summary>
    internal EvaluationResult(bool valid, IReadOnlyList<OutputUnit> errors)
        : this(valid, OutputFormat.Basic, annotationsCollected: false, errors, [], [])
    {
    }

    internal EvaluationResult(
        bool valid,
        OutputFormat outputFormat,
        bool annotationsCollected,
        IReadOnlyList<OutputUnit> errors,
        IReadOnlyList<OutputUnit> annotations,
        IReadOnlyList<OutputUnit> examplesAnnotations)
    {
        Valid = valid;
        OutputFormat = outputFormat;
        AnnotationsCollected = annotationsCollected;
        Errors = errors;
        Annotations = annotations;
        this.examplesAnnotations = examplesAnnotations;
    }

    /// <summary>
    /// Whether the instance is valid against the schema.
    /// </summary>
    public bool Valid { get; }

    /// <summary>
    /// The standard's <c>errors</c> on the top object. Never <see langword="null"/>. Empty when <see cref="Valid"/> is
    /// <see langword="true"/>, and always empty with <see cref="OutputFormat.Flag"/>.
    /// <para>
    /// Basic: at least one unit: one for each keyword that failed and is part of why the instance is not valid, at each place in
    /// the instance where it failed. Every unit has <see cref="OutputUnit.Valid"/> <see langword="false"/> and
    /// <see cref="OutputUnit.Error"/> set. A root schema that is the boolean <c>false</c> gives one unit. The order of the units
    /// is not fixed.
    /// </para>
    /// <para>
    /// In Basic, a keyword that holds schemas, such as <c>items</c> or <c>$ref</c>, has a unit of its own when it failed, and so
    /// does each failed keyword under it. When its value is the one schema <c>false</c>, or a reference names the schema
    /// <c>false</c>, the keyword and that schema share one unit at each place the schema rejected. A failure that is not why the
    /// instance is not valid has no unit: one under <c>not</c> or <c>if</c>, one in a failed branch when the <c>anyOf</c> or
    /// <c>oneOf</c> itself passed, one under a <c>oneOf</c> that failed because more than one branch passed, and one for an item that
    /// <c>contains</c> did not match.
    /// </para>
    /// <para>
    /// Detailed: the nested results of the root after the condensing rules of section 12.4.3. At least one unit, each with
    /// <see cref="OutputUnit.Valid"/> <see langword="false"/>. A unit can stand for a schema.
    /// </para>
    /// <para>
    /// Verbose: one unit for each keyword of the root schema, so units whose <see cref="OutputUnit.Valid"/> is
    /// <see langword="true"/> are there too. When the root schema is the boolean <c>false</c>, one unit, the one Basic gives.
    /// </para>
    /// </summary>
    public IReadOnlyList<OutputUnit> Errors { get; }

    /// <summary>
    /// The standard's <c>annotations</c> on the top object. Never <see langword="null"/>. Empty when <see cref="Valid"/> is
    /// <see langword="false"/>, and empty when <see cref="AnnotationsCollected"/> is <see langword="false"/>. Otherwise it holds
    /// the units the format gives: in Basic one unit for each retained annotation, in Detailed the condensed tree, and in
    /// Verbose one unit for each keyword of the root schema. It can be empty when <see cref="Valid"/> is <see langword="true"/>.
    /// </summary>
    public IReadOnlyList<OutputUnit> Annotations { get; }

    /// <summary>
    /// The format of this result. <see cref="OutputFormat.Basic"/> from a form of <c>Evaluate</c> or <c>EvaluateAsync</c> that
    /// takes no format, such as <see cref="Validator.Evaluate(Uri, JsonElement)"/>.
    /// </summary>
    public OutputFormat OutputFormat { get; }

    /// <summary>
    /// <see langword="true"/> when the result came from a form of <c>Evaluate</c> or <c>EvaluateAsync</c> that takes an
    /// <see cref="JsonSchemaValidator.OutputFormat"/>, such as <see cref="Validator.Evaluate(Uri, JsonElement, OutputFormat)"/>, with
    /// <see cref="OutputFormat.Basic"/>, <see cref="OutputFormat.Detailed"/> or <see cref="OutputFormat.Verbose"/>.
    /// <see langword="false"/> from a form that takes none, such as <see cref="Validator.Evaluate(Uri, JsonElement)"/>, and with
    /// <see cref="OutputFormat.Flag"/>. It tells "no annotation was retained" apart from "annotations were not collected".
    /// </summary>
    public bool AnnotationsCollected { get; }

    /// <summary>
    /// Section 9.5 of the JSON Schema Validation standard for 2020-12: one flat JSON array of the values of every retained
    /// <c>examples</c> annotation at <paramref name="instanceLocation"/>. Only <c>examples</c> as the Meta-Data vocabulary
    /// defines it counts, in a schema resource where that vocabulary is in effect. The items of each array value are items of
    /// the result, and a value that is not an array is one item. The items of one value stay together and in their order. The
    /// order between schema locations is not fixed. Duplicates are kept.
    /// </summary>
    /// <param name="instanceLocation">A JSON Pointer to a place in the instance, as plain text, as <see cref="OutputUnit.InstanceLocation"/> gives it.</param>
    /// <returns>
    /// The array, which is <c>[]</c> when every annotation that counts there is an empty array. <see langword="null"/> when
    /// <see cref="AnnotationsCollected"/> is <see langword="false"/>, or when no annotation that counts is at that place.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="instanceLocation"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The array would be larger than a <see cref="JsonElement"/> can hold. The result and its units are unchanged and stay usable.
    /// </exception>
    public JsonElement? GetExamples(string instanceLocation)
    {
        ArgumentNullException.ThrowIfNull(instanceLocation);
        if (!AnnotationsCollected)
        {
            return null;
        }

        List<JsonElement>? values = null;
        long size = 2;
        long itemCount = 0;
        foreach (OutputUnit unit in examplesAnnotations)
        {
            if (unit.InstanceLocation != instanceLocation || unit.Annotation is not JsonElement value)
            {
                continue;
            }

            (values ??= []).Add(value);
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in value.EnumerateArray())
                {
                    size += JsonMarshal.GetRawUtf8Value(item).Length;
                    itemCount++;
                }
            }
            else
            {
                size += JsonMarshal.GetRawUtf8Value(value).Length;
                itemCount++;
            }
        }

        if (values is null)
        {
            return null;
        }

        // The commas between the items.
        size += Math.Max(0, itemCount - 1);
        if (size > Array.MaxLength)
        {
            throw new InvalidOperationException(string.Create(
                CultureInfo.InvariantCulture,
                $"The examples at the instance location '{instanceLocation}' would make a JSON array of {size} bytes, more than the "
                + $"{Array.MaxLength} bytes a JsonElement can hold. The values are still in the units of Annotations, one by one."));
        }

        byte[] text = new byte[size];
        int position = 0;
        text[position++] = (byte)'[';
        bool first = true;
        foreach (JsonElement value in values)
        {
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in value.EnumerateArray())
                {
                    Append(text, ref position, JsonMarshal.GetRawUtf8Value(item), ref first);
                }
            }
            else
            {
                Append(text, ref position, JsonMarshal.GetRawUtf8Value(value), ref first);
            }
        }

        text[position] = (byte)']';
        return AnnotationValues.Parse(text);
    }

    private static void Append(byte[] text, ref int position, ReadOnlySpan<byte> item, ref bool first)
    {
        if (!first)
        {
            text[position++] = (byte)',';
        }

        first = false;
        item.CopyTo(text.AsSpan(position));
        position += item.Length;
    }
}
