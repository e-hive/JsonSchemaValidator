using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// <c>format</c> when it is checked as a rule. Section 7 of the Validation standard. The compiler makes one only when
/// format assertion is in effect: under the Format-Assertion vocabulary of 2020-12, or when
/// <see cref="ValidatorOptions.AssertFormat"/> is <see langword="true"/>, or when that option is not set and the meta-schema
/// lists the 2019-09 Format vocabulary with <c>true</c>.
/// Every format of section 7.3 applies to strings only, so an instance of another type is valid.
/// </summary>
internal sealed class FormatKeyword : Keyword
{
    // Section 7.3 of the Validation standard: the 19 formats it defines, each with its checker. Each dialect lists the names it
    // defines in DialectDescription.FormatNames, and only those are checked in it. A dialect can give a name a checker of its own,
    // in DialectDescription.FormatCheckers.
    private static readonly Dictionary<string, Func<string, bool>> CheckersByName = new(StringComparer.Ordinal)
    {
        ["date-time"] = DateTimeFormat.IsValid,
        ["date"] = DateFormat.IsValid,
        ["time"] = TimeFormat.IsValid,
        ["duration"] = DurationFormat.IsValid,
        ["email"] = EmailFormat.IsValid,
        ["idn-email"] = IdnEmailFormat.IsValid,
        ["hostname"] = HostnameFormat.IsValid,
        ["idn-hostname"] = IdnHostnameFormat.IsValid,
        ["ipv4"] = Ipv4Format.IsValid,
        ["ipv6"] = Ipv6Format.IsValid,
        ["uri"] = UriFormat.IsValid,
        ["uri-reference"] = UriReferenceFormat.IsValid,
        ["iri"] = IriFormat.IsValid,
        ["iri-reference"] = IriReferenceFormat.IsValid,
        ["uuid"] = UuidFormat.IsValid,
        ["uri-template"] = UriTemplateFormat.IsValid,
        ["json-pointer"] = JsonPointerFormat.IsValid,
        ["relative-json-pointer"] = RelativeJsonPointerFormat.IsValid,
        ["regex"] = RegexFormat.IsValid,
    };

    private readonly string formatName;
    private readonly Func<string, bool>? checker;
    private readonly JsonElement annotation;

    private FormatKeyword(CompiledSchema schema, string formatName, Func<string, bool>? checker, JsonElement annotation)
        : base(schema, "format")
    {
        this.formatName = formatName;
        this.checker = checker;
        this.annotation = annotation;
    }

    /// <summary>The checker of a 2020-12 format name, or <see langword="null"/>.</summary>
    public static Func<string, bool>? FindChecker(string formatName)
    {
        return CheckersByName.GetValueOrDefault(formatName);
    }

    /// <summary>
    /// Makes the keyword for a format name. Returns <see langword="null"/> for a name the library does not know when
    /// <paramref name="unknownFailsInstance"/> is false: section 7.2.1 of the Validation standard lets such a name be ignored.
    /// </summary>
    /// <param name="unknownFailsInstance">
    /// True under the Format-Assertion vocabulary. Section 7.2.2 of the Validation standard: there a format the
    /// library does not know must make validation fail.
    /// </param>
    /// <param name="formatCheckers">
    /// The checkers of the format names of the dialect, <see cref="DialectDescription.FormatCheckers"/>. A name outside them is an
    /// unknown format in the dialect, also when another dialect defines it.
    /// </param>
    /// <param name="annotation">The keyword's value as RFC 8259 JSON, which is its annotation.</param>
    public static FormatKeyword? Create(CompiledSchema schema, string formatName, bool unknownFailsInstance, IReadOnlyDictionary<string, Func<string, bool>> formatCheckers, JsonElement annotation)
    {
        if (formatCheckers.TryGetValue(formatName, out Func<string, bool>? checker))
        {
            return new FormatKeyword(schema, formatName, checker, annotation);
        }

        return unknownFailsInstance ? new FormatKeyword(schema, formatName, null, annotation) : null;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        // Section 7.2 of the Validation standard: the value is collected as an annotation whether or not format asserts, and
        // whether or not the instance matches. Section 7.2.2: implementations "MUST still collect" it.
        context.AddAnnotation(Schema, Name, annotation, isMetaDataExamples: false);

        // Section 7.2.3 of the Validation standard: under the Format-Assertion vocabulary an unknown format must fail.
        // The library does not know which instance types an unknown format applies to, so it fails for every type.
        if (checker is null)
        {
            return Fail(context, $"The format '{formatName}' is not one this library knows. Under the Format-Assertion vocabulary that makes the instance not valid.");
        }

        if (instance.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        return checker(JsonText.GetString(instance))
            || Fail(context, $"The string is not a valid '{formatName}'.");
    }
}
