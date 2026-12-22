using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords of section 10.2 of the Core standard, "Keywords for Applying Subschemas in Place",
// without dependentSchemas, which is with the other object keywords.

/// <summary>
/// <c>allOf</c>, or <c>extends</c> of draft-03. Section 5.26 of the draft-03 standard: "the instance MUST be valid for all the schemas
/// in the array", and its value may also be one schema.
/// </summary>
internal sealed class AllOfKeyword : Keyword
{
    private readonly CompiledSchema[] branches;

    public AllOfKeyword(CompiledSchema schema, string name, CompiledSchema[] branches)
        : base(schema, name)
    {
        this.branches = branches;
    }

    /// <summary>The schemas the instance must be valid against.</summary>
    public IReadOnlyList<CompiledSchema> Branches => branches;

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (CompiledSchema branch in branches)
        {
            valid &= context.EvaluateInPlace(branch, instance);
            if (!valid && context.ShortCircuits)
            {
                return false;
            }
        }

        if (!valid)
        {
            context.InsertError(errorsBefore, Schema, Name, $"The value is not valid against every schema in {Name}.");
        }

        return valid;
    }
}

internal sealed class AnyOfKeyword : Keyword
{
    private readonly CompiledSchema[] branches;

    public AnyOfKeyword(CompiledSchema schema, CompiledSchema[] branches)
        : base(schema, "anyOf")
    {
        this.branches = branches;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        int errorsBefore = context.ErrorCount;
        bool valid = false;
        foreach (CompiledSchema branch in branches)
        {
            valid |= context.EvaluateInPlace(branch, instance);
            if (valid && context.ShortCircuitsAfterPass)
            {
                return true;
            }
        }

        if (valid)
        {
            // A failure in a branch that did not pass is not a reason the instance is not valid.
            context.RemoveErrorsFrom(errorsBefore);
        }
        else
        {
            context.InsertError(errorsBefore, Schema, Name, "The value is not valid against any schema in anyOf.");
        }

        return valid;
    }
}

internal sealed class OneOfKeyword : Keyword
{
    private readonly CompiledSchema[] branches;

    public OneOfKeyword(CompiledSchema schema, CompiledSchema[] branches)
        : base(schema, "oneOf")
    {
        this.branches = branches;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        int errorsBefore = context.ErrorCount;
        List<int>? passed = null;
        for (int index = 0; index < branches.Length; index++)
        {
            if (context.EvaluateInPlace(branches[index], instance))
            {
                (passed ??= []).Add(index);
                if (passed.Count > 1 && context.ShortCircuits)
                {
                    return false;
                }
            }
        }

        if (passed is null)
        {
            // No branch passed, so the failures of every branch stay.
            context.InsertError(errorsBefore, Schema, Name, "The value is not valid against any schema in oneOf. It must be valid against exactly one.");
            return false;
        }

        context.RemoveErrorsFrom(errorsBefore);
        if (passed.Count == 1)
        {
            return true;
        }

        string indexes = string.Join(", ", passed.Select(index => index.ToString(CultureInfo.InvariantCulture)));
        return Fail(context, $"The value is valid against {passed.Count} schemas in oneOf, at index {indexes}. It must be valid against exactly one.");
    }
}

internal sealed class NotKeyword : Keyword
{
    private readonly CompiledSchema negatedSchema;

    public NotKeyword(CompiledSchema schema, CompiledSchema negatedSchema)
        : base(schema, "not")
    {
        this.negatedSchema = negatedSchema;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        // Section 11 of the Core standard: not gives no evaluated locations to the schema object above it.
        context.BeginWithoutErrors();
        bool matches = context.EvaluateInPlaceWithoutEvaluatedLocations(negatedSchema, instance);
        context.EndWithoutErrors();

        return !matches || Fail(context, "The value is valid against the schema in not. It must not be.");
    }
}

/// <summary>
/// <c>if</c>, with <c>then</c> and <c>else</c> from the same schema.
/// The standard makes <c>then</c> and <c>else</c> depend on <c>if</c>. Without it they check nothing.
/// <c>if</c> never makes an instance not valid.
/// </summary>
internal sealed class IfKeyword : Keyword
{
    private readonly CompiledSchema condition;
    private readonly CompiledSchema? thenSchema;
    private readonly CompiledSchema? elseSchema;

    public IfKeyword(CompiledSchema schema, CompiledSchema condition, CompiledSchema? thenSchema, CompiledSchema? elseSchema)
        : base(schema, "if")
    {
        this.condition = condition;
        this.thenSchema = thenSchema;
        this.elseSchema = elseSchema;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        context.BeginWithoutErrors();
        bool conditionPassed = context.EvaluateInPlace(condition, instance);
        context.EndWithoutErrors();

        CompiledSchema? branch = conditionPassed ? thenSchema : elseSchema;
        if (branch is null)
        {
            return true;
        }

        // In the output trees if has its own result, always true, and then or else has a unit of its own.
        string branchName = conditionPassed ? "then" : "else";
        context.CompleteKeyword(true);
        context.BeginKeyword(Schema, branchName);

        int errorsBefore = context.ErrorCount;
        bool valid = context.EvaluateInPlace(branch, instance);

        // In Basic output the boolean schema false and the keyword that holds it share one unit. In the output trees each has its own.
        if (!valid && (!branch.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(
                errorsBefore,
                Schema,
                branchName,
                $"The value is {(conditionPassed ? "valid" : "not valid")} against the schema in if, and it is not valid against the schema in {branchName}.");
        }

        return valid;
    }
}
