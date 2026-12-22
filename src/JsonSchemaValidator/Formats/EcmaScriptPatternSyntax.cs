namespace JsonSchemaValidator;

/// <summary>
/// A parsed ECMA-262 Pattern (ECMA-262 section 22.2.1), read with the "u" flag.
/// </summary>
internal sealed class EcmaScriptPattern(PatternDisjunction disjunction, int capturingGroupCount)
{
    /// <summary>The top-level Disjunction.</summary>
    public PatternDisjunction Disjunction { get; } = disjunction;

    /// <summary>The number of capturing groups, named ones included. Groups are numbered from 1 in the order of their "(".</summary>
    public int CapturingGroupCount { get; } = capturingGroupCount;
}

/// <summary>
/// A node of the syntax tree. Position is the index in the pattern text where the node starts.
/// </summary>
internal abstract class PatternNode(int position)
{
    public int Position { get; } = position;
}

/// <summary>
/// Disjunction :: Alternative | Alternative "|" Disjunction. It always has at least one alternative.
/// </summary>
internal sealed class PatternDisjunction(int position, IReadOnlyList<PatternAlternative> alternatives) : PatternNode(position)
{
    public IReadOnlyList<PatternAlternative> Alternatives { get; } = alternatives;
}

/// <summary>
/// Alternative :: [empty] | Alternative Term. The terms in the order they are written.
/// </summary>
internal sealed class PatternAlternative(int position, IReadOnlyList<PatternNode> terms) : PatternNode(position)
{
    public IReadOnlyList<PatternNode> Terms { get; } = terms;
}

/// <summary>
/// The assertions that are not lookarounds: "^", "$", "\b" and "\B".
/// </summary>
internal enum PatternAssertionKind
{
    /// <summary>"^".</summary>
    InputStart,

    /// <summary>"$".</summary>
    InputEnd,

    /// <summary>"\b".</summary>
    WordBoundary,

    /// <summary>"\B".</summary>
    NotWordBoundary,
}

/// <summary>
/// Assertion :: "^" | "$" | "\b" | "\B".
/// </summary>
internal sealed class PatternAssertion(int position, PatternAssertionKind kind) : PatternNode(position)
{
    public PatternAssertionKind Kind { get; } = kind;
}

/// <summary>
/// Assertion :: "(?=" Disjunction ")" | "(?!" Disjunction ")" | "(?&lt;=" Disjunction ")" | "(?&lt;!" Disjunction ")".
/// </summary>
internal sealed class PatternLookaround(int position, bool isLookbehind, bool isNegative, PatternDisjunction body) : PatternNode(position)
{
    public bool IsLookbehind { get; } = isLookbehind;

    public bool IsNegative { get; } = isNegative;

    public PatternDisjunction Body { get; } = body;
}

/// <summary>
/// The kinds of group that start with "(" and are not lookarounds.
/// </summary>
internal enum PatternGroupKind
{
    /// <summary>"(" Disjunction ")" or "(?&lt;" GroupName "&gt;" Disjunction ")".</summary>
    Capturing,

    /// <summary>"(?:" Disjunction ")", and the modifier forms "(?ims-ims:" Disjunction ")".</summary>
    NonCapturing,
}

/// <summary>
/// A group. For a capturing group, Number is its group number and Name its CapturingGroupName (ECMA-262 section 22.2.1.9) or null.
/// AddedModifiers and RemovedModifiers hold the letters "i", "m" and "s" of a modifier group, and are empty otherwise.
/// </summary>
internal sealed class PatternGroup(
    int position,
    PatternGroupKind kind,
    int number,
    string? name,
    string addedModifiers,
    string removedModifiers,
    PatternDisjunction body) : PatternNode(position)
{
    public PatternGroupKind Kind { get; } = kind;

    public int Number { get; } = number;

    public string? Name { get; } = name;

    public string AddedModifiers { get; } = addedModifiers;

    public string RemovedModifiers { get; } = removedModifiers;

    public PatternDisjunction Body { get; } = body;
}

/// <summary>
/// Atom Quantifier. The bounds are the decimal digits as written, because ECMA-262 puts no limit on them.
/// MaximumDigits is null when there is no upper bound ("*", "+" and "{n,}").
/// </summary>
internal sealed class PatternQuantifier(int position, PatternNode atom, string minimumDigits, string? maximumDigits, bool isLazy) : PatternNode(position)
{
    public PatternNode Atom { get; } = atom;

    public string MinimumDigits { get; } = minimumDigits;

    public string? MaximumDigits { get; } = maximumDigits;

    public bool IsLazy { get; } = isLazy;
}

/// <summary>
/// One code point to match: a PatternCharacter or a CharacterEscape. A surrogate pair in the text or in a "\u" escape pair is one code point.
/// </summary>
internal sealed class PatternCharacter(int position, int codePoint) : PatternNode(position)
{
    public int CodePoint { get; } = codePoint;
}

/// <summary>
/// Atom :: ".".
/// </summary>
internal sealed class PatternDot(int position) : PatternNode(position)
{
}

/// <summary>
/// A CharacterClassEscape used as an Atom, outside a class: "\d", "\s", "\w", "\p{...}" and their negations.
/// </summary>
internal sealed class PatternCharacterSetAtom(int position, PatternCharacterSet set) : PatternNode(position)
{
    public PatternCharacterSet Set { get; } = set;
}

/// <summary>
/// CharacterClass :: "[" ClassContents "]" | "[^" ClassContents "]".
/// </summary>
internal sealed class PatternCharacterClass(int position, bool isNegated, IReadOnlyList<PatternClassMember> members) : PatternNode(position)
{
    public bool IsNegated { get; } = isNegated;

    public IReadOnlyList<PatternClassMember> Members { get; } = members;
}

/// <summary>
/// A member of a class: a range of code points (a single ClassAtom is a range of one), or a CharacterClassEscape.
/// Exactly one of the two is set: Set is null for a range.
/// </summary>
internal sealed class PatternClassMember(int first, int last, PatternCharacterSet? set)
{
    public int First { get; } = first;

    public int Last { get; } = last;

    public PatternCharacterSet? Set { get; } = set;
}

/// <summary>
/// The kinds of CharacterClassEscape (ECMA-262 section 22.2.1).
/// </summary>
internal enum PatternCharacterSetKind
{
    /// <summary>"\d" or "\D".</summary>
    Digit,

    /// <summary>"\s" or "\S".</summary>
    Space,

    /// <summary>"\w" or "\W".</summary>
    Word,

    /// <summary>"\p{...}" or "\P{...}".</summary>
    Property,
}

/// <summary>
/// A CharacterClassEscape. IsNegated is true for "\D", "\S", "\W" and "\P".
/// For a property, PropertyName is the UnicodePropertyName as written ("General_Category", "gc", "Script", "sc",
/// "Script_Extensions" or "scx"), or null for a LoneUnicodePropertyNameOrValue, and PropertyValue is the value or the lone name.
/// </summary>
internal sealed class PatternCharacterSet(PatternCharacterSetKind kind, bool isNegated, string? propertyName, string propertyValue, int position)
{
    public PatternCharacterSetKind Kind { get; } = kind;

    public bool IsNegated { get; } = isNegated;

    public string? PropertyName { get; } = propertyName;

    public string PropertyValue { get; } = propertyValue;

    public int Position { get; } = position;
}

/// <summary>
/// A backreference: DecimalEscape or "\k" GroupName. GroupNumbers holds the groups it can refer to.
/// A DecimalEscape refers to one group. A name refers to every group with that name; ECMA-262 2025 allows a name
/// more than once when the groups are in different alternatives, so at most one of them takes part in a match.
/// </summary>
internal sealed class PatternBackreference(int position, IReadOnlyList<int> groupNumbers) : PatternNode(position)
{
    public IReadOnlyList<int> GroupNumbers { get; } = groupNumbers;
}
