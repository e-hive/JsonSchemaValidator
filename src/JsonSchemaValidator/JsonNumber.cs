using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// A JSON number, held exactly. The value is mantissa times ten to the power of exponent.
/// A JSON number has no size limit and a .NET double does, so no double is used anywhere.
/// The mantissa never ends in a zero digit, so two equal numbers always have the same mantissa and exponent.
/// Zero is mantissa 0 with exponent 0.
/// </summary>
internal readonly struct JsonNumber : IEquatable<JsonNumber>, IComparable<JsonNumber>
{
    private readonly BigInteger mantissa;
    private readonly BigInteger exponent;

    // The count of decimal digits in the mantissa, without its sign. 1 for zero.
    private readonly int digitCount;

    private JsonNumber(BigInteger mantissa, BigInteger exponent, int digitCount)
    {
        this.mantissa = mantissa;
        this.exponent = exponent;
        this.digitCount = digitCount;
    }

    public bool IsZero => mantissa.IsZero;

    public bool IsNegative => mantissa.Sign < 0;

    /// <summary>True when the number has no fraction. 1.0 and 1e2 are integers.</summary>
    public bool IsInteger => mantissa.IsZero || exponent.Sign >= 0;

    /// <summary>
    /// True when the text of a JSON element of kind Number has no fraction and no exponent part, so that 1.0 and 1e2 are not.
    /// Section 3.5 of the draft-04 Core standard: "integer  A JSON number without a fraction or exponent part."
    /// </summary>
    public static bool IsWrittenWithoutFractionOrExponent(JsonElement element)
    {
        return JsonMarshal.GetRawUtf8Value(element).IndexOfAny((byte)'.', (byte)'e', (byte)'E') < 0;
    }

    /// <summary>Reads a JSON element of kind Number.</summary>
    public static JsonNumber From(JsonElement element)
    {
        return Parse(JsonMarshal.GetRawUtf8Value(element));
    }

    /// <summary>Reads the text of a JSON number. The text must follow the JSON grammar, as the text of a parsed number does.</summary>
    public static JsonNumber Parse(ReadOnlySpan<byte> text)
    {
        int position = 0;
        bool negative = false;
        if (text[0] == (byte)'-')
        {
            negative = true;
            position = 1;
        }

        int integerStart = position;
        while (position < text.Length && IsDigit(text[position]))
        {
            position++;
        }

        ReadOnlySpan<byte> integerDigits = text[integerStart..position];
        ReadOnlySpan<byte> fractionDigits = default;
        if (position < text.Length && text[position] == (byte)'.')
        {
            position++;
            int fractionStart = position;
            while (position < text.Length && IsDigit(text[position]))
            {
                position++;
            }

            fractionDigits = text[fractionStart..position];
        }

        BigInteger writtenExponent = BigInteger.Zero;
        if (position < text.Length && (text[position] == (byte)'e' || text[position] == (byte)'E'))
        {
            position++;
            bool negativeExponent = false;
            if (text[position] == (byte)'+' || text[position] == (byte)'-')
            {
                negativeExponent = text[position] == (byte)'-';
                position++;
            }

            writtenExponent = ParseDigits(text[position..]);
            if (negativeExponent)
            {
                writtenExponent = -writtenExponent;
            }
        }

        // All the digits, with the decimal point taken out.
        int totalLength = integerDigits.Length + fractionDigits.Length;
        Span<byte> digits = totalLength <= 256 ? stackalloc byte[totalLength] : new byte[totalLength];
        integerDigits.CopyTo(digits);
        fractionDigits.CopyTo(digits[integerDigits.Length..]);

        int start = 0;
        while (start < digits.Length && digits[start] == (byte)'0')
        {
            start++;
        }

        int end = digits.Length;
        while (end > start && digits[end - 1] == (byte)'0')
        {
            end--;
        }

        if (start == end)
        {
            return new JsonNumber(BigInteger.Zero, BigInteger.Zero, 1);
        }

        int trailingZeros = digits.Length - end;
        BigInteger value = ParseDigits(digits[start..end]);
        BigInteger power = writtenExponent - fractionDigits.Length + trailingZeros;
        return new JsonNumber(negative ? -value : value, power, end - start);
    }

    /// <summary>
    /// True when this number divided by the divisor is an integer. The divisor must be above zero.
    /// </summary>
    public bool IsMultipleOf(JsonNumber divisor)
    {
        if (mantissa.IsZero)
        {
            return true;
        }

        BigInteger difference = exponent - divisor.exponent;
        if (difference.Sign < 0)
        {
            // The quotient is this mantissa divided by the divisor's mantissa and by a power of ten.
            // This mantissa does not end in a zero digit, so no power of ten above 1 divides it.
            return false;
        }

        BigInteger divisorMantissa = divisor.mantissa;
        if (divisorMantissa.IsOne)
        {
            return true;
        }

        // (mantissa times ten to the difference) modulo the divisor's mantissa, without building the large number.
        BigInteger remainder = BigInteger.Remainder(BigInteger.Abs(mantissa), divisorMantissa)
            * BigInteger.ModPow(10, difference, divisorMantissa);
        return BigInteger.Remainder(remainder, divisorMantissa).IsZero;
    }

    /// <summary>
    /// Reads a count, as the keywords that hold a non-negative integer need.
    /// A count above what a long can hold comes back as the largest long. No JSON text is that long.
    /// </summary>
    public bool TryGetCount(out long count)
    {
        count = 0;
        if (!IsInteger || IsNegative)
        {
            return false;
        }

        if (mantissa.IsZero)
        {
            return true;
        }

        // The largest long has 19 digits. A number with more digits than that is above it.
        if (exponent + digitCount > 19)
        {
            count = long.MaxValue;
            return true;
        }

        BigInteger value = mantissa * BigInteger.Pow(10, (int)exponent);
        count = value > long.MaxValue ? long.MaxValue : (long)value;
        return true;
    }

    public int CompareTo(JsonNumber other)
    {
        int sign = mantissa.Sign;
        int otherSign = other.mantissa.Sign;
        if (sign != otherSign)
        {
            return sign.CompareTo(otherSign);
        }

        if (sign == 0)
        {
            return 0;
        }

        int magnitude = CompareMagnitude(this, other);
        return sign > 0 ? magnitude : -magnitude;
    }

    public bool Equals(JsonNumber other)
    {
        return mantissa.Equals(other.mantissa) && exponent.Equals(other.exponent);
    }

    public override bool Equals(object? obj)
    {
        return obj is JsonNumber other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(mantissa, exponent);
    }

    private static int CompareMagnitude(JsonNumber left, JsonNumber right)
    {
        // The position of the first digit decides, when it differs.
        BigInteger leftTop = left.exponent + left.digitCount;
        BigInteger rightTop = right.exponent + right.digitCount;
        int byTop = leftTop.CompareTo(rightTop);
        if (byTop != 0)
        {
            return byTop;
        }

        // The first digits are at the same position, so the exponents differ by no more than the digit counts do.
        BigInteger leftMantissa = BigInteger.Abs(left.mantissa);
        BigInteger rightMantissa = BigInteger.Abs(right.mantissa);
        int shift = (int)(left.exponent - right.exponent);
        if (shift > 0)
        {
            leftMantissa *= BigInteger.Pow(10, shift);
        }
        else if (shift < 0)
        {
            rightMantissa *= BigInteger.Pow(10, -shift);
        }

        return leftMantissa.CompareTo(rightMantissa);
    }

    private static bool IsDigit(byte value)
    {
        return value >= (byte)'0' && value <= (byte)'9';
    }

    private static BigInteger ParseDigits(ReadOnlySpan<byte> digits)
    {
        if (digits.Length <= 18)
        {
            long small = 0;
            foreach (byte digit in digits)
            {
                small = (small * 10) + (digit - (byte)'0');
            }

            return small;
        }

        char[] characters = new char[digits.Length];
        for (int index = 0; index < digits.Length; index++)
        {
            characters[index] = (char)digits[index];
        }

        return BigInteger.Parse(characters, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
