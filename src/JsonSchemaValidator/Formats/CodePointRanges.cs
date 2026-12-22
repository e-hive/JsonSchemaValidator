namespace JsonSchemaValidator;

/// <summary>
/// Lookup in a table of code point ranges. A table is a flat list of pairs: first code point, last code point.
/// The pairs are sorted, do not overlap, and both ends are inclusive.
/// </summary>
internal static class CodePointRanges
{
    /// <summary>Whether a code point falls in one of the ranges of a table, by binary search.</summary>
    public static bool Contains(ReadOnlySpan<int> rangeBounds, int codePoint)
    {
        int low = 0;
        int high = (rangeBounds.Length / 2) - 1;
        while (low <= high)
        {
            int middle = low + ((high - low) / 2);
            int first = rangeBounds[middle * 2];
            int last = rangeBounds[(middle * 2) + 1];
            if (codePoint < first)
            {
                high = middle - 1;
            }
            else if (codePoint > last)
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }
}
