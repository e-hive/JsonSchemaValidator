using System.Text.Json;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// Regular expressions in "pattern", in the names of "patternProperties" and in "format": "regex", through the public
/// API only. Section 6.4 of the 2020-12 Core page asks for the ECMA-262 dialect with Unicode support, so each
/// expected result is that of ECMA-262 (the 2025 edition) for new RegExp(pattern, "u"). Section 6.4 of the 2020-12
/// Validation page and section 4.3 of the draft-07 Validation page say a pattern is not anchored.
/// Each row of a matching test is checked two ways: "pattern" is valid exactly when the pattern matches, and
/// "patternProperties" with a false schema is not valid exactly when the pattern matches the property name.
/// </summary>
public class RegularExpressionTests
{
    private const string Base = "https://example.com/schema.json";

    private static readonly Uri SchemaUri = new(Base);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string PatternSchema(string pattern)
    {
        return "{ \"pattern\": " + JsonSerializer.Serialize(pattern) + " }";
    }

    private static string PatternPropertiesSchema(string pattern)
    {
        return "{ \"patternProperties\": { " + JsonSerializer.Serialize(pattern) + ": false } }";
    }

    private static EvaluationResult Evaluate(string schemaText, string instanceJson, bool assertFormat = false)
    {
        Validator validator = new(new ValidatorOptions { AssertFormat = assertFormat });
        validator.AddSchema(SchemaUri, schemaText);
        return validator.Evaluate(SchemaUri, Parse(instanceJson));
    }

    private static void AssertMatch(string pattern, string input, bool matches)
    {
        string inputJson = JsonSerializer.Serialize(input);

        EvaluationResult patternResult = Evaluate(PatternSchema(pattern), inputJson);
        Assert.Equal(matches, patternResult.Valid);
        if (!matches)
        {
            Assert.Contains(patternResult.Errors, unit => unit.KeywordLocation == "/pattern" && unit.InstanceLocation == "");
        }

        EvaluationResult propertiesResult = Evaluate(PatternPropertiesSchema(pattern), "{ " + inputJson + ": 1 }");
        Assert.Equal(!matches, propertiesResult.Valid);
    }

    // Not anchored.

    [Theory]
    [InlineData("b", "abc", true)]
    [InlineData("b", "b", true)]
    [InlineData("b", "xyz", false)]
    [InlineData("bc", "abcd", true)]
    public void A_pattern_matches_anywhere_in_the_string(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // ^ and $ with no multiline flag match only at the start and the end of the input. ECMA-262 22.2.2.6, Assertion.
    [Theory]
    [InlineData("^abc$", "abc", true)]
    [InlineData("^abc$", "abc\n", false)]
    [InlineData("^abc$", "\nabc", false)]
    [InlineData("^abc$", "xabc", false)]
    [InlineData("^abc$", "abcx", false)]
    [InlineData("abc$", "abc\n", false)]
    [InlineData("^a", "b\na", false)]
    public void Start_and_end_assertions_match_only_at_the_ends_of_the_string(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // \d is [0-9] only (ECMA-262 22.2.2.9, CharacterClassEscape :: d).
    [Theory]
    [InlineData(@"^\d$", "5", true)]
    [InlineData(@"^\d$", "\u0663", false)]
    [InlineData(@"^\d$", "\uFF15", false)]
    [InlineData(@"^\D$", "\u0663", true)]
    public void Digit_escape_is_ascii_digits_only(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // \w is WordCharacters, which with no ignore-case flag is the 63 ASCII characters [A-Za-z0-9_].
    [Theory]
    [InlineData(@"^\w$", "a", true)]
    [InlineData(@"^\w$", "Z", true)]
    [InlineData(@"^\w$", "0", true)]
    [InlineData(@"^\w$", "_", true)]
    [InlineData(@"^\w$", "\u00E9", false)]
    [InlineData(@"^\w$", "\u00DF", false)]
    [InlineData(@"^\w$", "\u212A", false)]
    [InlineData(@"^\w$", "-", false)]
    public void Word_escape_is_ascii_word_characters_only(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // \s is the WhiteSpace and LineTerminator productions (ECMA-262 12.2 and 12.3): TAB, VT, FF, ZWNBSP (U+FEFF),
    // every code point of category Zs, LF, CR, LS (U+2028) and PS (U+2029). U+200B, U+180E and U+0085 are not in it.
    [Theory]
    [InlineData(" ", true)]
    [InlineData("\t", true)]
    [InlineData("\u000B", true)]
    [InlineData("\u000C", true)]
    [InlineData("\n", true)]
    [InlineData("\r", true)]
    [InlineData("\u00A0", true)]
    [InlineData("\u1680", true)]
    [InlineData("\u2000", true)]
    [InlineData("\u202F", true)]
    [InlineData("\u3000", true)]
    [InlineData("\uFEFF", true)]
    [InlineData("\u2028", true)]
    [InlineData("\u2029", true)]
    [InlineData("\u200B", false)]
    [InlineData("\u180E", false)]
    [InlineData("\u0085", false)]
    [InlineData("a", false)]
    public void White_space_escape_is_the_ecmascript_set(string input, bool matches)
    {
        AssertMatch(@"^\s$", input, matches);
    }

    // \b is a boundary between a character of \w and one that is not, so a letter outside ASCII is not a word
    // character there.
    [Theory]
    [InlineData(@"\bcat\b", "a cat here", true)]
    [InlineData(@"\bcat\b", "cat", true)]
    [InlineData(@"\bcat\b", "concatenate", false)]
    [InlineData(@"\bcat\b", "\u00E9cat", true)]
    [InlineData(@"\Bcat", "\u00E9cat", false)]
    public void Word_boundary_uses_ascii_word_characters(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // . matches any code point but the four line terminators (ECMA-262 22.2.2.7, Atom :: .), and in Unicode mode the
    // input is a list of code points (22.2.2, "Input").
    [Theory]
    [InlineData("^.$", "a", true)]
    [InlineData("^.$", "\n", false)]
    [InlineData("^.$", "\r", false)]
    [InlineData("^.$", "\u2028", false)]
    [InlineData("^.$", "\u2029", false)]
    [InlineData("^.$", "\u0085", true)]
    [InlineData("^.$", "\U0001F600", true)]
    [InlineData("^..$", "\U0001F600", false)]
    [InlineData("^.{2}$", "\U0001F600\U0001F600", true)]
    public void Dot_matches_one_code_point_that_is_not_a_line_terminator(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // Code points above U+FFFF.
    [Theory]
    [InlineData("^\U0001F600$", "\U0001F600", true)]
    [InlineData("^\U0001F600$", "\U0001F601", false)]
    [InlineData(@"^\u{1F600}$", "\U0001F600", true)]
    [InlineData(@"^\u{1F600}$", "\U0001F601", false)]
    [InlineData(@"^\uD83D\uDE00$", "\U0001F600", true)]
    [InlineData(@"^\uD83D\uDE00{2}$", "\U0001F600\U0001F600", true)]
    [InlineData(@"^\uD83D\uDE00{2}$", "\U0001F600", false)]
    [InlineData("^[\U0001F600\U0001F601]$", "\U0001F601", true)]
    [InlineData("^[\U0001F600\U0001F601]$", "\U0001F602", false)]
    [InlineData(@"^[\u{1F600}-\u{1F64F}]$", "\U0001F620", true)]
    [InlineData(@"^[\uD000-\u{1F64F}]$", "\U0001F600", true)]
    [InlineData(@"^[\uD000-\u{1F64F}]$", "\uE000", true)]
    [InlineData(@"^[\uD000-\u{1F64F}]$", "\uD000", true)]
    [InlineData(@"^[\uD000-\u{1F64F}]$", "\uCFFF", false)]
    [InlineData(@"^[\uD000-\u{1F64F}]$", "\U0001F650", false)]
    [InlineData("^[^a]$", "\U0001F600", true)]
    [InlineData("^[^\U0001F600]$", "\U0001F600", false)]
    [InlineData("^[^\U0001F600]$", "\U0001F601", true)]
    [InlineData("^\U0001F600{2}$", "\U0001F600\U0001F600", true)]
    [InlineData("^\U0001F600{2}$", "\U0001F600", false)]
    [InlineData("^\U0001F600+$", "\U0001F600\U0001F600\U0001F600", true)]
    public void A_code_point_above_ffff_is_one_character(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // Unicode property escapes, ECMA-262 22.2.2.9 and table 67, 68 and 69.
    [Theory]
    [InlineData(@"^\p{Letter}+$", "ab\u03A9", true)]
    [InlineData(@"^\p{Letter}+$", "1", false)]
    [InlineData(@"^\p{L}$", "\u00E9", true)]
    [InlineData(@"^\p{L}$", "1", false)]
    [InlineData(@"^\p{Lu}$", "A", true)]
    [InlineData(@"^\p{Lu}$", "\u03A9", true)]
    [InlineData(@"^\p{Lu}$", "\U0001D400", true)]
    [InlineData(@"^\p{Lu}$", "a", false)]
    [InlineData(@"^\p{Script=Greek}+$", "\u03B1\u03B2", true)]
    [InlineData(@"^\p{Script=Greek}+$", "abc", false)]
    [InlineData(@"^\p{sc=Latin}+$", "abc", true)]
    [InlineData(@"^\p{sc=Latin}+$", "\u03B1", false)]
    [InlineData(@"^\p{Alphabetic}$", "a", true)]
    [InlineData(@"^\p{Alphabetic}$", "1", false)]
    [InlineData(@"^\P{L}$", "1", true)]
    [InlineData(@"^\P{L}$", "a", false)]
    [InlineData(@"^\P{L}$", "\U0001F600", true)]
    [InlineData(@"^[\p{Lu}\d]+$", "A1B2", true)]
    [InlineData(@"^[\p{Lu}\d]+$", "A1b2", false)]
    public void Unicode_property_escapes_match_their_property(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // Groups, backreferences, lookaround, lazy quantifiers and modifiers (ECMA-262 2025 added (?i:...)).
    [Theory]
    [InlineData(@"^(?<x>a|b)\k<x>$", "aa", true)]
    [InlineData(@"^(?<x>a|b)\k<x>$", "ab", false)]
    [InlineData(@"^(a|b)\1$", "bb", true)]
    [InlineData(@"^(a|b)\1$", "ba", false)]
    [InlineData("^a(?=b)", "ab", true)]
    [InlineData("^a(?=b)", "ac", false)]
    [InlineData("^a(?!b)", "ac", true)]
    [InlineData("^a(?!b)", "ab", false)]
    [InlineData("(?<=x)y", "xy", true)]
    [InlineData("(?<=x)y", "zy", false)]
    [InlineData("(?<!x)y", "zy", true)]
    [InlineData("(?<!x)y", "xy", false)]
    [InlineData("^a+?b$", "aaab", true)]
    [InlineData("^a*?$", "aaa", true)]
    [InlineData("^(?i:ab)c$", "ABc", true)]
    [InlineData("^(?i:ab)c$", "abC", false)]
    [InlineData("^(?i:ab)c$", "aBc", true)]
    [InlineData(@"^[\-]$", "-", true)]
    public void Groups_backreferences_lookaround_lazy_quantifiers_and_modifiers(string pattern, string input, bool matches)
    {
        AssertMatch(pattern, input, matches);
    }

    // Patterns that are not valid in Unicode mode. Each is an early error or a syntax error of ECMA-262 22.2.1 with
    // the u flag. Evaluate throws InvalidSchemaException for a pattern, or a name in patternProperties, that is not a
    // regular expression the library can use.
    public static TheoryData<string> PatternsNotValidInUnicodeMode => new()
    {
        "{",
        "a{",
        @"\a",
        "(?i)",
        @"\-",
        "(a",
        @"\8",
        @"(?<a>x)\k<b>",
        @"\k<b>",
        @"\p{NotAProperty}",
        "a**",
        "[b-a]",
    };

    [Theory]
    [MemberData(nameof(PatternsNotValidInUnicodeMode))]
    public void A_pattern_not_valid_in_unicode_mode_is_refused(string pattern)
    {
        foreach (string instanceJson in new[] { "\"x\"", "1" })
        {
            Validator validator = new();
            validator.AddSchema(SchemaUri, PatternSchema(pattern));
            Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse(instanceJson)));
        }
    }

    [Theory]
    [MemberData(nameof(PatternsNotValidInUnicodeMode))]
    public void A_pattern_properties_name_not_valid_in_unicode_mode_is_refused(string pattern)
    {
        foreach (string instanceJson in new[] { "{ \"x\": 1 }", "1" })
        {
            Validator validator = new();
            validator.AddSchema(SchemaUri, PatternPropertiesSchema(pattern));
            Assert.Throws<InvalidSchemaException>(() => validator.Evaluate(SchemaUri, Parse(instanceJson)));
        }
    }

    // format "regex": "A regular expression, which SHOULD be valid according to the ECMA-262 regular expression
    // dialect" (2020-12 Validation 7.3.8). With AssertFormat on, only the syntax is checked.
    [Theory]
    [MemberData(nameof(PatternsNotValidInUnicodeMode))]
    public void Format_regex_refuses_a_pattern_not_valid_in_unicode_mode(string pattern)
    {
        EvaluationResult result = Evaluate("""{ "format": "regex" }""", JsonSerializer.Serialize(pattern), assertFormat: true);

        Assert.False(result.Valid);
        Assert.Contains(result.Errors, unit => unit.KeywordLocation == "/format" && unit.InstanceLocation == "");
    }

    [Theory]
    [InlineData(@"^\p{L}+$")]
    [InlineData(@"\u{1F600}")]
    [InlineData("(?i:a)")]
    [InlineData(@"[\-]")]
    [InlineData(@"(?<x>a)\k<x>")]
    [InlineData("(?<=a)b")]
    [InlineData(@"\1(a)")]
    [InlineData("")]
    public void Format_regex_accepts_a_pattern_valid_in_unicode_mode(string pattern)
    {
        Assert.True(Evaluate("""{ "format": "regex" }""", JsonSerializer.Serialize(pattern), assertFormat: true).Valid);
    }

    // A pattern that backtracks for a very long time must end. The evaluation runs in a child process with a time
    // limit (IsolatedEvaluation, 60 seconds). The answer "valid" would be wrong, because (a+)+$ cannot match a string
    // that ends in "!". An exception is accepted, and its type is not asserted.
    [Fact]
    public void A_pattern_that_backtracks_for_a_long_time_ends()
    {
        string instanceJson = JsonSerializer.Serialize(new string('a', 40) + "!");

        IsolatedOutcome outcome = IsolatedEvaluation.Run([ (Base, PatternSchema("(a+)+$")) ], Base, instanceJson);

        Assert.NotEqual(IsolatedOutcomeKind.Valid, outcome.Kind);
    }

    // An instance string that holds half of a surrogate pair. In ECMA-262 such a string is a list of UTF-16 code
    // units, and in Unicode mode a lone surrogate is one code point (CodePointAt, 11.1.4), so "." matches it.
    [Theory]
    [InlineData("^.$", true)]
    [InlineData("a", false)]
    [InlineData("^[^a]$", true)]
    [InlineData(@"^\uD800$", true)]
    public void An_instance_with_half_of_a_surrogate_pair_does_not_throw(string pattern, bool matches)
    {
        const string instanceJson = "\"\\uD800\"";

        EvaluationResult result = Evaluate(PatternSchema(pattern), instanceJson);

        Assert.Equal(matches, result.Valid);
    }

    [Fact]
    public void A_property_name_with_half_of_a_surrogate_pair_does_not_throw()
    {
        EvaluationResult result = Evaluate(PatternPropertiesSchema("^.$"), "{ \"\\uDC00\": 1 }");

        Assert.False(result.Valid);
    }

    /// <summary>
    /// A JSON string with every UTF-16 code unit written as an escape, because JsonSerializer replaces a lone surrogate.
    /// </summary>
    private static string EscapedJsonString(string text)
    {
        return "\"" + string.Concat(text.Select(codeUnit => $"\\u{(int)codeUnit:X4}")) + "\"";
    }

    private static void AssertMatchOfAnyText(string pattern, string input, bool matches)
    {
        string inputJson = EscapedJsonString(input);

        Assert.Equal(matches, Evaluate(PatternSchema(pattern), inputJson).Valid);
        Assert.Equal(!matches, Evaluate(PatternPropertiesSchema(pattern), "{ " + inputJson + ": 1 }").Valid);
    }

    // A long string that does not match. A search that goes through the alternatives of "." or "\S" one by one from every
    // start position reaches the time limit of a match, and Evaluate throws.
    [Theory]
    [InlineData(".*foo")]
    [InlineData(@"\S+@\S+")]
    public void A_long_string_that_does_not_match_is_not_valid_and_does_not_throw(string pattern)
    {
        AssertMatch(pattern, new string('a', 10_000), false);
    }

    // The same pattern against a text, against the text with U+1F600 at its end, and against the text with a lone surrogate
    // at its end. In Unicode mode the input is a list of code points (ECMA-262 22.2.7.2, RegExpBuiltinExec), so U+1F600 is
    // one character and a lone surrogate is one character. Neither is a line terminator, white space, a digit, a word
    // character or a letter: U+1F600 has the General_Category So, and a surrogate has Cs.
    [Theory]
    // "." is one code point, so the added character makes one more. ECMA-262 22.2.2.7, Atom :: ".".
    [InlineData("^.{3}$", "abc", true, false, false)]
    [InlineData("^.{4}$", "abc", false, true, true)]
    [InlineData("^.+$", "a\nb", false, false, false)]
    // The added character is in \S, \D and \W. ECMA-262 22.2.2.9, CharacterClassEscape.
    [InlineData(@"^\S{4}$", "abc", false, true, true)]
    [InlineData(@"\S$", "abc ", false, true, true)]
    [InlineData(@"\D", "123", false, true, true)]
    [InlineData(@"^\D{2}$", "a", false, true, true)]
    [InlineData(@"\W", "abc", false, true, true)]
    [InlineData(@"^\w+$", "abc", true, false, false)]
    // The added character is in a negated class that does not name it. ECMA-262 22.2.2.8, CharacterClass.
    [InlineData("[^a-c]", "abc", false, true, true)]
    [InlineData("^[^a]{2}$", "b", false, true, true)]
    // The added character is not a letter. ECMA-262 22.2.2.9, UnicodePropertyValueExpression.
    [InlineData(@"^\p{L}+$", "a\u00E9", true, false, false)]
    [InlineData(@"\P{L}", "a\u00E9", false, true, true)]
    // A lookbehind sees whole code points. ECMA-262 22.2.2.4, Assertion :: (?<= and (?<!.
    [InlineData("(?<=^.{2}).$", "ab", false, true, true)]
    [InlineData("(?<=^[^b])b", "ab", true, true, true)]
    [InlineData("(?<!a)$", "a", false, true, true)]
    // A lazy quantifier changes which match is found, not whether there is one. ECMA-262 22.2.2.3.
    [InlineData("^.{1,2}?$", "ab", true, false, false)]
    [InlineData("^a.+?$", "a", false, true, true)]
    // With IgnoreCase U+212A, the Kelvin sign, folds to "k". The added character folds to itself. ECMA-262 22.2.2.7.3, Canonicalize.
    [InlineData("^(?i:[^k])+$", "a\u212A", false, false, false)]
    [InlineData("^(?i:[^k])+$", "aB", true, true, true)]
    [InlineData("^(?i:k).$", "\u212A", false, true, true)]
    // A backreference reads the text of its group. ECMA-262 22.2.2.7.2, BackreferenceMatcher.
    [InlineData(@"^(.)\1$", "aa", true, false, false)]
    [InlineData(@"^(.)\1.$", "aa", false, true, true)]
    public void A_pattern_follows_ecma_262_with_and_without_a_surrogate_in_the_text(
        string pattern,
        string text,
        bool matchesText,
        bool matchesWithEmoji,
        bool matchesWithLoneSurrogate)
    {
        AssertMatchOfAnyText(pattern, text, matchesText);
        AssertMatchOfAnyText(pattern, text + "\U0001F600", matchesWithEmoji);
        AssertMatchOfAnyText(pattern, text + "\uD83D", matchesWithLoneSurrogate);
        AssertMatchOfAnyText(pattern, text + "\uDE00", matchesWithLoneSurrogate);
    }

    // The body of each negative lookaround can match the empty string, so the lookaround fails at every position and the
    // pattern matches nothing. ECMA-262 22.2.2.4, Assertion :: (?! and (?<!. The .NET 10 engine can lose the empty
    // alternative when the other one is a loop over a single .NET class, so these patterns must not be translated to one.
    [Theory]
    [InlineData("(?!(?:[^a]?[^a]+|)+)a", "a")]
    [InlineData("(?!(?:.{0,2}.+|){2})", "\n")]
    [InlineData(@"(?<!(?:\S?\S+|)+)a", " a")]
    [InlineData(@"(?<!(?:\u{1F600}?\u{1F600}+|)+)a", "a")]
    public void A_negative_lookaround_whose_body_can_be_empty_never_matches(string pattern, string text)
    {
        AssertMatchOfAnyText(pattern, text, false);
        AssertMatchOfAnyText(pattern, text + "\U0001F600", false);
    }

    // One validator keeps its regular expression from one call to the next, so the text of one call must not change the
    // answer for the next. "^[^a]{2}$" matches two code points that are not "a".
    private static readonly (string InstanceJson, bool Matches)[] TextsForOneValidator =
    [
        ("\"bc\"", true),
        (EscapedJsonString("b\U0001F600"), true),
        ("\"b\"", false),
        (EscapedJsonString("\U0001F600"), false),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void One_validator_answers_for_texts_with_and_without_a_surrogate_in_either_order(bool reverse)
    {
        Validator validator = new();
        validator.AddSchema(SchemaUri, PatternSchema("^[^a]{2}$"));

        foreach ((string instanceJson, bool matches) in reverse ? TextsForOneValidator.Reverse() : TextsForOneValidator)
        {
            Assert.Equal(matches, validator.Evaluate(SchemaUri, Parse(instanceJson)).Valid);
        }
    }

    // Both threads start together on a new validator each round, one of them in the reverse order, so that a first text
    // with a surrogate meets a text without one. A validator can be used by several threads after its first call, so the
    // first call comes before the threads. Its instance is a number, which no pattern is matched against.
    [Fact]
    public async Task One_validator_answers_for_texts_with_and_without_a_surrogate_on_two_threads_at_once()
    {
        for (int round = 0; round < 50; round++)
        {
            Validator validator = new();
            validator.AddSchema(SchemaUri, PatternSchema("^[^a]{2}$"));
            Assert.True(validator.Evaluate(SchemaUri, Parse("1")).Valid);
            using Barrier start = new(2);

            bool[] EvaluateAll(IEnumerable<(string InstanceJson, bool Matches)> texts)
            {
                JsonElement[] instances = texts.Select(text => Parse(text.InstanceJson)).ToArray();
                start.SignalAndWait();
                return instances.Select(instance => validator.Evaluate(SchemaUri, instance).Valid).ToArray();
            }

            Task<bool[]> forward = Task.Factory.StartNew(
                () => EvaluateAll(TextsForOneValidator), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Task<bool[]> backward = Task.Factory.StartNew(
                () => EvaluateAll(TextsForOneValidator.Reverse()), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            Assert.Equal(TextsForOneValidator.Select(text => text.Matches), await forward);
            Assert.Equal(TextsForOneValidator.Reverse().Select(text => text.Matches), await backward);
        }
    }

    // A choice of sets, single characters and longer alternatives, against a text without a surrogate and against the same text
    // with U+1F600 at its end. The answer is worked out from the sets of ECMA-262 22.2.2.9 and checked with Node 24.
    // Three or more neighbouring alternatives that are one class each meet a fault of .NET. See
    // Dotnet_still_merges_a_choice_of_classes_wrongly below.
    [Theory]
    [InlineData(@"^(.|\s|\n)*$", "a\nb", true, true)]
    [InlineData(@"^(\w|\W|_)+$", "a_b", true, true)]
    [InlineData(@"^(.|\n)*$", "a\nb", true, true)]
    [InlineData(@"^[\s\S]*$", "a\nb", true, true)]
    [InlineData(@"^(\S|\s|\n)+$", "a\n", true, true)]
    [InlineData(@"^(\s|\S|\d)+$", "a1", true, true)]
    [InlineData(@"^(?!(?:\s|\S|<)*$)", "a<b", false, false)]
    // These sets do not hold U+1F600.
    [InlineData(@"^(?:[\uE000-\uFFFF]|[\0-a]|\S)$", "a", true, false)]
    [InlineData(@"^(?:[\0-a]|[c-\uFFFF]|b)+$", "ab", true, false)]
    [InlineData(@"^(?:[b-\uFFFE]|[\0-a]|\uFFFF)+$", "a\uFFFF", true, false)]
    // The choice appears when the common "x" is taken out, and through a nested group.
    [InlineData(@"^(?:x\w|x\W|x_)+$", "x_", true, false)]
    [InlineData(@"^(?:\W|(?:\w|_))+$", "a_", true, true)]
    // Neighbours with different IgnoreCase. U+212A folds to "k", so (?i:k) matches it, and (?i:[^k]) and "k" do not.
    [InlineData("^(?:(?i:k)|[^k]|K)+$", "\u212AK", true, true)]
    [InlineData("^(?:(?i:[^k])|k)+$", "a\u212A", false, false)]
    // A set that holds U+1F600, and an alternative that is longer than one character.
    [InlineData("^(?:[a\U0001F600]|b|\\n)+$", "ab\n", true, true)]
    [InlineData("^(?:a|[^ab]|bc)+$", "abc", true, true)]
    public void A_choice_of_sets_matches_what_any_of_them_matches(string pattern, string text, bool matchesText, bool matchesWithEmoji)
    {
        AssertMatchOfAnyText(pattern, text, matchesText);
        AssertMatchOfAnyText(pattern, text + "\U0001F600", matchesWithEmoji);
    }

    // This test is about .NET and not about this library. "b" is one of the three alternatives, so the right answer is true, and .NET 10
    // answers false. A failure here is good news: .NET has corrected the fault. Then remove this test, and the rule in
    // EcmaScriptRegularExpressionTranslator.AppendClass that writes a set with U+FFFE or U+FFFF as a negated class.
    [Theory]
    [InlineData(@"[\u0000-a]|[c-\uFFFF]|b", "b")]
    [InlineData(@"x[\u0000-a]|x[c-\uFFFF]|xb", "xb")]
    public void Dotnet_still_merges_a_choice_of_classes_wrongly(string dotnetPattern, string text)
    {
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(dotnetPattern), text);
    }

    // Each of these matches only the empty string, at every position. In a choice inside a quantifier .NET 10 can lose it.
    public static TheoryData<string> AlternativesThatAreEmpty =>
    [
        "", "()", "(?<empty>)", "(?:)", "(?=)", "(?:()|)", "(b){0}", "(b){0,0}", "b{0}", "(?:)?", "(?:)*", "(?:){1}", "(?:){0,2}",
        "(?:^)?", @"(?:\b)*", "(?:(?:()))", "(?:(?=)()){2}",
    ];

    // One of the two iterations can match the whole text and the other the empty string (ECMA-262 22.2.2.3.1, RepeatMatcher), so an
    // anchored pattern matches exactly a text whose characters are all in its set, and also the empty text.
    [Theory]
    [MemberData(nameof(AlternativesThatAreEmpty))]
    public void A_repeated_choice_keeps_its_empty_alternative(string empty)
    {
        AssertMatchOfAnyText($"^(?:.?.+|{empty}){{2}}$", "", true);
        AssertMatchOfAnyText($"^(?:.?.+|{empty}){{2}}$", "a", true);
        AssertMatchOfAnyText($"^(?:.?.+|{empty}){{2}}$", "a\U0001F600", true);

        AssertMatchOfAnyText($"^(?:[a\U0001F600]+|{empty}){{2}}$", "", true);
        AssertMatchOfAnyText($"^(?:[a\U0001F600]+|{empty}){{2}}$", "a", true);
        AssertMatchOfAnyText($"^(?:[a\U0001F600]+|{empty}){{2}}$", "ab", false);
        AssertMatchOfAnyText($"^(?:[a\U0001F600]+|{empty}){{2}}$", "a\U0001F600", true);
        AssertMatchOfAnyText($"(?:[a\U0001F600]+|{empty}){{2}}", "a", true);

        AssertMatchOfAnyText($"^(?:a+|{empty}){{2}}$", "", true);
        AssertMatchOfAnyText($"^(?:a+|{empty}){{2}}$", "a", true);
        AssertMatchOfAnyText($"^(?:a+|{empty}){{2}}$", "a\U0001F600", false);

        // The choice beside a term that matches nothing.
        AssertMatchOfAnyText($"^(?:b{{0}}(?:a+|{empty})){{2}}$", "", true);
        AssertMatchOfAnyText($"^(?:b{{0}}(?:a+|{empty})){{2}}$", "a", true);
        AssertMatchOfAnyText($"^(?:b{{0}}(?:a+|{empty})){{2}}$", "a\U0001F600", false);
    }

    // Eight threads start together, each with a text that has a surrogate. In the first test the pattern is new in each round. In the
    // second it is the pattern "^[^#]*#?$" of a built-in meta-schema, which every validator of the process shares.
    private static async Task AssertSameAnswerOnManyThreads(Validator validator, Uri schemaUri, (string InstanceJson, bool Matches)[] texts)
    {
        const int threadCount = 8;
        using Barrier start = new(threadCount);
        Task<bool>[] tasks = Enumerable.Range(0, threadCount).Select(index => Task.Factory.StartNew(
            () =>
            {
                JsonElement instance = Parse(texts[index % texts.Length].InstanceJson);
                start.SignalAndWait();
                return validator.Evaluate(schemaUri, instance).Valid;
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();

        bool[] answers = await Task.WhenAll(tasks);
        Assert.Equal(Enumerable.Range(0, threadCount).Select(index => texts[index % texts.Length].Matches), answers);
    }

    [Fact]
    public async Task Many_threads_match_a_first_text_with_a_surrogate_at_once()
    {
        for (int round = 0; round < 25; round++)
        {
            Validator validator = new();
            validator.AddSchema(SchemaUri, PatternSchema("^[^a]{2}$"));
            Assert.True(validator.Evaluate(SchemaUri, Parse("1")).Valid);
            await AssertSameAnswerOnManyThreads(
                validator, SchemaUri, [ (EscapedJsonString("b\U0001F600"), true), (EscapedJsonString("a\U0001F600"), false) ]);
        }
    }

    [Fact]
    public async Task Many_threads_match_a_text_with_a_surrogate_against_a_built_in_meta_schema_at_once()
    {
        Uri idSchema = new("https://json-schema.org/draft/2020-12/meta/core#/properties/$id");
        Validator validator = new();
        Assert.True(validator.Evaluate(idSchema, Parse("\"a\"")).Valid);
        await AssertSameAnswerOnManyThreads(
            validator, idSchema, [ (EscapedJsonString("\U0001F600"), true), (EscapedJsonString("#\U0001F600"), false) ]);
    }
}
