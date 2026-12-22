namespace JsonSchemaValidator;

/// <summary>
/// The "hostname" format of JSON Schema Validation 2020-12 section 7.3.3: a host name as RFC 1123 section 2.1 defines it,
/// where a label that starts with "xn--" must be an A-label (RFC 5890 section 2.3.2.1).
/// </summary>
internal static class HostnameFormat
{
    /// <summary>The longest host name in text form: 255 octets on the wire (RFC 1034 section 3.1) less the length octets.</summary>
    private const int MaximumNameLength = 253;

    /// <summary>
    /// Whether the text is a valid host name. Labels are separated by "." only, are 1 to 63 ASCII letters, digits
    /// and hyphens, and do not start or end with a hyphen (RFC 1123 section 2.1, RFC 952). A label may start with a digit.
    /// A label that starts with "xn--", in any case, must be an A-label. When an A-label decodes to right-to-left text,
    /// the whole name must satisfy the Bidi rule of RFC 5893.
    /// </summary>
    public static bool IsValid(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaximumNameLength)
        {
            return false;
        }

        List<IReadOnlyList<int>> labelsForBidi = [];
        bool hasALabel = false;
        int labelStart = 0;
        while (labelStart <= text.Length)
        {
            int labelEnd = text.IndexOf('.', labelStart);
            if (labelEnd < 0)
            {
                labelEnd = text.Length;
            }

            string label = text.Substring(labelStart, labelEnd - labelStart);
            if (!IsLetterDigitHyphenLabel(label))
            {
                return false;
            }

            string lowercaseLabel = label.ToLowerInvariant();
            if (lowercaseLabel.StartsWith(IdnaLabel.AcePrefix, StringComparison.Ordinal))
            {
                if (!IdnaLabel.TryDecodeALabel(lowercaseLabel, out List<int> uLabel))
                {
                    return false;
                }

                hasALabel = true;
                labelsForBidi.Add(uLabel);
            }
            else
            {
                labelsForBidi.Add(ToCodePoints(lowercaseLabel));
            }

            labelStart = labelEnd + 1;
        }

        return !hasALabel || BidiRule.IsSatisfied(labelsForBidi);
    }

    /// <summary>
    /// RFC 1123 section 2.1 and RFC 952: 1 to 63 characters from A to Z, a to z, 0 to 9 and "-",
    /// with no hyphen first or last.
    /// </summary>
    private static bool IsLetterDigitHyphenLabel(string label)
    {
        if (label.Length == 0 || label.Length > IdnaLabel.MaximumLabelLength)
        {
            return false;
        }

        if (label[0] == '-' || label[^1] == '-')
        {
            return false;
        }

        foreach (char character in label)
        {
            bool allowed = (character >= 'a' && character <= 'z')
                || (character >= 'A' && character <= 'Z')
                || (character >= '0' && character <= '9')
                || character == '-';
            if (!allowed)
            {
                return false;
            }
        }

        return true;
    }

    private static List<int> ToCodePoints(string asciiLabel)
    {
        List<int> codePoints = new(asciiLabel.Length);
        foreach (char character in asciiLabel)
        {
            codePoints.Add(character);
        }

        return codePoints;
    }
}
