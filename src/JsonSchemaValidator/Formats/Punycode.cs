using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// The Punycode encoding of RFC 3492, with the parameter values of RFC 3492 section 5.
/// Both directions report failure through their return value and never throw.
/// </summary>
internal static class Punycode
{
    private const int Base = 36;
    private const int ThresholdMinimum = 1;
    private const int ThresholdMaximum = 26;
    private const int Skew = 38;
    private const int Damp = 700;
    private const int InitialBias = 72;
    private const int InitialCodePoint = 0x80;
    private const char Delimiter = '-';
    private const int HighestCodePoint = 0x10FFFF;

    /// <summary>
    /// Decodes a Punycode string, as RFC 3492 section 6.2 describes.
    /// The input is the part of an A-label after "xn--". Digits are case-insensitive.
    /// Fails on a character that is not a basic code point, a bad digit, a truncated number,
    /// an overflow, or a result that is a surrogate or beyond U+10FFFF.
    /// </summary>
    public static bool TryDecode(string input, out List<int> output)
    {
        output = new List<int>(input.Length);
        int lastDelimiter = input.LastIndexOf(Delimiter);
        int basicCount = lastDelimiter < 0 ? 0 : lastDelimiter;
        for (int index = 0; index < basicCount; index++)
        {
            char character = input[index];
            if (character >= InitialCodePoint)
            {
                return false;
            }

            output.Add(character);
        }

        int codePoint = InitialCodePoint;
        int position = 0;
        int bias = InitialBias;
        int inputIndex = basicCount > 0 ? basicCount + 1 : 0;
        while (inputIndex < input.Length)
        {
            int oldPosition = position;
            int weight = 1;
            for (int threshold = Base; ; threshold += Base)
            {
                if (inputIndex >= input.Length)
                {
                    return false;
                }

                int digit = DigitValue(input[inputIndex]);
                inputIndex++;
                if (digit < 0)
                {
                    return false;
                }

                if (digit > (int.MaxValue - position) / weight)
                {
                    return false;
                }

                position += digit * weight;
                int limit = Threshold(threshold, bias);
                if (digit < limit)
                {
                    break;
                }

                if (weight > int.MaxValue / (Base - limit))
                {
                    return false;
                }

                weight *= Base - limit;
            }

            int lengthAfterInsert = output.Count + 1;
            bias = Adapt(position - oldPosition, lengthAfterInsert, oldPosition == 0);
            if (position / lengthAfterInsert > int.MaxValue - codePoint)
            {
                return false;
            }

            codePoint += position / lengthAfterInsert;
            position %= lengthAfterInsert;
            if (codePoint > HighestCodePoint || (codePoint >= 0xD800 && codePoint <= 0xDFFF))
            {
                return false;
            }

            output.Insert(position, codePoint);
            position++;
        }

        return true;
    }

    /// <summary>
    /// Encodes code points as a Punycode string, as RFC 3492 section 6.3 describes. Digits are written in lowercase.
    /// Fails on an overflow or on a code point that is negative, a surrogate, or beyond U+10FFFF.
    /// </summary>
    public static bool TryEncode(IReadOnlyList<int> input, out string output)
    {
        output = string.Empty;
        StringBuilder builder = new(input.Count * 2);
        foreach (int value in input)
        {
            if (value < 0 || value > HighestCodePoint || (value >= 0xD800 && value <= 0xDFFF))
            {
                return false;
            }

            if (value < InitialCodePoint)
            {
                builder.Append((char)value);
            }
        }

        int basicCount = builder.Length;
        int handledCount = basicCount;
        if (basicCount > 0)
        {
            builder.Append(Delimiter);
        }

        int codePoint = InitialCodePoint;
        int delta = 0;
        int bias = InitialBias;
        while (handledCount < input.Count)
        {
            int smallest = int.MaxValue;
            foreach (int value in input)
            {
                if (value >= codePoint && value < smallest)
                {
                    smallest = value;
                }
            }

            if (smallest - codePoint > (int.MaxValue - delta) / (handledCount + 1))
            {
                return false;
            }

            delta += (smallest - codePoint) * (handledCount + 1);
            codePoint = smallest;
            foreach (int value in input)
            {
                if (value < codePoint)
                {
                    if (delta == int.MaxValue)
                    {
                        return false;
                    }

                    delta++;
                }

                if (value == codePoint)
                {
                    int remainder = delta;
                    for (int threshold = Base; ; threshold += Base)
                    {
                        int limit = Threshold(threshold, bias);
                        if (remainder < limit)
                        {
                            break;
                        }

                        builder.Append(DigitCharacter(limit + ((remainder - limit) % (Base - limit))));
                        remainder = (remainder - limit) / (Base - limit);
                    }

                    builder.Append(DigitCharacter(remainder));
                    bias = Adapt(delta, handledCount + 1, handledCount == basicCount);
                    delta = 0;
                    handledCount++;
                }
            }

            if (delta == int.MaxValue)
            {
                return false;
            }

            delta++;
            codePoint++;
        }

        output = builder.ToString();
        return true;
    }

    /// <summary>The threshold t of RFC 3492 section 6.2, clamped to the range tmin to tmax.</summary>
    private static int Threshold(int threshold, int bias)
    {
        if (threshold <= bias)
        {
            return ThresholdMinimum;
        }

        if (threshold >= bias + ThresholdMaximum)
        {
            return ThresholdMaximum;
        }

        return threshold - bias;
    }

    /// <summary>The bias adaptation function of RFC 3492 section 6.1.</summary>
    private static int Adapt(int delta, int pointCount, bool firstTime)
    {
        delta = firstTime ? delta / Damp : delta / 2;
        delta += delta / pointCount;
        int threshold = 0;
        while (delta > ((Base - ThresholdMinimum) * ThresholdMaximum) / 2)
        {
            delta /= Base - ThresholdMinimum;
            threshold += Base;
        }

        return threshold + (((Base - ThresholdMinimum + 1) * delta) / (delta + Skew));
    }

    /// <summary>The digit value of a basic code point, as RFC 3492 section 5 assigns them, or -1.</summary>
    private static int DigitValue(char character)
    {
        if (character >= 'a' && character <= 'z')
        {
            return character - 'a';
        }

        if (character >= 'A' && character <= 'Z')
        {
            return character - 'A';
        }

        if (character >= '0' && character <= '9')
        {
            return character - '0' + 26;
        }

        return -1;
    }

    /// <summary>The lowercase basic code point for a digit value from 0 to 35.</summary>
    private static char DigitCharacter(int digit)
    {
        return digit < 26 ? (char)('a' + digit) : (char)('0' + digit - 26);
    }
}
