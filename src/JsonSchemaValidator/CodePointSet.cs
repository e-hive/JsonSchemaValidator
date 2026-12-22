namespace JsonSchemaValidator;

/// <summary>
/// A set of Unicode code points, from U+0000 to U+10FFFF, held as sorted ranges that do not overlap or touch.
/// It is the CharSet of ECMA-262 section 22.2.2: what a class, a class escape or "." matches.
/// Instances never change after they are made.
/// </summary>
internal sealed class CodePointSet
{
    /// <summary>The largest code point.</summary>
    public const int MaximumCodePoint = 0x10FFFF;

    /// <summary>The empty set.</summary>
    public static readonly CodePointSet Empty = new([]);

    /// <summary>Every code point, U+0000 to U+10FFFF. AllCharacters of ECMA-262 section 22.2.2.9.</summary>
    public static readonly CodePointSet All = new([0, MaximumCodePoint]);

    // Pairs of first and last code point, both ends inclusive, sorted, with a gap of at least one code point between ranges.
    private readonly int[] bounds;

    private CodePointSet(int[] bounds)
    {
        this.bounds = bounds;
    }

    /// <summary>The number of ranges.</summary>
    public int RangeCount => bounds.Length / 2;

    /// <summary>True when the set has no code point.</summary>
    public bool IsEmpty => bounds.Length == 0;

    /// <summary>The first code point of a range.</summary>
    public int First(int rangeIndex) => bounds[rangeIndex * 2];

    /// <summary>The last code point of a range.</summary>
    public int Last(int rangeIndex) => bounds[(rangeIndex * 2) + 1];

    /// <summary>
    /// Makes a set from a flat list of pairs of first and last code point. The pairs may be in any order and may overlap.
    /// </summary>
    public static CodePointSet FromRanges(ReadOnlySpan<int> pairs)
    {
        List<(int First, int Last)> ranges = new(pairs.Length / 2);
        for (int index = 0; index + 1 < pairs.Length; index += 2)
        {
            ranges.Add((pairs[index], pairs[index + 1]));
        }

        return FromRangeList(ranges);
    }

    /// <summary>Makes a set that holds one range.</summary>
    public static CodePointSet FromRange(int first, int last)
    {
        return new CodePointSet([first, last]);
    }

    private static CodePointSet FromRangeList(List<(int First, int Last)> ranges)
    {
        ranges.Sort((left, right) => left.First.CompareTo(right.First));
        List<int> merged = new(ranges.Count * 2);
        foreach ((int first, int last) in ranges)
        {
            if (first > last)
            {
                continue;
            }

            if (merged.Count > 0 && first <= merged[^1] + 1)
            {
                merged[^1] = Math.Max(merged[^1], last);
            }
            else
            {
                merged.Add(first);
                merged.Add(last);
            }
        }

        return new CodePointSet(merged.ToArray());
    }

    /// <summary>Whether the set holds the code point, by binary search.</summary>
    public bool Contains(int codePoint)
    {
        return CodePointRanges.Contains(bounds, codePoint);
    }

    /// <summary>The code points in this set or the other.</summary>
    public CodePointSet Union(CodePointSet other)
    {
        if (other.IsEmpty)
        {
            return this;
        }

        if (IsEmpty)
        {
            return other;
        }

        List<(int First, int Last)> ranges = new(RangeCount + other.RangeCount);
        for (int index = 0; index < RangeCount; index++)
        {
            ranges.Add((First(index), Last(index)));
        }

        for (int index = 0; index < other.RangeCount; index++)
        {
            ranges.Add((other.First(index), other.Last(index)));
        }

        return FromRangeList(ranges);
    }

    /// <summary>The code points from U+0000 to U+10FFFF that are not in this set. CharacterComplement of ECMA-262 section 22.2.2.9.</summary>
    public CodePointSet Complement()
    {
        List<int> result = new(bounds.Length + 2);
        int next = 0;
        for (int index = 0; index < RangeCount; index++)
        {
            if (First(index) > next)
            {
                result.Add(next);
                result.Add(First(index) - 1);
            }

            next = Last(index) + 1;
        }

        if (next <= MaximumCodePoint)
        {
            result.Add(next);
            result.Add(MaximumCodePoint);
        }

        return new CodePointSet(result.ToArray());
    }

    /// <summary>The code points of this set from first to last, both inclusive.</summary>
    public CodePointSet Intersect(int first, int last)
    {
        List<int> result = [];
        for (int index = 0; index < RangeCount; index++)
        {
            int start = Math.Max(First(index), first);
            int end = Math.Min(Last(index), last);
            if (start <= end)
            {
                result.Add(start);
                result.Add(end);
            }
        }

        return new CodePointSet(result.ToArray());
    }

    /// <summary>True when the set holds exactly one code point.</summary>
    public bool IsSingleCodePoint => bounds.Length == 2 && bounds[0] == bounds[1];
}
