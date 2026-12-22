using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords of section 6.1 of the Validation standard, "Validation Keywords for Any Instance Type".

/// <summary>The types of the standard's data model. <c>integer</c> is a number with no fraction.</summary>
[Flags]
internal enum InstanceTypes
{
    None = 0,
    Null = 1,
    Boolean = 2,
    Object = 4,
    Array = 8,
    Number = 16,
    String = 32,
    Integer = 64,
}

/// <summary>
/// <c>type</c>. In draft-03 its array can also hold schemas, and the instance is valid when it has one of the named types or is valid
/// against one of the schemas. Section 5.1 of the draft-03 standard.
/// </summary>
internal sealed class TypeKeyword : Keyword
{
    private readonly InstanceTypes allowed;
    private readonly string allowedText;
    private readonly bool allowsAnyValue;
    private readonly bool integerIsWrittenWithoutFractionOrExponent;
    private readonly CompiledSchema[] schemas;

    /// <param name="schema">The schema the keyword is in.</param>
    /// <param name="allowed">The types the type names allow.</param>
    /// <param name="allowedText">The type names, for messages.</param>
    /// <param name="allowsAnyValue">True when a type name matches every value: draft-03 <c>any</c>, or a name draft-03 does not list.</param>
    /// <param name="integerIsWrittenWithoutFractionOrExponent">See <see cref="DialectDescription.IntegerIsWrittenWithoutFractionOrExponent"/>.</param>
    /// <param name="schemas">The schemas in the array of a draft-03 <c>type</c>. Empty in the other dialects.</param>
    public TypeKeyword(CompiledSchema schema, InstanceTypes allowed, string allowedText, bool allowsAnyValue, bool integerIsWrittenWithoutFractionOrExponent, CompiledSchema[] schemas)
        : base(schema, "type")
    {
        this.allowed = allowed;
        this.allowedText = allowedText;
        this.allowsAnyValue = allowsAnyValue;
        this.integerIsWrittenWithoutFractionOrExponent = integerIsWrittenWithoutFractionOrExponent;
        this.schemas = schemas;
    }

    public static string GetTypeName(JsonElement instance, bool integerIsWrittenWithoutFractionOrExponent)
    {
        return instance.ValueKind switch
        {
            JsonValueKind.Null => "null",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.String => "string",
            _ => IsInteger(instance, integerIsWrittenWithoutFractionOrExponent) ? "integer" : "number",
        };
    }

    /// <summary>Whether the instance has one of the types. The instance is valid against <c>number</c> when it is an <c>integer</c>.</summary>
    public static bool HasType(JsonElement instance, InstanceTypes types, bool integerIsWrittenWithoutFractionOrExponent)
    {
        return instance.ValueKind switch
        {
            JsonValueKind.Null => types.HasFlag(InstanceTypes.Null),
            JsonValueKind.True or JsonValueKind.False => types.HasFlag(InstanceTypes.Boolean),
            JsonValueKind.Object => types.HasFlag(InstanceTypes.Object),
            JsonValueKind.Array => types.HasFlag(InstanceTypes.Array),
            JsonValueKind.String => types.HasFlag(InstanceTypes.String),
            _ => types.HasFlag(InstanceTypes.Number)
                || (types.HasFlag(InstanceTypes.Integer) && IsInteger(instance, integerIsWrittenWithoutFractionOrExponent)),
        };
    }

    private static bool IsInteger(JsonElement instance, bool integerIsWrittenWithoutFractionOrExponent)
    {
        return integerIsWrittenWithoutFractionOrExponent
            ? JsonNumber.IsWrittenWithoutFractionOrExponent(instance)
            : JsonNumber.From(instance).IsInteger;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        bool matches = allowsAnyValue || HasType(instance, allowed, integerIsWrittenWithoutFractionOrExponent);
        if (schemas.Length == 0)
        {
            return matches || Fail(context, $"The value is of type {GetTypeName(instance, integerIsWrittenWithoutFractionOrExponent)}. The schema allows {allowedText}.");
        }

        // Every schema is evaluated, as anyOf evaluates every branch, so that a schema that passed gives what it evaluated to the
        // schema object above it.
        int errorsBefore = context.ErrorCount;
        foreach (CompiledSchema typeSchema in schemas)
        {
            matches |= context.EvaluateInPlace(typeSchema, instance);
        }

        if (matches)
        {
            context.RemoveErrorsFrom(errorsBefore);
            return true;
        }

        context.InsertError(
            errorsBefore,
            Schema,
            Name,
            $"The value is of type {GetTypeName(instance, integerIsWrittenWithoutFractionOrExponent)}, which the schema does not allow, and it is not valid against any schema in type.");
        return false;
    }
}

/// <summary>
/// <c>disallow</c> of draft-03. Section 5.25 of the draft-03 standard: "if the instance matches the type or if this value is an array
/// and the instance matches any type or schema in the array, then this instance is not valid."
/// </summary>
internal sealed class DisallowKeyword : Keyword
{
    private readonly InstanceTypes disallowed;
    private readonly string disallowedText;
    private readonly bool disallowsAnyValue;
    private readonly bool integerIsWrittenWithoutFractionOrExponent;
    private readonly CompiledSchema[] schemas;

    /// <param name="disallowsAnyValue">True when a type name matches every value: <c>any</c>, or a name draft-03 does not list.</param>
    public DisallowKeyword(CompiledSchema schema, InstanceTypes disallowed, string disallowedText, bool disallowsAnyValue, bool integerIsWrittenWithoutFractionOrExponent, CompiledSchema[] schemas)
        : base(schema, "disallow")
    {
        this.disallowed = disallowed;
        this.disallowedText = disallowedText;
        this.disallowsAnyValue = disallowsAnyValue;
        this.integerIsWrittenWithoutFractionOrExponent = integerIsWrittenWithoutFractionOrExponent;
        this.schemas = schemas;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (disallowsAnyValue || TypeKeyword.HasType(instance, disallowed, integerIsWrittenWithoutFractionOrExponent))
        {
            return Fail(context, $"The value is of type {TypeKeyword.GetTypeName(instance, integerIsWrittenWithoutFractionOrExponent)}. The schema disallows {disallowedText}.");
        }

        // As for not: a failure in a schema here is not a reason the instance is not valid, and nothing it evaluated counts.
        bool matchesSchema = false;
        context.BeginWithoutErrors();
        foreach (CompiledSchema disallowedSchema in schemas)
        {
            matchesSchema |= context.EvaluateInPlaceWithoutEvaluatedLocations(disallowedSchema, instance);
        }

        context.EndWithoutErrors();
        return !matchesSchema || Fail(context, "The value is valid against a schema in disallow. It must not be.");
    }
}

internal sealed class EnumKeyword : Keyword
{
    private readonly JsonElement[] values;

    public EnumKeyword(CompiledSchema schema, JsonElement[] values)
        : base(schema, "enum")
    {
        this.values = values;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        foreach (JsonElement value in values)
        {
            if (JsonEquality.Instance.Equals(instance, value))
            {
                return true;
            }
        }

        return Fail(context, $"The value is not one of the {values.Length} value(s) the schema lists in enum.");
    }
}

internal sealed class ConstKeyword : Keyword
{
    private readonly JsonElement value;

    public ConstKeyword(CompiledSchema schema, JsonElement value)
        : base(schema, "const")
    {
        this.value = value;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        return JsonEquality.Instance.Equals(instance, value)
            || Fail(context, "The value is not equal to the value the schema gives in const.");
    }
}
