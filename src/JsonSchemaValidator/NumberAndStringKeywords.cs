using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords of sections 6.2 and 6.3 of the Validation standard, for numbers and for strings.
// Each one ignores an instance of another type.

internal sealed class MultipleOfKeyword : Keyword
{
    private readonly JsonNumber divisor;
    private readonly string divisorText;

    /// <param name="name"><c>multipleOf</c>, or <c>divisibleBy</c>, its name in draft-03. Section 5.24 of the draft-03 standard.</param>
    public MultipleOfKeyword(CompiledSchema schema, string name, JsonNumber divisor, string divisorText)
        : base(schema, name)
    {
        this.divisor = divisor;
        this.divisorText = divisorText;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Number)
        {
            return true;
        }

        return JsonNumber.From(instance).IsMultipleOf(divisor)
            || Fail(context, $"The number {instance.GetRawText()} is not a multiple of {divisorText}.");
    }
}

/// <summary>Which of the four limit keywords a <see cref="NumberLimitKeyword"/> is.</summary>
internal enum NumberLimit
{
    Maximum,
    ExclusiveMaximum,
    Minimum,
    ExclusiveMinimum,
}

/// <summary><c>maximum</c>, <c>exclusiveMaximum</c>, <c>minimum</c> or <c>exclusiveMinimum</c>.</summary>
internal sealed class NumberLimitKeyword : Keyword
{
    private readonly NumberLimit kind;
    private readonly JsonNumber limit;
    private readonly string limitText;

    public NumberLimitKeyword(CompiledSchema schema, string name, NumberLimit kind, JsonNumber limit, string limitText)
        : base(schema, name)
    {
        this.kind = kind;
        this.limit = limit;
        this.limitText = limitText;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Number)
        {
            return true;
        }

        int comparison = JsonNumber.From(instance).CompareTo(limit);
        (bool passes, string rule) = kind switch
        {
            NumberLimit.Maximum => (comparison <= 0, "above the maximum of"),
            NumberLimit.ExclusiveMaximum => (comparison < 0, "not below the exclusive maximum of"),
            NumberLimit.Minimum => (comparison >= 0, "below the minimum of"),
            _ => (comparison > 0, "not above the exclusive minimum of"),
        };

        return passes || Fail(context, $"The number {instance.GetRawText()} is {rule} {limitText}.");
    }
}

/// <summary><c>maxLength</c> or <c>minLength</c>. The length is counted in Unicode code points.</summary>
internal sealed class StringLengthKeyword : Keyword
{
    private readonly bool isMaximum;
    private readonly long limit;

    public StringLengthKeyword(CompiledSchema schema, string name, bool isMaximum, long limit)
        : base(schema, name)
    {
        this.isMaximum = isMaximum;
        this.limit = limit;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        long length = JsonText.CountCharacters(JsonText.GetString(instance));
        bool passes = isMaximum ? length <= limit : length >= limit;
        return passes || Fail(
            context,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The string has {length} character(s). The schema allows {(isMaximum ? "at most" : "at least")} {limit}."));
    }
}

internal sealed class PatternKeyword : Keyword
{
    private readonly EcmaScriptRegularExpression regularExpression;
    private readonly string pattern;

    public PatternKeyword(CompiledSchema schema, EcmaScriptRegularExpression regularExpression, string pattern)
        : base(schema, "pattern")
    {
        this.regularExpression = regularExpression;
        this.pattern = pattern;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.String)
        {
            return true;
        }

        return regularExpression.IsMatch(JsonText.GetString(instance))
            || Fail(context, $"The string does not match the pattern '{pattern}'.");
    }
}
