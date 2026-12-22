using System.Globalization;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>The values of the IDNA2008 derived property, RFC 5892 section 2.</summary>
internal enum IdnaPropertyValue
{
    /// <summary>PVALID: allowed in a U-label without a contextual rule.</summary>
    Pvalid,

    /// <summary>CONTEXTJ: a join control, allowed only where its rule in RFC 5892 Appendix A holds.</summary>
    ContextJ,

    /// <summary>CONTEXTO: allowed only where its rule in RFC 5892 Appendix A holds.</summary>
    ContextO,

    /// <summary>DISALLOWED: never allowed in a U-label.</summary>
    Disallowed,

    /// <summary>UNASSIGNED: not assigned in Unicode 16.0.0; not allowed in a U-label.</summary>
    Unassigned,
}

/// <summary>
/// The IDNA2008 derived property of RFC 5892 section 2 and 3. The PVALID, CONTEXTJ and CONTEXTO sets are generated
/// tables in <see cref="UnicodeDataTables"/>, computed with the algorithm of RFC 5892 section 3 from the Unicode 16.0.0
/// data files. Computing the property at run time would depend on the case mapping and normalization data of the
/// operating system, which on Windows can be older than the Unicode version .NET ships.
/// </summary>
internal static class IdnaDerivedProperty
{
    /// <summary>The derived property value of one code point, by RFC 5892 section 3.</summary>
    public static IdnaPropertyValue GetValue(int codePoint)
    {
        if (CodePointRanges.Contains(UnicodeDataTables.IdnaPvalid, codePoint))
        {
            return IdnaPropertyValue.Pvalid;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.IdnaContextJ, codePoint))
        {
            return IdnaPropertyValue.ContextJ;
        }

        if (CodePointRanges.Contains(UnicodeDataTables.IdnaContextO, codePoint))
        {
            return IdnaPropertyValue.ContextO;
        }

        // RFC 5892 section 2.10, Unassigned (J): general category Cn and not a noncharacter.
        if (CharUnicodeInfo.GetUnicodeCategory(codePoint) == UnicodeCategory.OtherNotAssigned && !IsNoncharacter(codePoint))
        {
            return IdnaPropertyValue.Unassigned;
        }

        return IdnaPropertyValue.Disallowed;
    }

    /// <summary>
    /// A simple case folding of one code point, for the mapping step of idn-hostname.
    /// .NET has no case folding, so this folds as lowercase of uppercase, with the invariant culture.
    /// Cherokee is the one script that CaseFolding.txt folds to uppercase, so it keeps the uppercase form.
    /// Full foldings that add a code point (for example U+0130 and the Greek letters with ypogegrammeni) are reached
    /// by folding the canonical decomposition one code point at a time; callers decompose first.
    /// </summary>
    public static Rune FoldCase(Rune rune)
    {
        Rune upper = Rune.ToUpperInvariant(rune);
        if (upper.Value >= 0x13A0 && upper.Value <= 0x13F5)
        {
            return upper;
        }

        return Rune.ToLowerInvariant(upper);
    }

    /// <summary>Noncharacter_Code_Point from Unicode PropList.txt: U+FDD0 to U+FDEF and the last two code points of every plane.</summary>
    private static bool IsNoncharacter(int codePoint)
    {
        return (codePoint >= 0xFDD0 && codePoint <= 0xFDEF) || (codePoint & 0xFFFE) == 0xFFFE;
    }
}
