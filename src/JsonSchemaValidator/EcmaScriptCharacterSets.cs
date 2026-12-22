using System.Globalization;

namespace JsonSchemaValidator;

/// <summary>
/// The sets of code points behind the ECMA-262 class escapes, ".", the property escapes "\p{...}", and case folding.
/// General_Category comes from .NET (CharUnicodeInfo, Unicode 16.0.0 in .NET 10).
/// The binary properties, Script, Script_Extensions and simple case folding come from <see cref="EcmaScriptUnicodeTables"/>,
/// generated from the Unicode Character Database 16.0.0, so all of them use the same Unicode version.
/// </summary>
internal static class EcmaScriptCharacterSets
{
    /// <summary>The Unicode version of every property this class answers for.</summary>
    public const string UnicodeVersion = "16.0.0";

    // These come first because the static fields below use them, and static fields are set in the order they are written.
    private static readonly Lazy<CodePointSet[]> GeneralCategorySets = new(ComputeGeneralCategorySets);

    private static readonly Lazy<Dictionary<int, int[]>> CaseFoldingClasses = new(ComputeCaseFoldingClasses);

    private static readonly Lazy<Dictionary<string, string>> ScriptCanonicalNames = new(ComputeScriptCanonicalNames);

    /// <summary>
    /// The four LineTerminator code points of ECMA-262 section 12.3: LF, CR, LINE SEPARATOR and PARAGRAPH SEPARATOR.
    /// </summary>
    public static readonly CodePointSet LineTerminators = CodePointSet.FromRanges([0x0A, 0x0A, 0x0D, 0x0D, 0x2028, 0x2029]);

    /// <summary>"." without the "s" flag: every code point but a LineTerminator (ECMA-262 section 22.2.2.7, CharacterSetMatcher for ".").</summary>
    public static readonly CodePointSet AllButLineTerminators = LineTerminators.Complement();

    /// <summary>"\d": the ten ASCII digits (ECMA-262 section 22.2.2.9, CharacterClassEscape :: d).</summary>
    public static readonly CodePointSet Digits = CodePointSet.FromRange('0', '9');

    /// <summary>
    /// The basic word characters of ECMA-262 section 22.2.2.9.3 (WordCharacters): ASCII letters, digits and "_".
    /// </summary>
    public static readonly CodePointSet BasicWordCharacters = CodePointSet.FromRanges(['0', '9', 'A', 'Z', '_', '_', 'a', 'z']);

    /// <summary>
    /// WordCharacters when the "i" flag and the "u" flag are both on (ECMA-262 section 22.2.2.9.3): the basic word characters
    /// and every code point whose simple case folding is one of them. In Unicode 16.0.0 those are U+017F and U+212A.
    /// </summary>
    public static readonly CodePointSet IgnoreCaseWordCharacters = CaseClose(BasicWordCharacters);

    /// <summary>
    /// "\s": WhiteSpace (ECMA-262 section 12.2: TAB, VT, FF, ZWNBSP and every Space_Separator code point; SP and NBSP are Space_Separator)
    /// and LineTerminator (section 12.3).
    /// </summary>
    public static readonly CodePointSet Space = CodePointSet.FromRanges([0x09, 0x09, 0x0B, 0x0C, 0xFEFF, 0xFEFF])
        .Union(LineTerminators)
        .Union(GeneralCategory(UnicodeCategory.SpaceSeparator));

    /// <summary>
    /// The General_Category values and aliases of ECMA-262 section 22.2.2.9 ("Value aliases and canonical values for General_Category"),
    /// with the .NET categories each one covers.
    /// </summary>
    private static readonly Dictionary<string, UnicodeCategory[]> GeneralCategoryValues = BuildGeneralCategoryValues();

    /// <summary>
    /// The binary properties of ECMA-262 section 22.2.2.9 ("Binary Unicode property aliases"), from each name and alias to the canonical name.
    /// </summary>
    private static readonly Dictionary<string, string> BinaryPropertyCanonicalNames = new(StringComparer.Ordinal)
    {
        ["ASCII"] = "ASCII",
        ["ASCII_Hex_Digit"] = "ASCII_Hex_Digit", ["AHex"] = "ASCII_Hex_Digit",
        ["Alphabetic"] = "Alphabetic", ["Alpha"] = "Alphabetic",
        ["Any"] = "Any",
        ["Assigned"] = "Assigned",
        ["Bidi_Control"] = "Bidi_Control", ["Bidi_C"] = "Bidi_Control",
        ["Bidi_Mirrored"] = "Bidi_Mirrored", ["Bidi_M"] = "Bidi_Mirrored",
        ["Case_Ignorable"] = "Case_Ignorable", ["CI"] = "Case_Ignorable",
        ["Cased"] = "Cased",
        ["Changes_When_Casefolded"] = "Changes_When_Casefolded", ["CWCF"] = "Changes_When_Casefolded",
        ["Changes_When_Casemapped"] = "Changes_When_Casemapped", ["CWCM"] = "Changes_When_Casemapped",
        ["Changes_When_Lowercased"] = "Changes_When_Lowercased", ["CWL"] = "Changes_When_Lowercased",
        ["Changes_When_NFKC_Casefolded"] = "Changes_When_NFKC_Casefolded", ["CWKCF"] = "Changes_When_NFKC_Casefolded",
        ["Changes_When_Titlecased"] = "Changes_When_Titlecased", ["CWT"] = "Changes_When_Titlecased",
        ["Changes_When_Uppercased"] = "Changes_When_Uppercased", ["CWU"] = "Changes_When_Uppercased",
        ["Dash"] = "Dash",
        ["Default_Ignorable_Code_Point"] = "Default_Ignorable_Code_Point", ["DI"] = "Default_Ignorable_Code_Point",
        ["Deprecated"] = "Deprecated", ["Dep"] = "Deprecated",
        ["Diacritic"] = "Diacritic", ["Dia"] = "Diacritic",
        ["Emoji"] = "Emoji",
        ["Emoji_Component"] = "Emoji_Component", ["EComp"] = "Emoji_Component",
        ["Emoji_Modifier"] = "Emoji_Modifier", ["EMod"] = "Emoji_Modifier",
        ["Emoji_Modifier_Base"] = "Emoji_Modifier_Base", ["EBase"] = "Emoji_Modifier_Base",
        ["Emoji_Presentation"] = "Emoji_Presentation", ["EPres"] = "Emoji_Presentation",
        ["Extended_Pictographic"] = "Extended_Pictographic", ["ExtPict"] = "Extended_Pictographic",
        ["Extender"] = "Extender", ["Ext"] = "Extender",
        ["Grapheme_Base"] = "Grapheme_Base", ["Gr_Base"] = "Grapheme_Base",
        ["Grapheme_Extend"] = "Grapheme_Extend", ["Gr_Ext"] = "Grapheme_Extend",
        ["Hex_Digit"] = "Hex_Digit", ["Hex"] = "Hex_Digit",
        ["IDS_Binary_Operator"] = "IDS_Binary_Operator", ["IDSB"] = "IDS_Binary_Operator",
        ["IDS_Trinary_Operator"] = "IDS_Trinary_Operator", ["IDST"] = "IDS_Trinary_Operator",
        ["ID_Continue"] = "ID_Continue", ["IDC"] = "ID_Continue",
        ["ID_Start"] = "ID_Start", ["IDS"] = "ID_Start",
        ["Ideographic"] = "Ideographic", ["Ideo"] = "Ideographic",
        ["Join_Control"] = "Join_Control", ["Join_C"] = "Join_Control",
        ["Logical_Order_Exception"] = "Logical_Order_Exception", ["LOE"] = "Logical_Order_Exception",
        ["Lowercase"] = "Lowercase", ["Lower"] = "Lowercase",
        ["Math"] = "Math",
        ["Noncharacter_Code_Point"] = "Noncharacter_Code_Point", ["NChar"] = "Noncharacter_Code_Point",
        ["Pattern_Syntax"] = "Pattern_Syntax", ["Pat_Syn"] = "Pattern_Syntax",
        ["Pattern_White_Space"] = "Pattern_White_Space", ["Pat_WS"] = "Pattern_White_Space",
        ["Quotation_Mark"] = "Quotation_Mark", ["QMark"] = "Quotation_Mark",
        ["Radical"] = "Radical",
        ["Regional_Indicator"] = "Regional_Indicator", ["RI"] = "Regional_Indicator",
        ["Sentence_Terminal"] = "Sentence_Terminal", ["STerm"] = "Sentence_Terminal",
        ["Soft_Dotted"] = "Soft_Dotted", ["SD"] = "Soft_Dotted",
        ["Terminal_Punctuation"] = "Terminal_Punctuation", ["Term"] = "Terminal_Punctuation",
        ["Unified_Ideograph"] = "Unified_Ideograph", ["UIdeo"] = "Unified_Ideograph",
        ["Uppercase"] = "Uppercase", ["Upper"] = "Uppercase",
        ["Variation_Selector"] = "Variation_Selector", ["VS"] = "Variation_Selector",
        ["White_Space"] = "White_Space", ["space"] = "White_Space",
        ["XID_Continue"] = "XID_Continue", ["XIDC"] = "XID_Continue",
        ["XID_Start"] = "XID_Start", ["XIDS"] = "XID_Start",
    };

    /// <summary>
    /// The set of a property escape, before "\P" negation. ECMA-262 section 22.2.2.9, CharacterClassEscape :: p{ UnicodePropertyValueExpression }.
    /// Returns false with a reason when the value is not one this library knows. The parser has already checked
    /// General_Category values and binary property names, so that happens only for a Script or Script_Extensions value.
    /// </summary>
    public static bool TryGetProperty(string? propertyName, string propertyValue, out CodePointSet set, out string reason)
    {
        reason = string.Empty;
        set = CodePointSet.Empty;
        if (propertyName is null)
        {
            if (GeneralCategoryValues.TryGetValue(propertyValue, out UnicodeCategory[]? categories))
            {
                set = GeneralCategory(categories);
                return true;
            }

            if (BinaryPropertyCanonicalNames.TryGetValue(propertyValue, out string? canonical))
            {
                set = BinaryProperty(canonical);
                return true;
            }

            reason = $"\\p{{{propertyValue}}} is not a General_Category value or a binary property that ECMA-262 lists";
            return false;
        }

        if (propertyName is "General_Category" or "gc")
        {
            if (GeneralCategoryValues.TryGetValue(propertyValue, out UnicodeCategory[]? categories))
            {
                set = GeneralCategory(categories);
                return true;
            }

            reason = $"'{propertyValue}' is not a General_Category value that ECMA-262 lists";
            return false;
        }

        bool isExtensions = propertyName is "Script_Extensions" or "scx";
        if (!isExtensions && propertyName is not ("Script" or "sc"))
        {
            reason = $"'{propertyName}' is not a property name that ECMA-262 lists";
            return false;
        }

        if (!ScriptCanonicalNames.Value.TryGetValue(propertyValue, out string? scriptName))
        {
            reason = $"'{propertyValue}' is not a Script value in Unicode {UnicodeVersion}, the version this library uses. "
                + "ECMA-262 refuses a value it does not list; a value added in a later Unicode version is a limit of this library";
            return false;
        }

        set = Table((isExtensions ? "Script_Extensions:" : "Script:") + scriptName);
        return true;
    }

    /// <summary>
    /// The set closed under simple case folding: every code point whose Canonicalize value (ECMA-262 section 22.2.2.7.3,
    /// with the "i" and "u" flags: simple case folding from CaseFolding.txt) equals that of a member.
    /// A class matches a character in a case-insensitive scope exactly when the character is in this closure.
    /// </summary>
    public static CodePointSet CaseClose(CodePointSet set)
    {
        List<int> added = [];
        foreach (int[] equivalents in CaseFoldingClasses.Value.Values)
        {
            bool any = false;
            foreach (int codePoint in equivalents)
            {
                if (set.Contains(codePoint))
                {
                    any = true;
                    break;
                }
            }

            if (any)
            {
                foreach (int codePoint in equivalents)
                {
                    added.Add(codePoint);
                    added.Add(codePoint);
                }
            }
        }

        return added.Count == 0 ? set : set.Union(CodePointSet.FromRanges(added.ToArray()));
    }

    private static CodePointSet GeneralCategory(params UnicodeCategory[] categories)
    {
        CodePointSet result = CodePointSet.Empty;
        foreach (UnicodeCategory category in categories)
        {
            result = result.Union(GeneralCategorySets.Value[(int)category]);
        }

        return result;
    }

    private static CodePointSet BinaryProperty(string canonicalName)
    {
        return canonicalName switch
        {
            "ASCII" => CodePointSet.FromRange(0, 0x7F),
            "Any" => CodePointSet.All,
            "Assigned" => GeneralCategory(UnicodeCategory.OtherNotAssigned).Complement(),
            _ => Table("Binary:" + canonicalName),
        };
    }

    private static CodePointSet Table(string key)
    {
        int index = Array.IndexOf(EcmaScriptUnicodeTables.PropertyTableKeys, key);
        if (index < 0)
        {
            throw new InvalidOperationException($"The generated table EcmaScriptUnicodeTables has no entry '{key}'. Run tools/generate-regular-expression-tables.js again.");
        }

        ReadOnlySpan<int> starts = EcmaScriptUnicodeTables.PropertyTableStarts;
        return CodePointSet.FromRanges(EcmaScriptUnicodeTables.PropertyTableData[starts[index]..starts[index + 1]]);
    }

    private static CodePointSet[] ComputeGeneralCategorySets()
    {
        int categoryCount = (int)UnicodeCategory.OtherNotAssigned + 1;
        List<int>[] ranges = new List<int>[categoryCount];
        for (int index = 0; index < categoryCount; index++)
        {
            ranges[index] = [];
        }

        int start = 0;
        UnicodeCategory current = CharUnicodeInfo.GetUnicodeCategory(0);
        for (int codePoint = 1; codePoint <= CodePointSet.MaximumCodePoint + 1; codePoint++)
        {
            UnicodeCategory category = codePoint <= CodePointSet.MaximumCodePoint
                ? CharUnicodeInfo.GetUnicodeCategory(codePoint)
                : current + 1;
            if (category != current)
            {
                ranges[(int)current].Add(start);
                ranges[(int)current].Add(codePoint - 1);
                start = codePoint;
                current = category;
            }
        }

        CodePointSet[] result = new CodePointSet[categoryCount];
        for (int index = 0; index < categoryCount; index++)
        {
            result[index] = CodePointSet.FromRanges(ranges[index].ToArray());
        }

        return result;
    }

    private static Dictionary<int, int[]> ComputeCaseFoldingClasses()
    {
        Dictionary<int, List<int>> classes = [];
        ReadOnlySpan<int> folding = EcmaScriptUnicodeTables.SimpleCaseFolding;
        for (int index = 0; index + 1 < folding.Length; index += 2)
        {
            int folded = folding[index + 1];
            if (!classes.TryGetValue(folded, out List<int>? members))
            {
                members = [folded];
                classes[folded] = members;
            }

            members.Add(folding[index]);
        }

        Dictionary<int, int[]> result = [];
        foreach ((int folded, List<int> members) in classes)
        {
            result[folded] = members.ToArray();
        }

        return result;
    }

    private static Dictionary<string, string> ComputeScriptCanonicalNames()
    {
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        string[] aliases = EcmaScriptUnicodeTables.ScriptValueAliases;
        for (int index = 0; index + 1 < aliases.Length; index += 2)
        {
            result[aliases[index]] = aliases[index + 1];
        }

        return result;
    }

    private static Dictionary<string, UnicodeCategory[]> BuildGeneralCategoryValues()
    {
        UnicodeCategory[] letters =
        [
            UnicodeCategory.UppercaseLetter, UnicodeCategory.LowercaseLetter, UnicodeCategory.TitlecaseLetter,
            UnicodeCategory.ModifierLetter, UnicodeCategory.OtherLetter,
        ];
        UnicodeCategory[] casedLetters = [UnicodeCategory.UppercaseLetter, UnicodeCategory.LowercaseLetter, UnicodeCategory.TitlecaseLetter];
        UnicodeCategory[] marks = [UnicodeCategory.NonSpacingMark, UnicodeCategory.SpacingCombiningMark, UnicodeCategory.EnclosingMark];
        UnicodeCategory[] numbers = [UnicodeCategory.DecimalDigitNumber, UnicodeCategory.LetterNumber, UnicodeCategory.OtherNumber];
        UnicodeCategory[] punctuation =
        [
            UnicodeCategory.ConnectorPunctuation, UnicodeCategory.DashPunctuation, UnicodeCategory.OpenPunctuation,
            UnicodeCategory.ClosePunctuation, UnicodeCategory.InitialQuotePunctuation, UnicodeCategory.FinalQuotePunctuation,
            UnicodeCategory.OtherPunctuation,
        ];
        UnicodeCategory[] symbols = [UnicodeCategory.MathSymbol, UnicodeCategory.CurrencySymbol, UnicodeCategory.ModifierSymbol, UnicodeCategory.OtherSymbol];
        UnicodeCategory[] separators = [UnicodeCategory.SpaceSeparator, UnicodeCategory.LineSeparator, UnicodeCategory.ParagraphSeparator];
        UnicodeCategory[] others =
        [
            UnicodeCategory.Control, UnicodeCategory.Format, UnicodeCategory.Surrogate, UnicodeCategory.PrivateUse, UnicodeCategory.OtherNotAssigned,
        ];

        Dictionary<string, UnicodeCategory[]> values = new(StringComparer.Ordinal);
        void Add(UnicodeCategory[] categories, params string[] names)
        {
            foreach (string name in names)
            {
                values.Add(name, categories);
            }
        }

        Add(casedLetters, "Cased_Letter", "LC");
        Add([UnicodeCategory.ClosePunctuation], "Close_Punctuation", "Pe");
        Add([UnicodeCategory.ConnectorPunctuation], "Connector_Punctuation", "Pc");
        Add([UnicodeCategory.Control], "Control", "Cc", "cntrl");
        Add([UnicodeCategory.CurrencySymbol], "Currency_Symbol", "Sc");
        Add([UnicodeCategory.DashPunctuation], "Dash_Punctuation", "Pd");
        Add([UnicodeCategory.DecimalDigitNumber], "Decimal_Number", "Nd", "digit");
        Add([UnicodeCategory.EnclosingMark], "Enclosing_Mark", "Me");
        Add([UnicodeCategory.FinalQuotePunctuation], "Final_Punctuation", "Pf");
        Add([UnicodeCategory.Format], "Format", "Cf");
        Add([UnicodeCategory.InitialQuotePunctuation], "Initial_Punctuation", "Pi");
        Add(letters, "Letter", "L");
        Add([UnicodeCategory.LetterNumber], "Letter_Number", "Nl");
        Add([UnicodeCategory.LineSeparator], "Line_Separator", "Zl");
        Add([UnicodeCategory.LowercaseLetter], "Lowercase_Letter", "Ll");
        Add(marks, "Mark", "M", "Combining_Mark");
        Add([UnicodeCategory.MathSymbol], "Math_Symbol", "Sm");
        Add([UnicodeCategory.ModifierLetter], "Modifier_Letter", "Lm");
        Add([UnicodeCategory.ModifierSymbol], "Modifier_Symbol", "Sk");
        Add([UnicodeCategory.NonSpacingMark], "Nonspacing_Mark", "Mn");
        Add(numbers, "Number", "N");
        Add([UnicodeCategory.OpenPunctuation], "Open_Punctuation", "Ps");
        Add(others, "Other", "C");
        Add([UnicodeCategory.OtherLetter], "Other_Letter", "Lo");
        Add([UnicodeCategory.OtherNumber], "Other_Number", "No");
        Add([UnicodeCategory.OtherPunctuation], "Other_Punctuation", "Po");
        Add([UnicodeCategory.OtherSymbol], "Other_Symbol", "So");
        Add([UnicodeCategory.ParagraphSeparator], "Paragraph_Separator", "Zp");
        Add([UnicodeCategory.PrivateUse], "Private_Use", "Co");
        Add(punctuation, "Punctuation", "P", "punct");
        Add(separators, "Separator", "Z");
        Add([UnicodeCategory.SpaceSeparator], "Space_Separator", "Zs");
        Add([UnicodeCategory.SpacingCombiningMark], "Spacing_Mark", "Mc");
        Add([UnicodeCategory.Surrogate], "Surrogate", "Cs");
        Add(symbols, "Symbol", "S");
        Add([UnicodeCategory.TitlecaseLetter], "Titlecase_Letter", "Lt");
        Add([UnicodeCategory.OtherNotAssigned], "Unassigned", "Cn");
        Add([UnicodeCategory.UppercaseLetter], "Uppercase_Letter", "Lu");
        return values;
    }
}
