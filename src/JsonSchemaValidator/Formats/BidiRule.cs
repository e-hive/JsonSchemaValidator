namespace JsonSchemaValidator;

/// <summary>
/// The Bidi rule of RFC 5893 section 2, applied to every label of a Bidi domain name (RFC 5893 section 1.4).
/// .NET does not expose the Unicode Bidi_Class property, so the class comes from the generated <see cref="UnicodeDataTables"/>.
/// </summary>
internal static class BidiRule
{
    /// <summary>The Bidi_Class values that RFC 5893 section 2 names, and one value for all the others.</summary>
    internal enum BidiClass
    {
        LeftToRight,
        RightToLeft,
        ArabicLetter,
        EuropeanNumber,
        EuropeanSeparator,
        EuropeanTerminator,
        ArabicNumber,
        CommonSeparator,
        NonspacingMark,
        BoundaryNeutral,
        OtherNeutral,
        Other,
    }

    /// <summary>
    /// Whether a domain name satisfies RFC 5893. A domain name is a Bidi domain name when at least one label holds
    /// a code point of class R, AL or AN (RFC 5893 section 1.4). Then every label must satisfy the Bidi rule.
    /// Any other domain name passes.
    /// </summary>
    public static bool IsSatisfied(IReadOnlyList<IReadOnlyList<int>> labels)
    {
        bool isBidiDomainName = false;
        foreach (IReadOnlyList<int> label in labels)
        {
            foreach (int codePoint in label)
            {
                BidiClass bidiClass = GetBidiClass(codePoint);
                if (bidiClass == BidiClass.RightToLeft
                    || bidiClass == BidiClass.ArabicLetter
                    || bidiClass == BidiClass.ArabicNumber)
                {
                    isBidiDomainName = true;
                }
            }
        }

        if (!isBidiDomainName)
        {
            return true;
        }

        foreach (IReadOnlyList<int> label in labels)
        {
            if (!IsLabelSatisfied(label))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The six conditions of RFC 5893 section 2 for one label.</summary>
    private static bool IsLabelSatisfied(IReadOnlyList<int> label)
    {
        if (label.Count == 0)
        {
            return false;
        }

        // Condition 1: the first character has class L, R or AL.
        BidiClass first = GetBidiClass(label[0]);
        bool isRightToLeft;
        if (first == BidiClass.RightToLeft || first == BidiClass.ArabicLetter)
        {
            isRightToLeft = true;
        }
        else if (first == BidiClass.LeftToRight)
        {
            isRightToLeft = false;
        }
        else
        {
            return false;
        }

        bool hasEuropeanNumber = false;
        bool hasArabicNumber = false;
        foreach (int codePoint in label)
        {
            BidiClass bidiClass = GetBidiClass(codePoint);
            bool allowed = bidiClass switch
            {
                // Condition 2 lists the classes allowed in a right-to-left label; condition 5 those in a left-to-right label.
                BidiClass.RightToLeft or BidiClass.ArabicLetter or BidiClass.ArabicNumber => isRightToLeft,
                BidiClass.LeftToRight => !isRightToLeft,
                BidiClass.EuropeanNumber or BidiClass.EuropeanSeparator or BidiClass.CommonSeparator
                    or BidiClass.EuropeanTerminator or BidiClass.OtherNeutral or BidiClass.BoundaryNeutral
                    or BidiClass.NonspacingMark => true,
                _ => false,
            };
            if (!allowed)
            {
                return false;
            }

            hasEuropeanNumber |= bidiClass == BidiClass.EuropeanNumber;
            hasArabicNumber |= bidiClass == BidiClass.ArabicNumber;
        }

        // Condition 4: a right-to-left label does not hold both EN and AN.
        if (isRightToLeft && hasEuropeanNumber && hasArabicNumber)
        {
            return false;
        }

        // Conditions 3 and 6: the last character that is not NSM has an allowed class.
        int last = label.Count - 1;
        while (last >= 0 && GetBidiClass(label[last]) == BidiClass.NonspacingMark)
        {
            last--;
        }

        if (last < 0)
        {
            return false;
        }

        BidiClass end = GetBidiClass(label[last]);
        if (isRightToLeft)
        {
            return end == BidiClass.RightToLeft
                || end == BidiClass.ArabicLetter
                || end == BidiClass.EuropeanNumber
                || end == BidiClass.ArabicNumber;
        }

        return end == BidiClass.LeftToRight || end == BidiClass.EuropeanNumber;
    }

    /// <summary>
    /// The Bidi_Class of a code point, from the generated tables of Unicode 16.0.0 DerivedBidiClass.txt.
    /// Code points in none of the tables have class L.
    /// </summary>
    internal static BidiClass GetBidiClass(int codePoint)
    {
        if (CodePointRanges.Contains(UnicodeDataTables.BidiNonspacingMark, codePoint))
        {
            return BidiClass.NonspacingMark;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiRightToLeft, codePoint))
        {
            return BidiClass.RightToLeft;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiArabicLetter, codePoint))
        {
            return BidiClass.ArabicLetter;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiEuropeanNumber, codePoint))
        {
            return BidiClass.EuropeanNumber;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiArabicNumber, codePoint))
        {
            return BidiClass.ArabicNumber;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiEuropeanSeparator, codePoint))
        {
            return BidiClass.EuropeanSeparator;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiEuropeanTerminator, codePoint))
        {
            return BidiClass.EuropeanTerminator;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiCommonSeparator, codePoint))
        {
            return BidiClass.CommonSeparator;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiBoundaryNeutral, codePoint))
        {
            return BidiClass.BoundaryNeutral;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiOtherNeutral, codePoint))
        {
            return BidiClass.OtherNeutral;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.BidiOther, codePoint))
        {
            return BidiClass.Other;
        }

        return BidiClass.LeftToRight;
    }
}
