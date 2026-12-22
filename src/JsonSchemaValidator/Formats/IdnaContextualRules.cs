namespace JsonSchemaValidator;

/// <summary>
/// The contextual rules of RFC 5892 Appendix A, for code points whose derived property is CONTEXTJ or CONTEXTO.
/// The Unicode properties the rules need and .NET does not expose come from the generated <see cref="UnicodeDataTables"/>.
/// </summary>
internal static class IdnaContextualRules
{
    private const int ZeroWidthNonJoiner = 0x200C;
    private const int ZeroWidthJoiner = 0x200D;

    /// <summary>
    /// Whether the rule for the code point at a position in a label holds.
    /// Returns false for a code point that has no rule, so a caller only asks about CONTEXTJ and CONTEXTO code points.
    /// </summary>
    public static bool IsSatisfied(IReadOnlyList<int> label, int position)
    {
        int codePoint = label[position];
        switch (codePoint)
        {
            case ZeroWidthNonJoiner:
                return IsZeroWidthNonJoinerAllowed(label, position);
            case ZeroWidthJoiner:
                return IsZeroWidthJoinerAllowed(label, position);
            case 0x00B7:
                return IsMiddleDotAllowed(label, position);
            case 0x0375:
                return IsGreekLowerNumeralSignAllowed(label, position);
            case 0x05F3:
            case 0x05F4:
                return IsHebrewPunctuationAllowed(label, position);
            case 0x30FB:
                return IsKatakanaMiddleDotAllowed(label);
        }

        if (codePoint >= 0x0660 && codePoint <= 0x0669)
        {
            return !ContainsInRange(label, 0x06F0, 0x06F9);
        }

        if (codePoint >= 0x06F0 && codePoint <= 0x06F9)
        {
            return !ContainsInRange(label, 0x0660, 0x0669);
        }

        return false;
    }

    /// <summary>
    /// RFC 5892 Appendix A.1, ZERO WIDTH NON-JOINER. True after a virama. Otherwise true when the label matches
    /// (Joining_Type:{L,D})(Joining_Type:T)*\u200C(Joining_Type:T)*(Joining_Type:{R,D}) around this position.
    /// </summary>
    private static bool IsZeroWidthNonJoinerAllowed(IReadOnlyList<int> label, int position)
    {
        if (position > 0 && IsVirama(label[position - 1]))
        {
            return true;
        }

        int before = position - 1;
        while (before >= 0 && GetJoiningType(label[before]) == JoiningType.Transparent)
        {
            before--;
        }

        if (before < 0)
        {
            return false;
        }

        JoiningType typeBefore = GetJoiningType(label[before]);
        if (typeBefore != JoiningType.LeftJoining && typeBefore != JoiningType.DualJoining)
        {
            return false;
        }

        int after = position + 1;
        while (after < label.Count && GetJoiningType(label[after]) == JoiningType.Transparent)
        {
            after++;
        }

        if (after >= label.Count)
        {
            return false;
        }

        JoiningType typeAfter = GetJoiningType(label[after]);
        return typeAfter == JoiningType.RightJoining || typeAfter == JoiningType.DualJoining;
    }

    /// <summary>RFC 5892 Appendix A.2, ZERO WIDTH JOINER. True only after a virama.</summary>
    private static bool IsZeroWidthJoinerAllowed(IReadOnlyList<int> label, int position)
    {
        return position > 0 && IsVirama(label[position - 1]);
    }

    /// <summary>RFC 5892 Appendix A.3, MIDDLE DOT. True only between two U+006C LATIN SMALL LETTER L.</summary>
    private static bool IsMiddleDotAllowed(IReadOnlyList<int> label, int position)
    {
        return position > 0
            && position < label.Count - 1
            && label[position - 1] == 0x006C
            && label[position + 1] == 0x006C;
    }

    /// <summary>RFC 5892 Appendix A.4, GREEK LOWER NUMERAL SIGN (KERAIA). True only before a Greek code point.</summary>
    private static bool IsGreekLowerNumeralSignAllowed(IReadOnlyList<int> label, int position)
    {
        return position < label.Count - 1 && CodePointRanges.Contains(UnicodeDataTables.GreekScript, label[position + 1]);
    }

    /// <summary>
    /// RFC 5892 Appendix A.5 and A.6, HEBREW PUNCTUATION GERESH and GERSHAYIM. True only after a Hebrew code point.
    /// </summary>
    private static bool IsHebrewPunctuationAllowed(IReadOnlyList<int> label, int position)
    {
        return position > 0 && CodePointRanges.Contains(UnicodeDataTables.HebrewScript, label[position - 1]);
    }

    /// <summary>
    /// RFC 5892 Appendix A.7, KATAKANA MIDDLE DOT. True when the label holds at least one Hiragana, Katakana or Han code point.
    /// </summary>
    private static bool IsKatakanaMiddleDotAllowed(IReadOnlyList<int> label)
    {
        foreach (int codePoint in label)
        {
            if (CodePointRanges.Contains(UnicodeDataTables.HiraganaScript, codePoint)
                || CodePointRanges.Contains(UnicodeDataTables.KatakanaScript, codePoint)
                || CodePointRanges.Contains(UnicodeDataTables.HanScript, codePoint))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsInRange(IReadOnlyList<int> label, int first, int last)
    {
        foreach (int codePoint in label)
        {
            if (codePoint >= first && codePoint <= last)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether Canonical_Combining_Class of a code point is Virama (9), from Unicode 16.0.0.</summary>
    internal static bool IsVirama(int codePoint)
    {
        return CodePointRanges.Contains(UnicodeDataTables.Virama, codePoint);
    }

    /// <summary>The Joining_Type values that RFC 5892 Appendix A.1 tests.</summary>
    internal enum JoiningType
    {
        NonJoining,
        DualJoining,
        RightJoining,
        LeftJoining,
        Transparent,
        JoinCausing,
    }

    /// <summary>Joining_Type, from the generated tables of Unicode 16.0.0 DerivedJoiningType.txt. Unlisted code points are U.</summary>
    internal static JoiningType GetJoiningType(int codePoint)
    {
        if (CodePointRanges.Contains(UnicodeDataTables.JoiningTypeTransparent, codePoint))
        {
            return JoiningType.Transparent;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.JoiningTypeDual, codePoint))
        {
            return JoiningType.DualJoining;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.JoiningTypeRight, codePoint))
        {
            return JoiningType.RightJoining;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.JoiningTypeLeft, codePoint))
        {
            return JoiningType.LeftJoining;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.JoiningTypeCausing, codePoint))
        {
            return JoiningType.JoinCausing;
        }

        return JoiningType.NonJoining;
    }
}
