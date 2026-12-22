namespace JsonSchemaValidator.Tools;

/// <summary>Reaches the lookups of the generated tables in Formats.</summary>
internal static class Checked
{
    public static bool IsVirama(int codePoint) => IdnaContextualRules.IsVirama(codePoint);

    public static string JoiningType(int codePoint) => IdnaContextualRules.GetJoiningType(codePoint) switch
    {
        IdnaContextualRules.JoiningType.DualJoining => "D",
        IdnaContextualRules.JoiningType.RightJoining => "R",
        IdnaContextualRules.JoiningType.LeftJoining => "L",
        IdnaContextualRules.JoiningType.JoinCausing => "C",
        IdnaContextualRules.JoiningType.Transparent => "T",
        _ => "U",
    };

    public static bool InScript(string script, int codePoint) => script switch
    {
        "Greek" => CodePointRanges.Contains(UnicodeDataTables.GreekScript, codePoint),
        "Hebrew" => CodePointRanges.Contains(UnicodeDataTables.HebrewScript, codePoint),
        "Hiragana" => CodePointRanges.Contains(UnicodeDataTables.HiraganaScript, codePoint),
        "Katakana" => CodePointRanges.Contains(UnicodeDataTables.KatakanaScript, codePoint),
        _ => CodePointRanges.Contains(UnicodeDataTables.HanScript, codePoint),
    };

    public static bool IsUts46Ignored(int codePoint) => CodePointRanges.Contains(UnicodeDataTables.Uts46Ignored, codePoint);

    public static string BidiClassName(int codePoint) => BidiRule.GetBidiClass(codePoint).ToString();

    public static string Property(int codePoint) => IdnaDerivedProperty.GetValue(codePoint) switch
    {
        IdnaPropertyValue.Pvalid => "PVALID",
        IdnaPropertyValue.ContextJ => "CONTEXTJ",
        IdnaPropertyValue.ContextO => "CONTEXTO",
        IdnaPropertyValue.Unassigned => "UNASSIGNED",
        _ => "DISALLOWED",
    };

    public static bool TryMap(int codePoint, out string mapped) => IdnHostnameFormat.TryMapLabel([codePoint], out mapped);
}
