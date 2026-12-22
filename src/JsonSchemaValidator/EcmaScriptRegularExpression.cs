using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace JsonSchemaValidator;

/// <summary>
/// A regular expression from a schema, translated to .NET, whose <see cref="IsMatch"/> answers as
/// ECMA-262 RegExp.prototype.test answers with the "u" flag and no other flag (JSON Schema Core 2020-12 section 6.4).
/// The pattern is read in Unicode mode only. A pattern that is not valid in Unicode mode is refused.
/// A valid pattern that .NET cannot express through this translation is refused with a message that says it is a limit of this library.
/// Most patterns have two translations. The full one is right for every text. The shorter one is right only for a text that has
/// no surrogate, and .NET matches it much faster, because each set of characters in it is one .NET class.
/// An instance can be used by several threads at once.
/// </summary>
internal sealed class EcmaScriptRegularExpression
{
    /// <summary>
    /// The longest .NET pattern the translation may produce. A longer one is refused as a limit of this library.
    /// Every construct of the source becomes a bounded piece of .NET pattern; a property escape such as \p{L} is the largest piece.
    /// The limit stops a schema with many such escapes from making a .NET pattern of hundreds of megabytes.
    /// </summary>
    internal const int MaximumTranslatedLength = 4_000_000;

    /// <summary>
    /// The match timeout of every pattern. A schema can come from an untrusted source,
    /// and a pattern such as (.+)+x can take exponential time on the backtracking engine.
    /// IsMatch throws RegexMatchTimeoutException when one call takes longer.
    /// </summary>
    internal static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private readonly string fullPattern;

    // Null when the full translation is used for every text.
    private readonly Regex? regexForTextWithoutSurrogates;

    // Null until a text needs it. A pattern of a built-in meta-schema is shared by every thread, so the field is read with Volatile.Read
    // and set once with Interlocked.CompareExchange. A thread then sees either null or a complete Regex. Threads that need it at the same
    // moment can each make one. The first one stored is kept, and every thread uses that one.
    private Regex? fullRegex;

    private EcmaScriptRegularExpression(string fullPattern, Regex? fullRegex, Regex? regexForTextWithoutSurrogates)
    {
        this.fullPattern = fullPattern;
        this.fullRegex = fullRegex;
        this.regexForTextWithoutSurrogates = regexForTextWithoutSurrogates;
    }

    /// <summary>
    /// Translates a pattern from a schema and makes the .NET regular expression that its first match is likely to need.
    /// Every pattern runs on the backtracking engine with <see cref="MatchTimeout"/>. RegexOptions.NonBacktracking is not used,
    /// although its matching time is linear: in .NET 10 it answers wrongly for some translated patterns. For example the translation
    /// of \p{L}|\n does not match the string "\n" with NonBacktracking, and does with the backtracking engine.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The pattern is not valid ECMA-262 with the "u" flag, or this library cannot express it in .NET. The message says which.
    /// </exception>
    public static EcmaScriptRegularExpression Create(string pattern)
    {
        EcmaScriptRegularExpressionTranslator.Translation translation = EcmaScriptRegularExpressionTranslator.Translate(pattern);

        // The .NET 10 interpreter can throw IndexOutOfRangeException from IsMatch for some patterns with backreferences,
        // for example (?=((?:\1|)+?(S)))\2A on the input "S\u00E9S\u0660". The compiled engine gives the answer.
        // So a pattern with a backreference is compiled; every other pattern is interpreted, which is cheaper to construct.
        if (translation.HasBackreference)
        {
            Regex compiledRegex = CreateRegex(translation.FullPattern, RegexOptions.CultureInvariant | RegexOptions.Compiled);
            return new EcmaScriptRegularExpression(translation.FullPattern, compiledRegex, null);
        }

        if (translation.PatternForTextWithoutSurrogates is null)
        {
            return new EcmaScriptRegularExpression(translation.FullPattern, CreateRegex(translation.FullPattern, RegexOptions.CultureInvariant), null);
        }

        // The two translations have the same groups and the same quantifiers, so a pattern .NET refuses is refused here, although
        // the full one is not made yet. For a few patterns with several empty groups .NET builds the shorter one and throws for the
        // full one, and then that exception comes at the first text with a surrogate. This is a known limit of the library.
        return new EcmaScriptRegularExpression(
            translation.FullPattern,
            null,
            CreateRegex(translation.PatternForTextWithoutSurrogates, RegexOptions.CultureInvariant));
    }

    /// <summary>
    /// Whether the pattern matches somewhere in the text.
    /// </summary>
    /// <exception cref="RegexMatchTimeoutException">The match took longer than <see cref="MatchTimeout"/>.</exception>
    public bool IsMatch(string text)
    {
        if (regexForTextWithoutSurrogates is not null && !text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
        {
            return regexForTextWithoutSurrogates.IsMatch(text);
        }

        Regex? regex = Volatile.Read(ref fullRegex);
        if (regex is null)
        {
            Regex made = CreateRegex(fullPattern, RegexOptions.CultureInvariant);
            regex = Interlocked.CompareExchange(ref fullRegex, made, null) ?? made;
        }

        return regex.IsMatch(text);
    }

    private static Regex CreateRegex(string translatedPattern, RegexOptions options)
    {
        try
        {
            return new Regex(translatedPattern, options, MatchTimeout);
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException(
                "This library made a .NET pattern from it that .NET refuses. This is a fault in this library, not in the pattern: "
                + exception.Message,
                exception);
        }
    }
}

/// <summary>
/// The translation from an ECMA-262 syntax tree to the .NET pattern language.
/// Every set of characters (a literal, ".", a class, a class escape) is computed as a set of code points and written out
/// as .NET classes over UTF-16 code units: one class for the BMP code points that are not surrogates,
/// one alternative per block of surrogate pairs for code points above U+FFFF, and guarded alternatives for lone surrogates.
/// For a text that has no surrogate the first class is enough, so a second translation writes only that one.
/// </summary>
internal sealed class EcmaScriptRegularExpressionTranslator
{
    private const string LimitMessage = "This is a limit of this library, not a fault in the pattern: ";

    // The name of the empty .NET group that keeps .NET from losing the empty alternative of a loop body.
    private const string EmptyAlternativeGuardName = "EmptyAlternativeGuard";

    // A lone surrogate is a code point of its own in the input (ECMA-262 section 22.2.3.4, StringToCodePoints).
    // A high surrogate is lone when no low surrogate follows; a low surrogate is lone when no high surrogate comes before.
    private const string NotFollowedByLowSurrogate = "(?![\\uDC00-\\uDFFF])";
    private const string NotPrecededByHighSurrogate = "(?<![\\uD800-\\uDBFF])";

    // A match may start only at a code point boundary, never between the two halves of a surrogate pair.
    private const string CodePointBoundary = "(?:(?<![\\uD800-\\uDBFF])|(?![\\uDC00-\\uDFFF]))";

    private readonly StringBuilder output = new();
    private readonly HashSet<int> referencedGroups = [];

    // Whether this translation is only for a text that has no surrogate. It then leaves out every alternative that only a surrogate can match.
    private readonly bool forTextWithoutSurrogates;

    // Whether the translation has a lookaround, a word boundary, a multiline anchor, a lone surrogate alternative or a backreference.
    // Only these can let a .NET match start between the two halves of a surrogate pair, so only then is CodePointBoundary written.
    private bool needsCodePointBoundary;

    // Whether some set of characters has an alternative that only a surrogate can match.
    private bool hasSurrogateAlternative;

    // How many quantifiers and negative lookarounds enclose the current term, and whether some choice inside one of them
    // has an alternative that .NET can reduce to an empty node.
    private int quantifierOrNegativeLookaroundDepth;
    private bool hasEmptyAlternativeInsideQuantifierOrNegativeLookaround;

    // How many enclosing positive lookarounds hold a capturing group that a backreference reads.
    private int lazinessMattersDepth;

    private EcmaScriptRegularExpressionTranslator(bool forTextWithoutSurrogates)
    {
        this.forTextWithoutSurrogates = forTextWithoutSurrogates;
    }

    /// <summary>
    /// The .NET pattern for every text, whether the source has a backreference, and the shorter .NET pattern for a text that has no surrogate.
    /// The shorter one is null when it would be the same as the full one, when the source has a backreference,
    /// and when the source has a choice inside a quantifier or a negative lookaround with an alternative that .NET can reduce to an empty node.
    /// </summary>
    internal readonly record struct Translation(string FullPattern, bool HasBackreference, string? PatternForTextWithoutSurrogates);

    /// <summary>
    /// The flags of ECMA-262 section 22.2.2 that modifier groups change: IgnoreCase ("i"), Multiline ("m") and DotAll ("s").
    /// All three start off, because the pattern is compiled with the "u" flag only.
    /// </summary>
    private readonly record struct Modifiers(bool IgnoreCase, bool Multiline, bool DotAll);

    /// <summary>
    /// Parses and translates a pattern.
    /// </summary>
    /// <exception cref="ArgumentException">The pattern is not valid, or it is valid and this library cannot translate it.</exception>
    public static Translation Translate(string pattern)
    {
        if (!EcmaScriptPatternParser.TryParse(
            pattern,
            out EcmaScriptPattern? parsed,
            out int errorPosition,
            out string errorReason,
            out bool errorIsLibraryLimit))
        {
            if (errorIsLibraryLimit)
            {
                throw Limit(errorPosition, errorReason);
            }

            throw new ArgumentException(string.Create(
                CultureInfo.InvariantCulture,
                $"It is not a valid ECMA-262 regular expression with the \"u\" flag. At index {errorPosition} (counted in UTF-16 code units from 0): {errorReason}."));
        }

        EcmaScriptRegularExpressionTranslator translator = new(forTextWithoutSurrogates: false);
        translator.CollectBackreferences(parsed!.Disjunction);
        translator.TranslateDisjunction(parsed.Disjunction, new Modifiers(false, false, false));
        string body = translator.output.ToString();
        string fullPattern = translator.needsCodePointBoundary ? CodePointBoundary + "(?:" + body + ")" : body;
        if (translator.referencedGroups.Count > 0)
        {
            return new Translation(fullPattern, true, null);
        }

        if (!translator.hasSurrogateAlternative && !translator.needsCodePointBoundary)
        {
            return new Translation(fullPattern, false, null);
        }

        // The .NET 10 engines can lose the empty alternative of a repeated choice when another alternative is a loop over one class.
        // The cause is described at CanBecomeEmptyNode. Inside a negative lookaround EmptyAlternativeGuardName does not prevent it, because .NET
        // removes the captures there: (?!(?:b?b+|)+)a matches "a", and it must not. The full translation of (?!(?:.?.+|)+) does not meet
        // this fault, because "." is not one class in it. The shorter one would, so such a pattern uses the full one for every text.
        // Inside a negative lookaround .NET can fail on an empty alternative without a quantifier around the choice: on (?![^a](?:(b{0})?|)) it
        // answers wrongly or throws for either translation. The full one is used there too, so that the shorter one adds no fault of its own.
        if (translator.hasEmptyAlternativeInsideQuantifierOrNegativeLookaround)
        {
            return new Translation(fullPattern, false, null);
        }

        // Every position in a text that has no surrogate is a code point boundary, so CodePointBoundary is left out too.
        EcmaScriptRegularExpressionTranslator shorterTranslator = new(forTextWithoutSurrogates: true);
        shorterTranslator.TranslateDisjunction(parsed.Disjunction, new Modifiers(false, false, false));
        return new Translation(fullPattern, false, shorterTranslator.output.ToString());
    }

    private static ArgumentException Limit(int position, string reason)
    {
        return new ArgumentException(string.Create(
            CultureInfo.InvariantCulture,
            $"{LimitMessage}{reason} (at index {position}, counted in UTF-16 code units from 0)."));
    }

    /// <summary>
    /// Records every group number a backreference can refer to. Only those groups need their captures reset
    /// at each iteration of a quantifier (ECMA-262 section 22.2.2.3.1, RepeatMatcher, step 4).
    /// </summary>
    private void CollectBackreferences(PatternNode node)
    {
        foreach (PatternNode current in Descendants(node))
        {
            if (current is PatternBackreference backreference)
            {
                referencedGroups.UnionWith(backreference.GroupNumbers);
            }
        }
    }

    /// <summary>
    /// The capturing groups inside a node that some backreference refers to, in increasing order.
    /// </summary>
    private List<int> ReferencedGroupsInside(PatternNode node)
    {
        List<int> numbers = [];
        if (referencedGroups.Count == 0)
        {
            return numbers;
        }

        foreach (PatternNode current in Descendants(node))
        {
            if (current is PatternGroup { Kind: PatternGroupKind.Capturing } group && referencedGroups.Contains(group.Number))
            {
                numbers.Add(group.Number);
            }
        }

        numbers.Sort();
        return numbers;
    }

    /// <summary>
    /// Whether the atom is a group whose body has more than one alternative and an alternative that .NET can reduce to an empty node.
    /// The choice can be inside other groups, and beside terms that .NET drops because they become empty, as in (?:b{0}(?:a+|)).
    /// </summary>
    private static bool HasEmptyAlternative(PatternNode atom)
    {
        if (atom is not PatternGroup group)
        {
            return false;
        }

        if (group.Body.Alternatives.Count > 1)
        {
            return group.Body.Alternatives.Any(alternative => CanBecomeEmptyNode(alternative, insideQuantifier: false));
        }

        return CanBecomeEmptyNode(group.Body.Alternatives[0], insideQuantifier: false)
            && group.Body.Alternatives[0].Terms.Any(HasEmptyAlternative);
    }

    /// <summary>
    /// Whether .NET can reduce the translation of an alternative to an empty node. The answer may be true for one that .NET keeps, never the reverse.
    /// It matters because of a fault in .NET 10. RegexNode.ReduceAlternation turns a choice of x+ and an empty node into a loop
    /// (?:x+)? that it does not reduce further. Then RegexNode.ReduceLoops multiplies the bounds of that loop, of the loop around it and
    /// of x+, and it skips a lower bound of 0. So (?:x+|){2} becomes x{2,}, which does not match the empty string.
    /// These become an empty node: nothing at all, an empty group, any quantifier around one of these, a quantifier with an upper bound of 0
    /// around anything, a quantifier with a lower bound of 0 around an assertion or a lookaround, a lookaround such as (?=),
    /// and an empty capturing group inside a negative lookaround, where .NET removes the captures.
    /// An assertion such as ^ or \b with no quantifier around it stays, and so does a set of characters that is empty.
    /// </summary>
    private static bool CanBecomeEmptyNode(PatternAlternative alternative, bool insideQuantifier)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw Limit(alternative.Position, "the groups nest too deep for the stack of this thread");
        }

        return alternative.Terms.All(term => CanBecomeEmptyNode(term, insideQuantifier));
    }

    private static bool CanBecomeEmptyNode(PatternNode term, bool insideQuantifier)
    {
        return term switch
        {
            PatternQuantifier quantifier => HasUpperBoundOfZero(quantifier) || CanBecomeEmptyNode(quantifier.Atom, insideQuantifier: true),
            PatternGroup group => group.Body.Alternatives.Any(alternative => CanBecomeEmptyNode(alternative, insideQuantifier)),
            PatternLookaround => true,
            PatternAssertion => insideQuantifier,
            _ => false,
        };
    }

    private static bool HasUpperBoundOfZero(PatternQuantifier quantifier)
    {
        return quantifier.MaximumDigits is not null && quantifier.MaximumDigits.TrimStart('0').Length == 0;
    }

    private static bool HasCapturingGroup(PatternNode node)
    {
        foreach (PatternNode current in Descendants(node))
        {
            if (current is PatternGroup { Kind: PatternGroupKind.Capturing })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The node and every node inside it, with an explicit stack so deep nesting does not use the thread's stack.
    /// </summary>
    private static IEnumerable<PatternNode> Descendants(PatternNode node)
    {
        Stack<PatternNode> pending = new();
        pending.Push(node);
        while (pending.Count > 0)
        {
            PatternNode current = pending.Pop();
            yield return current;
            switch (current)
            {
                case PatternDisjunction disjunction:
                    foreach (PatternAlternative alternative in disjunction.Alternatives)
                    {
                        pending.Push(alternative);
                    }

                    break;
                case PatternAlternative alternative:
                    foreach (PatternNode term in alternative.Terms)
                    {
                        pending.Push(term);
                    }

                    break;
                case PatternLookaround lookaround:
                    pending.Push(lookaround.Body);
                    break;
                case PatternGroup group:
                    pending.Push(group.Body);
                    break;
                case PatternQuantifier quantifier:
                    pending.Push(quantifier.Atom);
                    break;
            }
        }
    }

    private void TranslateDisjunction(PatternDisjunction disjunction, Modifiers modifiers)
    {
        // The parser limits nesting to EcmaScriptPatternParser.MaximumNestingDepth groups, so this recursion is bounded.
        // The check covers a thread with a small stack.
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            throw Limit(disjunction.Position, "the groups nest too deep for the stack of this thread");
        }

        for (int index = 0; index < disjunction.Alternatives.Count; index++)
        {
            if (index > 0)
            {
                output.Append('|');
            }

            if (quantifierOrNegativeLookaroundDepth > 0
                && disjunction.Alternatives.Count > 1
                && CanBecomeEmptyNode(disjunction.Alternatives[index], insideQuantifier: false))
            {
                hasEmptyAlternativeInsideQuantifierOrNegativeLookaround = true;
            }

            // Neighbouring alternatives that each match exactly one code point are written as one set. It is the same choice, because such
            // an alternative has no capture and all of them end at the same place. It also keeps .NET from trying the same code point twice
            // when two of the sets share it, as in (.|\s)*. See also AppendClass, which has the fault of .NET that this makes rare.
            if (TryGetOnlySet(disjunction.Alternatives[index], modifiers, out CodePointSet matched))
            {
                int position = disjunction.Alternatives[index].Position;
                while (index + 1 < disjunction.Alternatives.Count
                    && TryGetOnlySet(disjunction.Alternatives[index + 1], modifiers, out CodePointSet next))
                {
                    matched = matched.Union(next);
                    index++;
                }

                AppendSet(matched, position);
                continue;
            }

            foreach (PatternNode term in disjunction.Alternatives[index].Terms)
            {
                TranslateTerm(term, modifiers);
            }
        }
    }

    private void TranslateTerm(PatternNode term, Modifiers modifiers)
    {
        switch (term)
        {
            case PatternAssertion assertion:
                TranslateAssertion(assertion, modifiers);
                break;

            case PatternLookaround lookaround:
                // ECMA-262 section 22.2.2.4. Both dialects treat a lookaround as atomic: no backtracking into it once it has matched.
                needsCodePointBoundary = true;
                output.Append(lookaround.IsLookbehind
                    ? (lookaround.IsNegative ? "(?<!" : "(?<=")
                    : (lookaround.IsNegative ? "(?!" : "(?="));
                bool lazinessMatters = !lookaround.IsNegative && ReferencedGroupsInside(lookaround.Body).Count > 0;
                if (lazinessMatters)
                {
                    lazinessMattersDepth++;
                }

                if (lookaround.IsNegative)
                {
                    quantifierOrNegativeLookaroundDepth++;
                }

                TranslateDisjunction(lookaround.Body, modifiers);
                if (lookaround.IsNegative)
                {
                    quantifierOrNegativeLookaroundDepth--;
                }

                if (lazinessMatters)
                {
                    lazinessMattersDepth--;
                }

                output.Append(')');
                break;

            case PatternGroup group:
                TranslateGroup(group, modifiers);
                break;

            case PatternQuantifier quantifier:
                TranslateQuantifier(quantifier, modifiers);
                break;

            case PatternBackreference backreference:
                TranslateBackreference(backreference, modifiers);
                break;

            default:
                if (TryGetSet(term, modifiers, out CodePointSet matched))
                {
                    AppendSet(matched, term.Position);
                    break;
                }

                throw new InvalidOperationException($"The translator has no rule for the syntax node {term.GetType().Name}.");
        }
    }

    private static bool TryGetOnlySet(PatternAlternative alternative, Modifiers modifiers, out CodePointSet matched)
    {
        matched = CodePointSet.Empty;
        return alternative.Terms.Count == 1 && TryGetSet(alternative.Terms[0], modifiers, out matched);
    }

    /// <summary>
    /// The code points a term matches, when it is a literal, ".", a class or a class escape. Each of these matches exactly one code point.
    /// ECMA-262 section 22.2.2.7.1, CharacterSetMatcher: with IgnoreCase a character matches when its Canonicalize value equals that
    /// of a member, which is membership in the case closure. A negated class matches what is not in the closure.
    /// </summary>
    private static bool TryGetSet(PatternNode term, Modifiers modifiers, out CodePointSet matched)
    {
        switch (term)
        {
            case PatternCharacter character:
                matched = CodePointSet.FromRange(character.CodePoint, character.CodePoint);
                break;

            case PatternDot:
                // ECMA-262 section 22.2.2.7, Atom :: ".": every code point, or every code point but a LineTerminator without DotAll.
                matched = modifiers.DotAll ? CodePointSet.All : EcmaScriptCharacterSets.AllButLineTerminators;
                break;

            case PatternCharacterSetAtom setAtom:
                matched = CharacterSetOf(setAtom.Set, modifiers);
                break;

            case PatternCharacterClass characterClass:
                matched = ClassContents(characterClass, modifiers);
                break;

            default:
                matched = CodePointSet.Empty;
                return false;
        }

        if (modifiers.IgnoreCase)
        {
            matched = EcmaScriptCharacterSets.CaseClose(matched);
        }

        if (term is PatternCharacterClass { IsNegated: true })
        {
            matched = matched.Complement();
        }

        return true;
    }

    /// <summary>
    /// ECMA-262 section 22.2.2.6, Assertion. Without the "m" flag "^" and "$" match only at the start and the end of the input;
    /// .NET "$" would also match before a final line feed, so the translation uses \A and \z.
    /// With "m" they also match after and before any LineTerminator. "\b" and "\B" use WordCharacters (section 22.2.2.9.3).
    /// </summary>
    private void TranslateAssertion(PatternAssertion assertion, Modifiers modifiers)
    {
        switch (assertion.Kind)
        {
            case PatternAssertionKind.InputStart:
                if (modifiers.Multiline)
                {
                    needsCodePointBoundary = true;
                    output.Append("(?<![^\\u000A\\u000D\\u2028\\u2029])");
                }
                else
                {
                    output.Append("\\A");
                }

                break;

            case PatternAssertionKind.InputEnd:
                if (modifiers.Multiline)
                {
                    needsCodePointBoundary = true;
                    output.Append("(?![^\\u000A\\u000D\\u2028\\u2029])");
                }
                else
                {
                    output.Append("\\z");
                }

                break;

            default:
                needsCodePointBoundary = true;
                StringBuilder wordClass = new();
                AppendClass(
                    wordClass,
                    modifiers.IgnoreCase ? EcmaScriptCharacterSets.IgnoreCaseWordCharacters : EcmaScriptCharacterSets.BasicWordCharacters);
                string word = wordClass.ToString();
                output.Append(assertion.Kind == PatternAssertionKind.WordBoundary
                    ? $"(?:(?<={word})(?!{word})|(?<!{word})(?={word}))"
                    : $"(?:(?<={word})(?={word})|(?<!{word})(?!{word}))");
                break;
        }
    }

    /// <summary>
    /// Groups. A capturing group keeps its number: the translation writes only unnamed capturing groups, in the same order,
    /// so .NET numbers them as ECMA-262 does. Names are dropped; backreferences by name are already resolved to numbers,
    /// so names that .NET would not accept do not matter. A modifier group (ECMA-262 2025, section 22.2.2.3) changes the flags for its body.
    /// </summary>
    private void TranslateGroup(PatternGroup group, Modifiers modifiers)
    {
        if (group.Kind == PatternGroupKind.Capturing)
        {
            output.Append('(');
            TranslateDisjunction(group.Body, modifiers);
            output.Append(')');
            return;
        }

        Modifiers inner = modifiers;
        foreach (char letter in group.AddedModifiers)
        {
            inner = Apply(inner, letter, true);
        }

        foreach (char letter in group.RemovedModifiers)
        {
            inner = Apply(inner, letter, false);
        }

        output.Append("(?:");
        TranslateDisjunction(group.Body, inner);
        output.Append(')');
    }

    private static Modifiers Apply(Modifiers modifiers, char letter, bool value)
    {
        return letter switch
        {
            'i' => modifiers with { IgnoreCase = value },
            'm' => modifiers with { Multiline = value },
            _ => modifiers with { DotAll = value },
        };
    }

    /// <summary>
    /// ECMA-262 section 22.2.2.3.1, RepeatMatcher. The bounds are written as .NET bounds.
    /// ECMA-262 clears the captures of the groups inside the atom at the start of each iteration (step 4);
    /// .NET keeps the capture of an earlier iteration. When a backreference can see such a group, each iteration
    /// starts with (?(n)(?&lt;-n&gt;)), which removes the capture of group n if it has one.
    /// </summary>
    private void TranslateQuantifier(PatternQuantifier quantifier, Modifiers modifiers)
    {
        if (!TryReadBound(quantifier.MinimumDigits, out int minimum))
        {
            throw Limit(
                quantifier.Position,
                $"the quantifier's lower bound {quantifier.MinimumDigits} is greater than 2147483647, the largest bound .NET accepts");
        }

        // An upper bound above int.MaxValue is the same as no upper bound: a .NET string holds fewer than 2^31 code units,
        // and after the lower bound an iteration that matches the empty string fails (RepeatMatcher, step 2.b).
        int? maximum = null;
        if (quantifier.MaximumDigits is not null && TryReadBound(quantifier.MaximumDigits, out int readMaximum))
        {
            maximum = readMaximum;
        }

        // RepeatMatcher, step 1: with an upper bound of 0 the atom is never tried, and its captures are left as they are.
        // Writing nothing is exact when the atom has no capturing group; a group must stay so that later groups keep their numbers.
        if (maximum == 0 && !HasCapturingGroup(quantifier.Atom))
        {
            return;
        }

        output.Append("(?:");
        foreach (int number in ReferencedGroupsInside(quantifier.Atom))
        {
            needsCodePointBoundary = true;
            output.Append(CultureInfo.InvariantCulture, $"(?({number})(?<-{number}>))");
        }

        CheckLength(quantifier.Position);

        quantifierOrNegativeLookaroundDepth++;
        TranslateTerm(quantifier.Atom, modifiers);
        quantifierOrNegativeLookaroundDepth--;
        if (HasEmptyAlternative(quantifier.Atom))
        {
            // The .NET 10 engines lose the empty alternative of a loop body such as (?:w+|): ^(?:w+|){2}$ does not match
            // the empty string in any of them. An empty named group after the alternation stops that.
            // .NET numbers named groups after the unnamed ones, so the numbers of the pattern's own groups do not change.
            output.Append("(?<").Append(EmptyAlternativeGuardName).Append(">)");
        }

        output.Append(')');
        if (minimum == 0 && maximum is null)
        {
            output.Append('*');
        }
        else if (minimum == 1 && maximum is null)
        {
            output.Append('+');
        }
        else if (minimum == 0 && maximum == 1)
        {
            output.Append('?');
        }
        else if (maximum is null)
        {
            output.Append(CultureInfo.InvariantCulture, $"{{{minimum},}}");
        }
        else if (maximum == minimum)
        {
            output.Append(CultureInfo.InvariantCulture, $"{{{minimum}}}");
        }
        else
        {
            output.Append(CultureInfo.InvariantCulture, $"{{{minimum},{maximum}}}");
        }

        // A lazy quantifier tries fewer iterations first; a greedy one tries more first. A backtracking search tries every path
        // until one succeeds, so whether a match exists does not depend on the order, with one exception: a positive lookaround
        // keeps the first path that succeeds (ECMA-262 section 22.2.2.4), and with it the captures a later backreference reads.
        // So the translation writes a quantifier greedy unless it is inside a positive lookaround whose captures a backreference reads.
        // The reason is a fault of the .NET 10 backtracking engine: it can loop without end on a lazy loop whose body can match
        // the empty string, for example (?:(?:[^a]?)*?|){3}x on the input "z".
        if (quantifier.IsLazy && lazinessMattersDepth > 0)
        {
            output.Append('?');
        }
    }

    private static bool TryReadBound(string digits, out int value)
    {
        value = 0;
        string trimmed = digits.TrimStart('0');
        if (trimmed.Length > 10)
        {
            return false;
        }

        long number = trimmed.Length == 0 ? 0 : long.Parse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture);
        if (number > int.MaxValue)
        {
            return false;
        }

        value = (int)number;
        return true;
    }

    /// <summary>
    /// ECMA-262 section 22.2.2.7.2, BackreferenceMatcher. A group that has not taken part matches the empty string;
    /// in .NET a backreference to such a group fails, so the translation tests the group first with a conditional.
    /// A name used by several groups refers to the one that took part; at most one can (ECMA-262 2025, section 22.2.1.1).
    /// </summary>
    private void TranslateBackreference(PatternBackreference backreference, Modifiers modifiers)
    {
        if (modifiers.IgnoreCase)
        {
            throw Limit(
                backreference.Position,
                "a backreference inside a case-insensitive (?i:...) group would compare text with .NET's case rules, "
                + "which differ from the simple case folding ECMA-262 uses, so it is refused");
        }

        needsCodePointBoundary = true;
        foreach (int number in backreference.GroupNumbers)
        {
            output.Append(CultureInfo.InvariantCulture, $"(?({number})\\k<{number}>|");
        }

        output.Append(')', backreference.GroupNumbers.Count);
    }

    /// <summary>
    /// The set of a CharacterClassEscape (ECMA-262 section 22.2.2.9).
    /// </summary>
    private static CodePointSet CharacterSetOf(PatternCharacterSet set, Modifiers modifiers)
    {
        CodePointSet result;
        switch (set.Kind)
        {
            case PatternCharacterSetKind.Digit:
                result = EcmaScriptCharacterSets.Digits;
                break;
            case PatternCharacterSetKind.Space:
                result = EcmaScriptCharacterSets.Space;
                break;
            case PatternCharacterSetKind.Word:
                result = modifiers.IgnoreCase ? EcmaScriptCharacterSets.IgnoreCaseWordCharacters : EcmaScriptCharacterSets.BasicWordCharacters;
                break;
            default:
                if (!EcmaScriptCharacterSets.TryGetProperty(set.PropertyName, set.PropertyValue, out result, out string reason))
                {
                    throw new ArgumentException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"It is not a valid ECMA-262 regular expression with the \"u\" flag, as this library reads it. At index {set.Position} (counted in UTF-16 code units from 0): {reason}."));
                }

                break;
        }

        return set.IsNegated ? result.Complement() : result;
    }

    /// <summary>
    /// The union of a class's members (ECMA-262 section 22.2.2.9, CompileToCharSet for ClassContents).
    /// </summary>
    private static CodePointSet ClassContents(PatternCharacterClass characterClass, Modifiers modifiers)
    {
        List<int> ranges = [];
        CodePointSet result = CodePointSet.Empty;
        foreach (PatternClassMember member in characterClass.Members)
        {
            if (member.Set is null)
            {
                ranges.Add(member.First);
                ranges.Add(member.Last);
            }
            else
            {
                result = result.Union(CharacterSetOf(member.Set, modifiers));
            }
        }

        return result.Union(CodePointSet.FromRanges(ranges.ToArray()));
    }

    /// <summary>
    /// Writes a set of code points as .NET pattern text that matches exactly one code point of the set at a code point boundary.
    /// In a translation for a text that has no surrogate only the BMP code points of the set that are not surrogates are written.
    /// </summary>
    private void AppendSet(CodePointSet matched, int position)
    {
        List<string> alternatives = [];
        CodePointSet basic = matched.Intersect(0, 0xD7FF).Union(matched.Intersect(0xE000, 0xFFFF));
        if (!basic.IsEmpty)
        {
            StringBuilder basicClass = new();
            AppendClass(basicClass, basic);
            alternatives.Add(basicClass.ToString());
        }

        if (!forTextWithoutSurrogates)
        {
            AppendSurrogateAlternatives(matched, alternatives);
        }

        if (alternatives.Count == 0)
        {
            // The empty set matches nothing. This .NET class has no member.
            output.Append("[^\\u0000-\\uFFFF]");
        }
        else if (alternatives.Count == 1)
        {
            output.Append(alternatives[0]);
        }
        else
        {
            output.Append("(?:").AppendJoin('|', alternatives).Append(')');
        }

        CheckLength(position);
    }

    /// <summary>
    /// Writes the alternatives of a set that only a surrogate can match: the pairs for code points above U+FFFF, and the lone surrogates.
    /// </summary>
    private void AppendSurrogateAlternatives(CodePointSet matched, List<string> alternatives)
    {
        int countBefore = alternatives.Count;
        AppendSupplementaryAlternatives(matched.Intersect(0x10000, CodePointSet.MaximumCodePoint), alternatives);

        CodePointSet high = matched.Intersect(0xD800, 0xDBFF);
        if (!high.IsEmpty)
        {
            needsCodePointBoundary = true;
            StringBuilder highClass = new();
            AppendClass(highClass, high);
            alternatives.Add(highClass + NotFollowedByLowSurrogate);
        }

        CodePointSet low = matched.Intersect(0xDC00, 0xDFFF);
        if (!low.IsEmpty)
        {
            needsCodePointBoundary = true;
            StringBuilder lowClass = new();
            AppendClass(lowClass, low);
            alternatives.Add(NotPrecededByHighSurrogate + lowClass);
        }

        hasSurrogateAlternative |= alternatives.Count > countBefore;
    }

    /// <summary>
    /// Refuses the pattern once the .NET pattern is longer than <see cref="EcmaScriptRegularExpression.MaximumTranslatedLength"/>.
    /// It is called after every piece that can be long: a set, and the capture resets of a quantifier.
    /// </summary>
    private void CheckLength(int position)
    {
        if (output.Length > EcmaScriptRegularExpression.MaximumTranslatedLength)
        {
            throw Limit(
                position,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"the .NET pattern made from it would be longer than {EcmaScriptRegularExpression.MaximumTranslatedLength} characters"));
        }
    }

    /// <summary>
    /// Writes the code points above U+FFFF as surrogate pairs: one alternative per run of high surrogates that share the same low surrogates.
    /// A range of code points becomes at most three such runs.
    /// </summary>
    private static void AppendSupplementaryAlternatives(CodePointSet supplementary, List<string> alternatives)
    {
        if (supplementary.IsEmpty)
        {
            return;
        }

        // Runs of high surrogates, each with the low surrogates that follow every one of them in the set, as pairs of first and last.
        // The ranges of a set are sorted, so the runs are made in order. "." has about 1,000 high surrogates in one run.
        List<(int FirstHigh, int LastHigh, List<int> Lows)> runs = [];
        void Add(int firstHigh, int lastHigh, int firstLow, int lastLow)
        {
            // A range can start at the high surrogate where the range before it ended. The last run then holds only that one.
            if (runs.Count > 0 && runs[^1].LastHigh == firstHigh)
            {
                runs[^1].Lows.Add(firstLow);
                runs[^1].Lows.Add(lastLow);
                return;
            }

            runs.Add((firstHigh, lastHigh, [firstLow, lastLow]));
        }

        for (int index = 0; index < supplementary.RangeCount; index++)
        {
            int first = supplementary.First(index) - 0x10000;
            int last = supplementary.Last(index) - 0x10000;
            int firstHigh = 0xD800 + (first >> 10);
            int lastHigh = 0xD800 + (last >> 10);
            int firstLow = 0xDC00 + (first & 0x3FF);
            int lastLow = 0xDC00 + (last & 0x3FF);
            if (firstHigh == lastHigh)
            {
                Add(firstHigh, firstHigh, firstLow, lastLow);
                continue;
            }

            Add(firstHigh, firstHigh, firstLow, 0xDFFF);
            if (firstHigh + 1 < lastHigh)
            {
                Add(firstHigh + 1, lastHigh - 1, 0xDC00, 0xDFFF);
            }

            Add(lastHigh, lastHigh, 0xDC00, lastLow);
        }

        int runIndex = 0;
        while (runIndex < runs.Count)
        {
            // Runs next to each other with the same low surrogates are written as one.
            (int firstHigh, int lastHigh, List<int> lows) = runs[runIndex];
            runIndex++;
            while (runIndex < runs.Count && runs[runIndex].FirstHigh == lastHigh + 1 && runs[runIndex].Lows.SequenceEqual(lows))
            {
                lastHigh = runs[runIndex].LastHigh;
                runIndex++;
            }

            StringBuilder block = new();
            AppendClass(block, CodePointSet.FromRange(firstHigh, lastHigh));
            AppendClass(block, CodePointSet.FromRanges(lows.ToArray()));
            alternatives.Add(block.ToString());
        }
    }

    /// <summary>
    /// Writes a .NET class for a set of code units, or the single code unit when the set has one member.
    /// ASCII letters and digits are written as they are; every other code unit as \uXXXX, so no character has a special meaning.
    /// A set that holds U+FFFE or U+FFFF is written as a negated class, because of a fault in .NET 10. RegexNode.ReduceAlternation merges
    /// neighbouring alternatives that are one character or one class that is not negated, from the left. When the merged class holds everything
    /// but one range, RegexCharClass.Canonicalize turns it into a negated class. The merge does not notice, and it adds the next alternative to
    /// the ranges that are excluded. The smallest example is [\u0000-a]|[c-\uFFFF]|b, which does not match "b". It takes at least three
    /// alternatives, of which the first ones leave out one range together. A group or a quantifier around the choice makes no difference.
    /// The choice \S|\s without surrogates is such a pair, because the surrogates are the one range it leaves out.
    /// .NET also takes a common beginning out of alternatives, as in x[\u0000-a]|x[c-\uFFFF]|xb, and merges what is left, so the merging of
    /// neighbours in TranslateDisjunction does not cover every case. Canonicalize negates only a class that holds U+FFFE or U+FFFF,
    /// and .NET never merges a class that is negated already, so with this rule no merged class is ever negated.
    /// </summary>
    private static void AppendClass(StringBuilder builder, CodePointSet set)
    {
        if (!set.Intersect(0xFFFE, 0xFFFF).IsEmpty)
        {
            AppendRanges(builder.Append("[^"), set.Complement().Intersect(0, 0xFFFF));
            return;
        }

        if (set.IsSingleCodePoint)
        {
            AppendCodeUnit(builder, set.First(0));
            return;
        }

        AppendRanges(builder.Append('['), set);
    }

    private static void AppendRanges(StringBuilder builder, CodePointSet set)
    {
        for (int index = 0; index < set.RangeCount; index++)
        {
            int first = set.First(index);
            int last = set.Last(index);
            AppendCodeUnit(builder, first);
            if (last > first)
            {
                if (last > first + 1)
                {
                    builder.Append('-');
                }

                AppendCodeUnit(builder, last);
            }
        }

        builder.Append(']');
    }

    private static void AppendCodeUnit(StringBuilder builder, int codeUnit)
    {
        if (codeUnit < 0x80 && char.IsAsciiLetterOrDigit((char)codeUnit))
        {
            builder.Append((char)codeUnit);
        }
        else
        {
            builder.Append(CultureInfo.InvariantCulture, $"\\u{codeUnit:X4}");
        }
    }
}
