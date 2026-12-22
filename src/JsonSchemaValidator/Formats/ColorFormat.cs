namespace JsonSchemaValidator;

/// <summary>
/// Checks the <c>color</c> format of section 5.23 of the draft-03 standard: "This is a CSS color (like "#FF0000" or "red"), based on
/// CSS 2.1 [W3C.CR-CSS21-20070719]." A value is one <c>&lt;color&gt;</c> of section 4.3.6 of that CSS 2.1 Candidate Recommendation:
/// a color keyword, a system color of section 18.2, or an RGB value in hexadecimal or functional notation.
/// </summary>
internal static class ColorFormat
{
    // CSS 2.1 section 4.3.6: "The list of color keywords is: aqua, black, blue, fuchsia, gray, green, lime, maroon, navy, olive,
    // orange, purple, red, silver, teal, white, and yellow." Section 18.2 adds the system colors. Section 4.1.3: "All CSS style
    // sheets are case-insensitive, except for parts that are not under the control of CSS."
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "aqua", "black", "blue", "fuchsia", "gray", "green", "lime", "maroon", "navy", "olive",
        "orange", "purple", "red", "silver", "teal", "white", "yellow",
        "ActiveBorder", "ActiveCaption", "AppWorkspace", "Background", "ButtonFace", "ButtonHighlight", "ButtonShadow", "ButtonText",
        "CaptionText", "GrayText", "Highlight", "HighlightText", "InactiveBorder", "InactiveCaption", "InactiveCaptionText",
        "InfoBackground", "InfoText", "Menu", "MenuText", "Scrollbar", "ThreeDDarkShadow", "ThreeDFace", "ThreeDHighlight",
        "ThreeDLightShadow", "ThreeDShadow", "Window", "WindowFrame", "WindowText",
    };

    /// <summary>Says whether <paramref name="text"/> is a CSS 2.1 color.</summary>
    public static bool IsValid(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Keywords.Contains(text))
        {
            return true;
        }

        // Section 4.3.6: "a '#' immediately followed by either three or six hexadecimal characters."
        if (text.StartsWith('#'))
        {
            return text.Length is 4 or 7 && text.AsSpan(1).ContainsAnyExcept(HexadecimalDigits) is false;
        }

        return IsFunctionalRgb(text);
    }

    private static readonly System.Buffers.SearchValues<char> HexadecimalDigits =
        System.Buffers.SearchValues.Create("0123456789ABCDEFabcdef");

    // Section 4.3.6: "'rgb(' followed by a comma-separated list of three numerical values (either three integer values or three
    // percentage values) followed by ')'." "Whitespace characters are allowed around the numerical values." A value out of range is
    // clipped, not refused, as the examples rgb(300,0,0) and rgb(255,-10,0) show.
    private static bool IsFunctionalRgb(string text)
    {
        if (!text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')'))
        {
            return false;
        }

        string[] values = text[4..^1].Split(',');
        if (values.Length != 3)
        {
            return false;
        }

        bool? percentages = null;
        foreach (string value in values)
        {
            ReadOnlySpan<char> trimmed = value.AsSpan().Trim(" \t\r\n\f");
            bool isPercentage = trimmed.EndsWith("%");
            if (percentages is bool expected && expected != isPercentage)
            {
                return false;
            }

            percentages = isPercentage;
            if (isPercentage ? !IsNumber(trimmed[..^1]) : !IsInteger(trimmed))
            {
                return false;
            }
        }

        return true;
    }

    // Section 4.3.1: "An <integer> consists of one or more digits "0" to "9"." "Both integers and real numbers may be preceded by a
    // "-" or "+" to indicate the sign."
    private static bool IsInteger(ReadOnlySpan<char> text)
    {
        ReadOnlySpan<char> digits = WithoutSign(text);
        return digits.Length > 0 && !digits.ContainsAnyExceptInRange('0', '9');
    }

    // Section 4.3.1: "A <number> can either be an <integer>, or it can be zero or more digits followed by a dot (.) followed by one or
    // more digits." Section 4.3.3: a percentage is "a <number> immediately followed by '%'."
    private static bool IsNumber(ReadOnlySpan<char> text)
    {
        ReadOnlySpan<char> number = WithoutSign(text);
        int dot = number.IndexOf('.');
        if (dot < 0)
        {
            return number.Length > 0 && !number.ContainsAnyExceptInRange('0', '9');
        }

        ReadOnlySpan<char> before = number[..dot];
        ReadOnlySpan<char> after = number[(dot + 1)..];
        return after.Length > 0 && !before.ContainsAnyExceptInRange('0', '9') && !after.ContainsAnyExceptInRange('0', '9');
    }

    private static ReadOnlySpan<char> WithoutSign(ReadOnlySpan<char> text)
    {
        return text.Length > 0 && text[0] is '-' or '+' ? text[1..] : text;
    }
}
