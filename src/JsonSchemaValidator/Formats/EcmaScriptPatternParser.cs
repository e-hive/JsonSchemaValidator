using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// A recursive-descent syntax checker for the ECMA-262 Pattern grammar (ECMA-262 section 22.2.1),
/// read with the UnicodeMode and NamedCaptureGroups parameters set, as the "u" flag sets them.
/// It builds a syntax tree (<see cref="EcmaScriptPattern"/>) that EcmaScriptRegularExpression translates for .NET,
/// and on failure it records the position and the reason.
/// It also applies the early errors of ECMA-262 section 22.2.1.1 and the property tables of section 22.2.2.9.
/// It follows ECMA-262 2025, which adds pattern modifiers "(?ims-ims:...)" and duplicate named groups in different alternatives.
/// </summary>
internal sealed class EcmaScriptPatternParser
{
    /// <summary>
    /// The deepest nesting of groups (of any kind, lookarounds included) the parser follows. A deeper pattern is reported not valid.
    /// This is a fixed limit so the answer does not depend on the thread's stack size.
    /// </summary>
    internal const int MaximumNestingDepth = 1000;

    /// <summary>
    /// The largest code point. ECMA-262 section 22.2.1.1 limits "\u{...}" to this value.
    /// </summary>
    private const int MaximumCodePoint = 0x10FFFF;

    /// <summary>
    /// A cap for decimal backreference numbers, so a long run of digits cannot overflow.
    /// </summary>
    private const int DecimalEscapeCap = 1_000_000_000;

    /// <summary>
    /// The value and alias names of the General_Category property.
    /// ECMA-262 section 22.2.2.9, table "Value aliases and canonical values for General_Category".
    /// </summary>
    private static readonly HashSet<string> GeneralCategoryValues = new(StringComparer.Ordinal)
    {
        "Cased_Letter", "LC",
        "Close_Punctuation", "Pe",
        "Connector_Punctuation", "Pc",
        "Control", "Cc", "cntrl",
        "Currency_Symbol", "Sc",
        "Dash_Punctuation", "Pd",
        "Decimal_Number", "Nd", "digit",
        "Enclosing_Mark", "Me",
        "Final_Punctuation", "Pf",
        "Format", "Cf",
        "Initial_Punctuation", "Pi",
        "Letter", "L",
        "Letter_Number", "Nl",
        "Line_Separator", "Zl",
        "Lowercase_Letter", "Ll",
        "Mark", "M", "Combining_Mark",
        "Math_Symbol", "Sm",
        "Modifier_Letter", "Lm",
        "Modifier_Symbol", "Sk",
        "Nonspacing_Mark", "Mn",
        "Number", "N",
        "Open_Punctuation", "Ps",
        "Other", "C",
        "Other_Letter", "Lo",
        "Other_Number", "No",
        "Other_Punctuation", "Po",
        "Other_Symbol", "So",
        "Paragraph_Separator", "Zp",
        "Private_Use", "Co",
        "Punctuation", "P", "punct",
        "Separator", "Z",
        "Space_Separator", "Zs",
        "Spacing_Mark", "Mc",
        "Surrogate", "Cs",
        "Symbol", "S",
        "Titlecase_Letter", "Lt",
        "Unassigned", "Cn",
        "Uppercase_Letter", "Lu",
    };

    /// <summary>
    /// The names and aliases of the binary Unicode properties.
    /// ECMA-262 section 22.2.2.9, table "Binary Unicode property aliases and their canonical property names".
    /// </summary>
    private static readonly HashSet<string> BinaryPropertyNames = new(StringComparer.Ordinal)
    {
        "ASCII",
        "ASCII_Hex_Digit", "AHex",
        "Alphabetic", "Alpha",
        "Any",
        "Assigned",
        "Bidi_Control", "Bidi_C",
        "Bidi_Mirrored", "Bidi_M",
        "Case_Ignorable", "CI",
        "Cased",
        "Changes_When_Casefolded", "CWCF",
        "Changes_When_Casemapped", "CWCM",
        "Changes_When_Lowercased", "CWL",
        "Changes_When_NFKC_Casefolded", "CWKCF",
        "Changes_When_Titlecased", "CWT",
        "Changes_When_Uppercased", "CWU",
        "Dash",
        "Default_Ignorable_Code_Point", "DI",
        "Deprecated", "Dep",
        "Diacritic", "Dia",
        "Emoji",
        "Emoji_Component", "EComp",
        "Emoji_Modifier", "EMod",
        "Emoji_Modifier_Base", "EBase",
        "Emoji_Presentation", "EPres",
        "Extended_Pictographic", "ExtPict",
        "Extender", "Ext",
        "Grapheme_Base", "Gr_Base",
        "Grapheme_Extend", "Gr_Ext",
        "Hex_Digit", "Hex",
        "IDS_Binary_Operator", "IDSB",
        "IDS_Trinary_Operator", "IDST",
        "ID_Continue", "IDC",
        "ID_Start", "IDS",
        "Ideographic", "Ideo",
        "Join_Control", "Join_C",
        "Logical_Order_Exception", "LOE",
        "Lowercase", "Lower",
        "Math",
        "Noncharacter_Code_Point", "NChar",
        "Pattern_Syntax", "Pat_Syn",
        "Pattern_White_Space", "Pat_WS",
        "Quotation_Mark", "QMark",
        "Radical",
        "Regional_Indicator", "RI",
        "Sentence_Terminal", "STerm",
        "Soft_Dotted", "SD",
        "Terminal_Punctuation", "Term",
        "Unified_Ideograph", "UIdeo",
        "Uppercase", "Upper",
        "Variation_Selector", "VS",
        "White_Space", "space",
        "XID_Continue", "XIDC",
        "XID_Start", "XIDS",
    };

    private readonly string text;
    private int position;
    private int errorPosition = -1;
    private string errorReason = string.Empty;
    private bool errorIsLibraryLimit;
    private int nestingDepth;
    private int capturingGroupCount;
    private int largestDecimalEscape;
    private int nextDisjunctionNumber;

    /// <summary>
    /// The alternatives that enclose the current position, outermost first.
    /// Each entry is a disjunction number and the index of the alternative inside it.
    /// </summary>
    private readonly List<(int Disjunction, int Alternative)> alternativePath = [];

    /// <summary>
    /// Every named capturing group, with the alternatives that enclosed it.
    /// </summary>
    private readonly List<(string Name, (int Disjunction, int Alternative)[] Path, int Number)> groupNames = [];

    /// <summary>
    /// Every "\k&lt;name&gt;" backreference, with its position and the list of group numbers that is filled at the end.
    /// </summary>
    private readonly List<(string Name, int Position, List<int> GroupNumbers)> backreferenceNames = [];

    /// <summary>
    /// Every DecimalEscape backreference with its position, checked against the group count at the end.
    /// </summary>
    private readonly List<(int Number, int Position)> decimalEscapes = [];

    private EcmaScriptPatternParser(string text)
    {
        this.text = text;
    }

    /// <summary>
    /// Returns true when the text is a Pattern by ECMA-262 section 22.2.1 with the "u" flag, with no early error.
    /// </summary>
    public static bool IsValidPattern(string text)
    {
        return TryParse(text, out _, out _, out _, out _);
    }

    /// <summary>
    /// Parses the text as a Pattern by ECMA-262 section 22.2.1 with the "u" flag.
    /// On success it returns the syntax tree. On failure it returns the index in the text where the error was found and the reason,
    /// and whether the failure is a limit of this library (the nesting limit or the thread's stack) and not a fault in the pattern.
    /// It accepts exactly the texts <see cref="IsValidPattern"/> accepts.
    /// </summary>
    public static bool TryParse(
        string text,
        out EcmaScriptPattern? pattern,
        out int errorPosition,
        out string errorReason,
        out bool errorIsLibraryLimit)
    {
        EcmaScriptPatternParser parser = new(text);
        if (parser.ParsePattern(out PatternDisjunction? disjunction))
        {
            pattern = new EcmaScriptPattern(disjunction!, parser.capturingGroupCount);
            errorPosition = -1;
            errorReason = string.Empty;
            errorIsLibraryLimit = false;
            return true;
        }

        pattern = null;
        errorPosition = parser.errorPosition < 0 ? parser.position : parser.errorPosition;
        errorReason = parser.errorReason;
        errorIsLibraryLimit = parser.errorIsLibraryLimit;
        return false;
    }

    /// <summary>
    /// Records why the text is not a Pattern, at the current position, and returns false.
    /// Only the first failure is kept, because it is the one closest to the cause.
    /// </summary>
    private bool Fail(string reason)
    {
        return FailAt(position, reason);
    }

    private bool FailAt(int index, string reason)
    {
        if (errorPosition < 0)
        {
            errorPosition = Math.Min(index, text.Length);
            errorReason = reason;
        }

        return false;
    }

    /// <summary>
    /// Pattern :: Disjunction. The whole text must be consumed.
    /// The early errors on backreferences and group names in ECMA-262 section 22.2.1.1 are checked at the end,
    /// because a backreference may refer to a group that comes later.
    /// </summary>
    private bool ParsePattern(out PatternDisjunction? disjunction)
    {
        if (!ParseDisjunction(out disjunction))
        {
            return false;
        }

        if (position != text.Length)
        {
            // ParseAlternative stops only at "|", ")" or the end, and the top-level Disjunction takes every "|".
            return Fail("A \")\" closes a group that was not opened");
        }

        if (largestDecimalEscape > capturingGroupCount)
        {
            int index = decimalEscapes.Find(escape => escape.Number > capturingGroupCount).Position;
            return FailAt(
                index,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The backreference \\{largestDecimalEscape} refers to a group that does not exist; the pattern has {capturingGroupCount} capturing group(s)"));
        }

        foreach ((string name, int index, List<int> groupNumbers) in backreferenceNames)
        {
            foreach ((string groupName, (int Disjunction, int Alternative)[] _, int number) in groupNames)
            {
                if (string.Equals(groupName, name, StringComparison.Ordinal))
                {
                    groupNumbers.Add(number);
                }
            }

            if (groupNumbers.Count == 0)
            {
                return FailAt(index, $"The backreference \\k<{name}> names a group that does not exist");
            }
        }

        for (int first = 0; first < groupNames.Count; first++)
        {
            for (int second = first + 1; second < groupNames.Count; second++)
            {
                if (string.Equals(groupNames[first].Name, groupNames[second].Name, StringComparison.Ordinal)
                    && MightBothParticipate(groupNames[first].Path, groupNames[second].Path))
                {
                    return FailAt(text.Length, $"Two groups have the name '{groupNames[first].Name}' and can both take part in one match");
                }
            }
        }

        return true;
    }

    /// <summary>
    /// MightBothParticipate from ECMA-262 section 22.2.1.1.
    /// Two groups cannot both participate when some disjunction holds them in different alternatives.
    /// </summary>
    private static bool MightBothParticipate((int Disjunction, int Alternative)[] firstPath, (int Disjunction, int Alternative)[] secondPath)
    {
        int length = Math.Min(firstPath.Length, secondPath.Length);
        for (int index = 0; index < length; index++)
        {
            if (firstPath[index].Disjunction != secondPath[index].Disjunction)
            {
                return true;
            }

            if (firstPath[index].Alternative != secondPath[index].Alternative)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Disjunction :: Alternative | Alternative "|" Disjunction.
    /// This is the one place recursion enters, so the nesting guard lives here.
    /// </summary>
    private bool ParseDisjunction(out PatternDisjunction? disjunction)
    {
        disjunction = null;
        int start = position;

        // The top-level Disjunction is not inside a group, so groups nest one level less than disjunctions.
        nestingDepth++;
        if (nestingDepth - 1 > MaximumNestingDepth)
        {
            errorIsLibraryLimit = errorPosition < 0 || errorIsLibraryLimit;
            return Fail(string.Create(CultureInfo.InvariantCulture, $"groups nest deeper than {MaximumNestingDepth} levels"));
        }

        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            errorIsLibraryLimit = errorPosition < 0 || errorIsLibraryLimit;
            return Fail("groups nest too deep for the stack of this thread");
        }

        int disjunctionNumber = nextDisjunctionNumber++;
        int alternativeIndex = 0;
        alternativePath.Add((disjunctionNumber, alternativeIndex));
        List<PatternAlternative> alternatives = [];
        while (true)
        {
            if (!ParseAlternative(out PatternAlternative? alternative))
            {
                return false;
            }

            alternatives.Add(alternative!);
            if (position < text.Length && text[position] == '|')
            {
                position++;
                alternativeIndex++;
                alternativePath[^1] = (disjunctionNumber, alternativeIndex);
                continue;
            }

            break;
        }

        alternativePath.RemoveAt(alternativePath.Count - 1);
        nestingDepth--;
        disjunction = new PatternDisjunction(start, alternatives);
        return true;
    }

    /// <summary>
    /// Alternative :: [empty] | Alternative Term. It ends at "|", at ")" or at the end of the text.
    /// </summary>
    private bool ParseAlternative(out PatternAlternative? alternative)
    {
        alternative = null;
        int start = position;
        List<PatternNode> terms = [];
        while (position < text.Length && text[position] != '|' && text[position] != ')')
        {
            if (!ParseTerm(out PatternNode? term))
            {
                return false;
            }

            terms.Add(term!);
        }

        alternative = new PatternAlternative(start, terms);
        return true;
    }

    /// <summary>
    /// Term :: Assertion | Atom | Atom Quantifier.
    /// With the "u" flag no assertion takes a quantifier; the Annex B QuantifiableAssertion rule applies only without it.
    /// </summary>
    private bool ParseTerm(out PatternNode? term)
    {
        term = null;
        int start = position;
        char current = text[position];
        PatternNode atom;
        switch (current)
        {
            case '^':
            case '$':
                position++;
                term = new PatternAssertion(start, current == '^' ? PatternAssertionKind.InputStart : PatternAssertionKind.InputEnd);
                return !IsAtQuantifier() || Fail("An assertion cannot take a quantifier");

            case '\\':
                if (position + 1 < text.Length && (text[position + 1] == 'b' || text[position + 1] == 'B'))
                {
                    term = new PatternAssertion(
                        start,
                        text[position + 1] == 'b' ? PatternAssertionKind.WordBoundary : PatternAssertionKind.NotWordBoundary);
                    position += 2;
                    return !IsAtQuantifier() || Fail("An assertion cannot take a quantifier");
                }

                if (!ParseAtomEscape(out PatternNode? escape))
                {
                    return false;
                }

                atom = escape!;
                break;

            case '(':
                if (StartsWith("(?=") || StartsWith("(?!") || StartsWith("(?<=") || StartsWith("(?<!"))
                {
                    bool isLookbehind = text[position + 2] == '<';
                    bool isNegative = text[position + (isLookbehind ? 3 : 2)] == '!';
                    position += isLookbehind ? 4 : 3;
                    if (!ParseGroupBody(out PatternDisjunction? body))
                    {
                        return false;
                    }

                    term = new PatternLookaround(start, isLookbehind, isNegative, body!);
                    return !IsAtQuantifier() || Fail("An assertion cannot take a quantifier");
                }

                if (!ParseGroup(out PatternGroup? group))
                {
                    return false;
                }

                atom = group!;
                break;

            case '.':
                position++;
                atom = new PatternDot(start);
                break;

            case '[':
                if (!ParseCharacterClass(out PatternCharacterClass? characterClass))
                {
                    return false;
                }

                atom = characterClass!;
                break;

            case '*':
            case '+':
            case '?':
            case '{':
            case '}':
            case ']':
                // PatternCharacter excludes every SyntaxCharacter (ECMA-262 section 22.2.1).
                // A quantifier here has nothing to repeat. The Annex B ExtendedPatternCharacter rule applies only without "u".
                return current is '}' or ']'
                    ? Fail($"The character '{current}' must be escaped with the \"u\" flag")
                    : Fail("A quantifier has nothing to repeat");

            default:
                atom = new PatternCharacter(start, CodePointAt(position, out int length));
                position += length;
                break;
        }

        return ParseOptionalQuantifier(atom, out term);
    }

    /// <summary>
    /// Returns true when the next character starts a QuantifierPrefix: "*", "+", "?" or "{".
    /// </summary>
    private bool IsAtQuantifier()
    {
        if (position >= text.Length)
        {
            return false;
        }

        char current = text[position];
        return current == '*' || current == '+' || current == '?' || current == '{';
    }

    /// <summary>
    /// Quantifier :: QuantifierPrefix | QuantifierPrefix "?".
    /// QuantifierPrefix :: "*" | "+" | "?" | "{" DecimalDigits "}" | "{" DecimalDigits ",}" | "{" DecimalDigits "," DecimalDigits "}".
    /// With the "u" flag a "{" that does not start a full quantifier is an error.
    /// Early error, ECMA-262 section 22.2.1.1: the first number must not be greater than the second.
    /// </summary>
    private bool ParseOptionalQuantifier(PatternNode atom, out PatternNode? term)
    {
        term = atom;
        if (position >= text.Length)
        {
            return true;
        }

        int start = position;
        string minimumDigits;
        string? maximumDigits;
        char current = text[position];
        if (current == '*' || current == '+' || current == '?')
        {
            position++;
            minimumDigits = current == '+' ? "1" : "0";
            maximumDigits = current == '?' ? "1" : null;
        }
        else if (current == '{')
        {
            position++;
            int minimumStart = position;
            SkipDecimalDigits();
            int minimumEnd = position;
            if (minimumEnd == minimumStart)
            {
                return Fail("A \"{\" must start a quantifier {n}, {n,} or {n,m} with the \"u\" flag");
            }

            minimumDigits = text[minimumStart..minimumEnd];
            maximumDigits = minimumDigits;
            if (position < text.Length && text[position] == ',')
            {
                position++;
                int maximumStart = position;
                SkipDecimalDigits();
                int maximumEnd = position;
                if (maximumEnd > maximumStart
                    && CompareDecimalDigits(minimumStart, minimumEnd, maximumStart, maximumEnd) > 0)
                {
                    return FailAt(start, "The first number of a quantifier is greater than the second");
                }

                maximumDigits = maximumEnd > maximumStart ? text[maximumStart..maximumEnd] : null;
            }

            if (position >= text.Length || text[position] != '}')
            {
                return Fail("A \"{\" must start a quantifier {n}, {n,} or {n,m} with the \"u\" flag");
            }

            position++;
        }
        else
        {
            return true;
        }

        bool isLazy = false;
        if (position < text.Length && text[position] == '?')
        {
            position++;
            isLazy = true;
        }

        term = new PatternQuantifier(start, atom, minimumDigits, maximumDigits, isLazy);

        // A second quantifier has no Atom to apply to.
        return !IsAtQuantifier() || Fail("A quantifier has nothing to repeat");
    }

    /// <summary>
    /// Moves past a run of ASCII digits.
    /// </summary>
    private void SkipDecimalDigits()
    {
        while (position < text.Length && char.IsAsciiDigit(text[position]))
        {
            position++;
        }
    }

    /// <summary>
    /// Compares two runs of ASCII digits by numeric value, with no limit on their length.
    /// </summary>
    private int CompareDecimalDigits(int firstStart, int firstEnd, int secondStart, int secondEnd)
    {
        while (firstStart < firstEnd - 1 && text[firstStart] == '0')
        {
            firstStart++;
        }

        while (secondStart < secondEnd - 1 && text[secondStart] == '0')
        {
            secondStart++;
        }

        int lengthComparison = (firstEnd - firstStart).CompareTo(secondEnd - secondStart);
        if (lengthComparison != 0)
        {
            return lengthComparison;
        }

        return string.CompareOrdinal(text, firstStart, text, secondStart, firstEnd - firstStart);
    }

    /// <summary>
    /// The groups that start with "(":
    /// "(" Disjunction ")", "(?&lt;" GroupName "&gt;" Disjunction ")",
    /// and "(?" RegularExpressionModifiers ":" Disjunction ")" or "(?" RegularExpressionModifiers "-" RegularExpressionModifiers ":" Disjunction ")".
    /// The empty modifier form "(?:" is the non-capturing group.
    /// </summary>
    private bool ParseGroup(out PatternGroup? group)
    {
        group = null;
        int start = position;
        PatternDisjunction? body;
        position++;
        if (position < text.Length && text[position] == '?')
        {
            position++;
            if (position < text.Length && text[position] == '<')
            {
                position++;
                if (!ParseGroupName(out string name))
                {
                    return false;
                }

                capturingGroupCount++;
                int number = capturingGroupCount;
                groupNames.Add((name, alternativePath.ToArray(), number));
                if (!ParseGroupBody(out body))
                {
                    return false;
                }

                group = new PatternGroup(start, PatternGroupKind.Capturing, number, name, string.Empty, string.Empty, body!);
                return true;
            }

            if (!ParseModifiers(out string added, out string removed))
            {
                return false;
            }

            if (!ParseGroupBody(out body))
            {
                return false;
            }

            group = new PatternGroup(start, PatternGroupKind.NonCapturing, 0, null, added, removed, body!);
            return true;
        }

        capturingGroupCount++;
        int groupNumber = capturingGroupCount;
        if (!ParseGroupBody(out body))
        {
            return false;
        }

        group = new PatternGroup(start, PatternGroupKind.Capturing, groupNumber, null, string.Empty, string.Empty, body!);
        return true;
    }

    /// <summary>
    /// Parses a Disjunction and the closing ")" of a group.
    /// </summary>
    private bool ParseGroupBody(out PatternDisjunction? body)
    {
        if (!ParseDisjunction(out body))
        {
            return false;
        }

        if (position >= text.Length || text[position] != ')')
        {
            return Fail("A group is not closed with \")\"");
        }

        position++;
        return true;
    }

    /// <summary>
    /// RegularExpressionModifiers, then an optional "-" and a second RegularExpressionModifiers, then ":".
    /// RegularExpressionModifier is one of "i", "m", "s".
    /// Early errors, ECMA-262 section 22.2.1.1: no letter twice in a list or across both lists,
    /// and the "-" form must not have both lists empty.
    /// </summary>
    private bool ParseModifiers(out string added, out string removed)
    {
        added = string.Empty;
        removed = string.Empty;
        int addedStart = position;
        if (!SkipModifierLetters())
        {
            return false;
        }

        int addedEnd = position;
        added = text[addedStart..addedEnd];
        if (position < text.Length && text[position] == '-')
        {
            position++;
            int removedStart = position;
            if (!SkipModifierLetters())
            {
                return false;
            }

            int removedEnd = position;
            removed = text[removedStart..removedEnd];
            if (addedEnd == addedStart && removedEnd == removedStart)
            {
                return Fail("A modifier group \"(?-:\" must name at least one of the letters i, m and s");
            }

            for (int index = removedStart; index < removedEnd; index++)
            {
                if (text.IndexOf(text[index], addedStart, addedEnd - addedStart) >= 0)
                {
                    return FailAt(index, "A modifier group both adds and removes the same letter");
                }
            }
        }

        if (position >= text.Length || text[position] != ':')
        {
            return Fail("After \"(?\" the pattern must have \":\", \"=\", \"!\", \"<\" or the modifier letters i, m and s followed by \":\"");
        }

        position++;
        return true;
    }

    /// <summary>
    /// Moves past the letters "i", "m" and "s". Returns false when a letter repeats.
    /// </summary>
    private bool SkipModifierLetters()
    {
        int start = position;
        while (position < text.Length && (text[position] == 'i' || text[position] == 'm' || text[position] == 's'))
        {
            if (text.IndexOf(text[position], start, position - start) >= 0)
            {
                return Fail("A modifier group names the same letter twice");
            }

            position++;
        }

        return true;
    }

    /// <summary>
    /// GroupName :: "&lt;" RegExpIdentifierName "&gt;", with the "&lt;" already consumed.
    /// The name is returned with escapes replaced by their code points, which is the CapturingGroupName of ECMA-262 section 22.2.1.9.
    /// </summary>
    private bool ParseGroupName(out string name)
    {
        StringBuilder builder = new();
        name = string.Empty;
        bool first = true;
        while (true)
        {
            if (position >= text.Length)
            {
                return Fail("A group name is not closed with \">\"");
            }

            if (text[position] == '>')
            {
                if (first)
                {
                    return Fail("A group name is empty");
                }

                position++;
                name = builder.ToString();
                return true;
            }

            int codePoint;
            if (text[position] == '\\')
            {
                position++;
                if (position >= text.Length || text[position] != 'u')
                {
                    return Fail("A group name allows only the escape \\u");
                }

                position++;
                if (!ParseUnicodeEscapeAfterU(out codePoint))
                {
                    return false;
                }
            }
            else
            {
                codePoint = CodePointAt(position, out int length);
                position += length;
            }

            bool allowed = first ? IsIdentifierStartCharacter(codePoint) : IsIdentifierPartCharacter(codePoint);
            if (!allowed)
            {
                return Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"U+{codePoint:X4} cannot {(first ? "start" : "be part of")} a group name"));
            }

            builder.Append(char.ConvertFromUtf32(codePoint));
            first = false;
        }
    }

    /// <summary>
    /// IdentifierStartChar from ECMA-262 section 12.7: UnicodeIDStart, "$" or "_".
    /// ID_Start follows the derivation in Unicode Standard Annex 31: the letter categories and Nl,
    /// plus Other_ID_Start, minus Pattern_Syntax and Pattern_White_Space.
    /// </summary>
    private static bool IsIdentifierStartCharacter(int codePoint)
    {
        if (codePoint == '$' || codePoint == '_')
        {
            return true;
        }

        return IsUnicodeIdStart(codePoint);
    }

    /// <summary>
    /// IdentifierPartChar from ECMA-262 section 12.7: UnicodeIDContinue, "$", U+200C or U+200D.
    /// </summary>
    private static bool IsIdentifierPartCharacter(int codePoint)
    {
        if (codePoint == '$' || codePoint == 0x200C || codePoint == 0x200D)
        {
            return true;
        }

        if (IsUnicodeIdStart(codePoint))
        {
            return true;
        }

        switch (codePoint)
        {
            // Other_ID_Continue in Unicode 16.0 PropList.txt.
            case 0x00B7:
            case 0x0387:
            case >= 0x1369 and <= 0x1371:
            case 0x19DA:
            case 0x30FB:
            case 0xFF65:
                return true;
        }

        if (IsSurrogate(codePoint))
        {
            return false;
        }

        UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
        return category is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.DecimalDigitNumber
            or UnicodeCategory.ConnectorPunctuation;
    }

    /// <summary>
    /// ID_Start as Unicode Standard Annex 31 derives it.
    /// </summary>
    private static bool IsUnicodeIdStart(int codePoint)
    {
        switch (codePoint)
        {
            // Other_ID_Start in Unicode 16.0 PropList.txt.
            case 0x1885:
            case 0x1886:
            case 0x2118:
            case 0x212E:
            case 0x309B:
            case 0x309C:
                return true;

            // The one Pattern_Syntax code point with a letter category (Lm).
            case 0x2E2F:
                return false;
        }

        if (IsSurrogate(codePoint))
        {
            return false;
        }

        UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
        return category is UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber;
    }

    private static bool IsSurrogate(int codePoint)
    {
        return codePoint >= 0xD800 && codePoint <= 0xDFFF;
    }

    /// <summary>
    /// "\" AtomEscape, with the position on the "\".
    /// AtomEscape :: DecimalEscape | CharacterClassEscape | CharacterEscape | "k" GroupName.
    /// </summary>
    private bool ParseAtomEscape(out PatternNode? atom)
    {
        atom = null;
        int start = position;
        position++;
        if (position >= text.Length)
        {
            return Fail("The pattern ends with a lone \"\\\"");
        }

        char current = text[position];
        if (current >= '1' && current <= '9')
        {
            // DecimalEscape :: NonZeroDigit DecimalDigits [lookahead not DecimalDigit], so it takes every digit that follows.
            long value = 0;
            while (position < text.Length && char.IsAsciiDigit(text[position]))
            {
                value = Math.Min(value * 10 + (text[position] - '0'), DecimalEscapeCap);
                position++;
            }

            largestDecimalEscape = Math.Max(largestDecimalEscape, (int)value);
            decimalEscapes.Add(((int)value, start));
            atom = new PatternBackreference(start, [(int)value]);
            return true;
        }

        if (current == 'k')
        {
            position++;
            if (position >= text.Length || text[position] != '<')
            {
                return Fail("\\k must be followed by a group name in \"<\" and \">\" with the \"u\" flag");
            }

            position++;
            if (!ParseGroupName(out string name))
            {
                return false;
            }

            List<int> groupNumbers = [];
            backreferenceNames.Add((name, start, groupNumbers));
            atom = new PatternBackreference(start, groupNumbers);
            return true;
        }

        if (!ParseCharacterOrClassEscape(insideClass: false, out int codePoint, out PatternCharacterSet? set))
        {
            return false;
        }

        atom = set is null ? new PatternCharacter(start, codePoint) : new PatternCharacterSetAtom(start, set);
        return true;
    }

    /// <summary>
    /// CharacterClassEscape or CharacterEscape, with the position just after the "\".
    /// Inside a class, ClassEscape also allows "b" (U+0008) and "-".
    /// The result is either one code point or a flag that the escape stands for a set of characters.
    /// </summary>
    private bool ParseCharacterOrClassEscape(bool insideClass, out int codePoint, out PatternCharacterSet? set)
    {
        codePoint = 0;
        set = null;
        int start = position - 1;
        if (position >= text.Length)
        {
            return Fail("The pattern ends with a lone \"\\\"");
        }

        char current = text[position];
        position++;
        switch (current)
        {
            case 'd':
            case 'D':
                set = new PatternCharacterSet(PatternCharacterSetKind.Digit, current == 'D', null, string.Empty, start);
                return true;
            case 's':
            case 'S':
                set = new PatternCharacterSet(PatternCharacterSetKind.Space, current == 'S', null, string.Empty, start);
                return true;
            case 'w':
            case 'W':
                set = new PatternCharacterSet(PatternCharacterSetKind.Word, current == 'W', null, string.Empty, start);
                return true;

            case 'p':
            case 'P':
                return ParseUnicodePropertyValueExpression(current == 'P', start, out set);

            case 'f':
                codePoint = 0x0C;
                return true;
            case 'n':
                codePoint = 0x0A;
                return true;
            case 'r':
                codePoint = 0x0D;
                return true;
            case 't':
                codePoint = 0x09;
                return true;
            case 'v':
                codePoint = 0x0B;
                return true;

            case 'c':
                // "c" AsciiLetter. The Annex B ClassControlLetter forms apply only without "u".
                if (position < text.Length && char.IsAsciiLetter(text[position]))
                {
                    codePoint = text[position] % 32;
                    position++;
                    return true;
                }

                return Fail("\\c must be followed by an ASCII letter with the \"u\" flag");

            case '0':
                // "0" [lookahead not DecimalDigit]. Legacy octal escapes are Annex B and apply only without "u".
                codePoint = 0;
                return position >= text.Length || !char.IsAsciiDigit(text[position])
                    || FailAt(start, "\\0 must not be followed by a digit with the \"u\" flag; octal escapes are not allowed");

            case 'x':
                // HexEscapeSequence :: "x" HexDigit HexDigit.
                if (position + 1 < text.Length && char.IsAsciiHexDigit(text[position]) && char.IsAsciiHexDigit(text[position + 1]))
                {
                    codePoint = HexValue(text[position]) * 16 + HexValue(text[position + 1]);
                    position += 2;
                    return true;
                }

                return FailAt(start, "\\x must be followed by two hexadecimal digits with the \"u\" flag");

            case 'u':
                return ParseUnicodeEscapeAfterU(out codePoint);

            case 'b' when insideClass:
                codePoint = 0x08;
                return true;

            case '-' when insideClass:
                codePoint = '-';
                return true;

            case '^':
            case '$':
            case '\\':
            case '.':
            case '*':
            case '+':
            case '?':
            case '(':
            case ')':
            case '[':
            case ']':
            case '{':
            case '}':
            case '|':
            case '/':
                // IdentityEscape with UnicodeMode: SyntaxCharacter or "/".
                codePoint = current;
                return true;

            default:
                return FailAt(start, insideClass
                    ? $"\\{current} is not an escape the \"u\" flag allows in a class"
                    : $"\\{current} is not an escape the \"u\" flag allows");
        }
    }

    /// <summary>
    /// RegExpUnicodeEscapeSequence with UnicodeMode, with the position just after the "u".
    /// The forms are Hex4Digits, a lead surrogate escape followed by "\u" and a trail surrogate escape (one code point),
    /// and "{" CodePoint "}" where the value is at most 0x10FFFF.
    /// </summary>
    private bool ParseUnicodeEscapeAfterU(out int codePoint)
    {
        codePoint = 0;
        if (position < text.Length && text[position] == '{')
        {
            position++;
            int start = position;
            int value = 0;
            while (position < text.Length && char.IsAsciiHexDigit(text[position]))
            {
                value = Math.Min(value * 16 + HexValue(text[position]), MaximumCodePoint + 1);
                position++;
            }

            if (position == start || position >= text.Length || text[position] != '}' || value > MaximumCodePoint)
            {
                return Fail("\\u{...} must hold hexadecimal digits for a code point no greater than 10FFFF");
            }

            position++;
            codePoint = value;
            return true;
        }

        if (!TryReadHex4Digits(position, out int unit))
        {
            return Fail("\\u must be followed by four hexadecimal digits or by {...} with the \"u\" flag");
        }

        position += 4;
        codePoint = unit;
        if (unit >= 0xD800 && unit <= 0xDBFF
            && position + 1 < text.Length && text[position] == '\\' && text[position + 1] == 'u'
            && TryReadHex4Digits(position + 2, out int trail)
            && trail >= 0xDC00 && trail <= 0xDFFF)
        {
            position += 6;
            codePoint = char.ConvertToUtf32((char)unit, (char)trail);
        }

        return true;
    }

    /// <summary>
    /// Reads four hexadecimal digits at the index without moving the position.
    /// </summary>
    private bool TryReadHex4Digits(int index, out int value)
    {
        value = 0;
        if (index + 4 > text.Length)
        {
            return false;
        }

        for (int offset = 0; offset < 4; offset++)
        {
            char digit = text[index + offset];
            if (!char.IsAsciiHexDigit(digit))
            {
                return false;
            }

            value = value * 16 + HexValue(digit);
        }

        return true;
    }

    private static int HexValue(char digit)
    {
        if (char.IsAsciiDigit(digit))
        {
            return digit - '0';
        }

        return (digit | 0x20) - 'a' + 10;
    }

    /// <summary>
    /// "{" UnicodePropertyValueExpression "}", with the position just after "p" or "P".
    /// UnicodePropertyValueExpression :: UnicodePropertyName "=" UnicodePropertyValue | LoneUnicodePropertyNameOrValue.
    /// Early errors, ECMA-262 section 22.2.1.1: the name must be General_Category, Script or Script_Extensions or an alias,
    /// a General_Category value must be in its table, and a lone name must be a General_Category value or a binary property.
    /// Script and Script_Extensions values are checked for form only, not against the list of scripts.
    /// </summary>
    private bool ParseUnicodePropertyValueExpression(bool isNegated, int escapeStart, out PatternCharacterSet? set)
    {
        set = null;
        if (position >= text.Length || text[position] != '{')
        {
            return Fail("\\p and \\P must be followed by a property in \"{\" and \"}\" with the \"u\" flag");
        }

        position++;
        int nameStart = position;
        while (position < text.Length && (char.IsAsciiLetter(text[position]) || text[position] == '_'))
        {
            position++;
        }

        int nameEnd = position;
        if (position < text.Length && text[position] == '=')
        {
            if (nameEnd == nameStart)
            {
                return Fail("A property expression has no name before \"=\"");
            }

            position++;
            int valueStart = position;
            SkipPropertyValueCharacters();
            int valueEnd = position;
            if (valueEnd == valueStart || position >= text.Length || text[position] != '}')
            {
                return Fail("A property expression must be a name, \"=\" and a value made of ASCII letters, digits and \"_\", closed with \"}\"");
            }

            position++;
            string name = text.Substring(nameStart, nameEnd - nameStart);
            string value = text.Substring(valueStart, valueEnd - valueStart);
            bool known = name switch
            {
                "General_Category" or "gc" => GeneralCategoryValues.Contains(value),
                "Script" or "sc" or "Script_Extensions" or "scx" => true,
                _ => false,
            };
            if (!known)
            {
                return FailAt(escapeStart, $"\\p{{{name}={value}}} is not a property and value that ECMA-262 lists");
            }

            set = new PatternCharacterSet(PatternCharacterSetKind.Property, isNegated, name, value, escapeStart);
            return true;
        }

        // LoneUnicodePropertyNameOrValue :: UnicodePropertyValueCharacters, which also allows digits.
        position = nameStart;
        SkipPropertyValueCharacters();
        int loneEnd = position;
        if (loneEnd == nameStart || position >= text.Length || text[position] != '}')
        {
            return Fail("A property expression must be made of ASCII letters, digits and \"_\", closed with \"}\"");
        }

        position++;
        string lone = text.Substring(nameStart, loneEnd - nameStart);
        if (!GeneralCategoryValues.Contains(lone) && !BinaryPropertyNames.Contains(lone))
        {
            return FailAt(escapeStart, $"\\p{{{lone}}} is not a General_Category value or a binary property that ECMA-262 lists");
        }

        set = new PatternCharacterSet(PatternCharacterSetKind.Property, isNegated, null, lone, escapeStart);
        return true;
    }

    /// <summary>
    /// UnicodePropertyValueCharacter :: AsciiLetter | "_" | DecimalDigit.
    /// </summary>
    private void SkipPropertyValueCharacters()
    {
        while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_'))
        {
            position++;
        }
    }

    /// <summary>
    /// CharacterClass :: "[" ClassContents "]" | "[^" ClassContents "]", with the position on the "[".
    /// ClassContents with UnicodeMode and without UnicodeSetsMode is ClassRanges.
    /// Early errors, ECMA-262 section 22.2.1.1: a range end must not be a set such as "\d",
    /// and the start must not be greater than the end.
    /// </summary>
    private bool ParseCharacterClass(out PatternCharacterClass? characterClass)
    {
        characterClass = null;
        int classStart = position;
        position++;
        bool isNegated = false;
        if (position < text.Length && text[position] == '^')
        {
            position++;
            isNegated = true;
        }

        List<PatternClassMember> members = [];
        while (true)
        {
            if (position >= text.Length)
            {
                return FailAt(classStart, "A class \"[\" is not closed with \"]\"");
            }

            if (text[position] == ']')
            {
                position++;
                characterClass = new PatternCharacterClass(classStart, isNegated, members);
                return true;
            }

            int rangeStart = position;
            if (!ParseClassAtom(out int startCodePoint, out PatternCharacterSet? startSet))
            {
                return false;
            }

            if (position + 1 < text.Length && text[position] == '-' && text[position + 1] != ']')
            {
                position++;
                if (!ParseClassAtom(out int endCodePoint, out PatternCharacterSet? endSet))
                {
                    return false;
                }

                if (startSet is not null || endSet is not null)
                {
                    return FailAt(rangeStart, "A class range cannot start or end with a class escape such as \\d with the \"u\" flag");
                }

                if (startCodePoint > endCodePoint)
                {
                    return FailAt(rangeStart, "A class range is out of order: its start is greater than its end");
                }

                members.Add(new PatternClassMember(startCodePoint, endCodePoint, null));
                continue;
            }

            members.Add(startSet is null
                ? new PatternClassMember(startCodePoint, startCodePoint, null)
                : new PatternClassMember(0, -1, startSet));
        }
    }

    /// <summary>
    /// ClassAtom :: "-" | ClassAtomNoDash. ClassAtomNoDash :: SourceCharacter but not "\" or "]" or "-" | "\" ClassEscape.
    /// ClassEscape with UnicodeMode :: "b" | "-" | CharacterClassEscape | CharacterEscape.
    /// </summary>
    private bool ParseClassAtom(out int codePoint, out PatternCharacterSet? set)
    {
        if (text[position] == '\\')
        {
            position++;
            return ParseCharacterOrClassEscape(insideClass: true, out codePoint, out set);
        }

        set = null;
        codePoint = CodePointAt(position, out int length);
        position += length;
        return true;
    }

    /// <summary>
    /// With the "u" flag the pattern is read as code points (ECMA-262 section 22.2.3.4, StringToCodePoints).
    /// A surrogate pair is one code point. A lone surrogate is its own code point and does not throw.
    /// </summary>
    private int CodePointAt(int index, out int length)
    {
        char current = text[index];
        if (char.IsHighSurrogate(current) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            length = 2;
            return char.ConvertToUtf32(current, text[index + 1]);
        }

        length = 1;
        return current;
    }

    private bool StartsWith(string prefix)
    {
        return position + prefix.Length <= text.Length
            && string.CompareOrdinal(text, position, prefix, 0, prefix.Length) == 0;
    }
}
