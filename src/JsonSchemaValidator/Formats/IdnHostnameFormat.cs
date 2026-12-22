using System.Buffers;
using System.Globalization;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// The "idn-hostname" format of JSON Schema Validation 2020-12 section 7.3.3: a host name as RFC 1123 section 2.1
/// defines it, or an internationalized host name as RFC 5890 section 2.3.2.3 defines it, with labels checked by
/// RFC 5891, RFC 5892, RFC 5893 and RFC 3492.
/// Before the checks, each label is mapped as UTS 46 section 4 step 1 and 2 describe, because the required tests
/// expect it: ignored code points are removed, and the label is case folded and normalized to NFKC.
/// </summary>
internal static class IdnHostnameFormat
{
    /// <summary>The longest domain name in its ASCII form: 255 octets on the wire (RFC 1034 section 3.1) less the length octets.</summary>
    private const int MaximumNameLength = 253;

    /// <summary>
    /// Whether the text is a valid internationalized host name. Labels are split at U+002E, U+3002, U+FF0E and U+FF61
    /// (RFC 3490 section 3.1 and RFC 5890 section 2.3.2.1). Every label must be non-empty after mapping.
    /// A label that is all ASCII and starts with "xn--" must be an A-label. Another all-ASCII label must be letters,
    /// digits and hyphens with the hyphen rules of RFC 5891 section 4.2.3.1. Any other label must be a U-label
    /// whose A-label form is at most 63 octets. The ASCII form of the whole name is at most 253 octets,
    /// and the whole name satisfies the Bidi rule of RFC 5893.
    /// </summary>
    public static bool IsValid(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (!TrySplitLabels(text, out List<List<int>> rawLabels))
        {
            return false;
        }

        List<IReadOnlyList<int>> labelsForBidi = new(rawLabels.Count);
        int asciiLength = rawLabels.Count - 1;
        foreach (List<int> rawLabel in rawLabels)
        {
            if (!TryMapLabel(rawLabel, out string mapped))
            {
                return false;
            }

            if (!TryCheckLabel(mapped, out List<int> uLabel, out int asciiLabelLength))
            {
                return false;
            }

            labelsForBidi.Add(uLabel);
            asciiLength += asciiLabelLength;
        }

        if (asciiLength > MaximumNameLength)
        {
            return false;
        }

        return BidiRule.IsSatisfied(labelsForBidi);
    }

    /// <summary>
    /// Reads the text as code points and splits it into labels at the four label separators of RFC 3490 section 3.1.
    /// Fails on a lone surrogate.
    /// </summary>
    private static bool TrySplitLabels(string text, out List<List<int>> labels)
    {
        labels = [];
        List<int> current = [];
        ReadOnlySpan<char> remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            OperationStatus status = Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                return false;
            }

            remaining = remaining.Slice(consumed);
            if (IsLabelSeparator(rune.Value))
            {
                labels.Add(current);
                current = [];
            }
            else
            {
                current.Add(rune.Value);
            }
        }

        labels.Add(current);
        return true;
    }

    /// <summary>U+002E FULL STOP, U+3002 IDEOGRAPHIC FULL STOP, U+FF0E FULLWIDTH FULL STOP, U+FF61 HALFWIDTH IDEOGRAPHIC FULL STOP.</summary>
    private static bool IsLabelSeparator(int codePoint)
    {
        return codePoint == 0x002E || codePoint == 0x3002 || codePoint == 0xFF0E || codePoint == 0xFF61;
    }

    /// <summary>
    /// Maps one label as UTS 46 section 4 steps 1 and 2 describe, with the data .NET ships:
    /// removes the code points that the UTS 46 mapping table marks "ignored", then normalizes to NFKC,
    /// case folds, and normalizes to NFKC again. U+00DF and U+03C2 are kept as they are, because UTS 46
    /// nontransitional processing keeps its deviation characters. Fails on an empty result and on an unassigned
    /// code point, which no valid label can hold.
    /// </summary>
    internal static bool TryMapLabel(List<int> rawLabel, out string mapped)
    {
        mapped = string.Empty;
        StringBuilder kept = new(rawLabel.Count + 4);
        foreach (int codePoint in rawLabel)
        {
            if (CodePointRanges.Contains(UnicodeDataTables.Uts46Ignored, codePoint))
            {
                continue;
            }

            if (CharUnicodeInfo.GetUnicodeCategory(codePoint) == UnicodeCategory.OtherNotAssigned)
            {
                return false;
            }

            kept.Append(new Rune(codePoint).ToString());
        }

        if (kept.Length == 0)
        {
            return false;
        }

        string decomposed = kept.ToString().Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD);
        StringBuilder folded = new(decomposed.Length + 4);
        foreach (Rune rune in decomposed.EnumerateRunes())
        {
            bool isDeviation = rune.Value == 0x00DF || rune.Value == 0x03C2;
            folded.Append((isDeviation ? rune : IdnaDerivedProperty.FoldCase(rune)).ToString());
        }

        mapped = folded.ToString().Normalize(NormalizationForm.FormKC);
        return mapped.Length > 0;
    }

    /// <summary>
    /// Checks one mapped label and gives its code points for the Bidi rule and the length of its ASCII form.
    /// </summary>
    private static bool TryCheckLabel(string mapped, out List<int> uLabel, out int asciiLabelLength)
    {
        asciiLabelLength = 0;
        uLabel = [];
        bool isAscii = true;
        foreach (char character in mapped)
        {
            if (character >= 0x80)
            {
                isAscii = false;
                break;
            }
        }

        if (isAscii)
        {
            if (mapped.Length > IdnaLabel.MaximumLabelLength)
            {
                return false;
            }

            asciiLabelLength = mapped.Length;
            if (mapped.StartsWith(IdnaLabel.AcePrefix, StringComparison.Ordinal))
            {
                return IsLetterDigitHyphenText(mapped) && IdnaLabel.TryDecodeALabel(mapped, out uLabel);
            }

            // An all-ASCII label that is not an A-label must be an NR-LDH label (RFC 5890 section 2.3.1):
            // letters, digits and hyphens, no hyphen first or last, and not "--" in the third and fourth positions.
            if (!IsLetterDigitHyphenText(mapped)
                || mapped[0] == '-'
                || mapped[^1] == '-'
                || (mapped.Length >= 4 && mapped[2] == '-' && mapped[3] == '-'))
            {
                return false;
            }

            foreach (char character in mapped)
            {
                uLabel.Add(character);
            }

            return true;
        }

        foreach (Rune rune in mapped.EnumerateRunes())
        {
            uLabel.Add(rune.Value);
        }

        if (!IdnaLabel.IsValidULabel(uLabel))
        {
            return false;
        }

        // RFC 5890 section 2.3.2.1: the A-label form of a U-label is at most 63 octets.
        if (!Punycode.TryEncode(uLabel, out string encoded))
        {
            return false;
        }

        asciiLabelLength = IdnaLabel.AcePrefix.Length + encoded.Length;
        return asciiLabelLength <= IdnaLabel.MaximumLabelLength;
    }

    /// <summary>Whether every character is a lowercase ASCII letter, a digit or a hyphen.</summary>
    private static bool IsLetterDigitHyphenText(string text)
    {
        foreach (char character in text)
        {
            bool allowed = (character >= 'a' && character <= 'z')
                || (character >= '0' && character <= '9')
                || character == '-';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }
}
