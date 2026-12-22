using System.Globalization;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// Checks on single labels shared by the hostname and idn-hostname formats:
/// the U-label rules of RFC 5891 section 4.2.3 and the A-label rules of RFC 5890 section 2.3.2.1 and RFC 5891 section 5.3.
/// </summary>
internal static class IdnaLabel
{
    /// <summary>The ACE prefix of RFC 5890 section 2.3.2.5, in lowercase.</summary>
    public const string AcePrefix = "xn--";

    /// <summary>The longest label in octets, RFC 1034 section 3.1 and RFC 5890 section 2.3.2.1.</summary>
    public const int MaximumLabelLength = 63;

    /// <summary>
    /// Whether a label of ASCII letters, digits and hyphens, already in lowercase, that starts with "xn--" is an A-label.
    /// The part after the prefix must decode as Punycode (RFC 3492), the result must hold at least one non-ASCII code point
    /// and be a valid U-label, and encoding the result again must give back the same text (RFC 5891 section 5.3).
    /// The caller checks the length of the label.
    /// </summary>
    public static bool TryDecodeALabel(string lowercaseLabel, out List<int> uLabel)
    {
        uLabel = [];
        string encoded = lowercaseLabel.Substring(AcePrefix.Length);
        if (encoded.Length == 0)
        {
            return false;
        }

        if (!Punycode.TryDecode(encoded, out List<int> decoded))
        {
            return false;
        }

        bool hasNonAscii = false;
        foreach (int codePoint in decoded)
        {
            if (codePoint >= 0x80)
            {
                hasNonAscii = true;
                break;
            }
        }

        if (!hasNonAscii)
        {
            return false;
        }

        if (!IsValidULabel(decoded))
        {
            return false;
        }

        if (!Punycode.TryEncode(decoded, out string reencoded) || !string.Equals(reencoded, encoded, StringComparison.Ordinal))
        {
            return false;
        }

        uLabel = decoded;
        return true;
    }

    /// <summary>
    /// Whether code points form a valid U-label by RFC 5891 section 4.2.3 and 5.4, apart from the Bidi rule,
    /// which covers the whole domain name and is checked by <see cref="BidiRule"/>.
    /// Checks every code point against RFC 5892, the hyphen rules of section 4.2.3.1, the leading combining mark rule
    /// of section 4.2.3.2, the contextual rules of section 4.2.3.3, and that the label is in Normalization Form C (section 5.4).
    /// </summary>
    public static bool IsValidULabel(IReadOnlyList<int> codePoints)
    {
        if (codePoints.Count == 0)
        {
            return false;
        }

        // RFC 5891 section 4.2.3.1: no hyphen at the start or end, and not "--" in the third and fourth positions.
        if (codePoints[0] == '-' || codePoints[^1] == '-')
        {
            return false;
        }

        if (codePoints.Count >= 4 && codePoints[2] == '-' && codePoints[3] == '-')
        {
            return false;
        }

        // RFC 5891 section 4.2.2 and RFC 5892: every code point is PVALID, or CONTEXTJ or CONTEXTO with its rule satisfied.
        for (int position = 0; position < codePoints.Count; position++)
        {
            IdnaPropertyValue value = IdnaDerivedProperty.GetValue(codePoints[position]);
            switch (value)
            {
                case IdnaPropertyValue.Pvalid:
                    break;
                case IdnaPropertyValue.ContextJ:
                case IdnaPropertyValue.ContextO:
                    if (!IdnaContextualRules.IsSatisfied(codePoints, position))
                    {
                        return false;
                    }

                    break;
                default:
                    return false;
            }
        }

        // RFC 5891 section 4.2.3.2: the label does not begin with a combining mark (general category M).
        UnicodeCategory firstCategory = CharUnicodeInfo.GetUnicodeCategory(codePoints[0]);
        if (firstCategory == UnicodeCategory.NonSpacingMark
            || firstCategory == UnicodeCategory.SpacingCombiningMark
            || firstCategory == UnicodeCategory.EnclosingMark)
        {
            return false;
        }

        // RFC 5891 section 5.4: a U-label is in Normalization Form C. Every code point is assigned at this point.
        string text = ToText(codePoints);
        return text.IsNormalized(NormalizationForm.FormC);
    }

    /// <summary>Writes code points as a string. The caller guarantees none is a surrogate or beyond U+10FFFF.</summary>
    public static string ToText(IReadOnlyList<int> codePoints)
    {
        StringBuilder builder = new(codePoints.Count + 4);
        foreach (int codePoint in codePoints)
        {
            builder.Append(new Rune(codePoint).ToString());
        }

        return builder.ToString();
    }
}
