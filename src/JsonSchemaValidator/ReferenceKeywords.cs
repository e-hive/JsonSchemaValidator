using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// <c>$ref</c>, <c>$dynamicRef</c> or <c>$recursiveRef</c>: the applicators of section 8.2.3 of the Core standard and section 8.2.4
/// of the 2019-09 Core standard. Their result is the result of the schema they name. In 2020-12 and 2019-09 other keywords in the
/// same schema apply too. In draft-07, draft-06, draft-04 and draft-03 they are ignored: section 8.3 of the draft-07 Core standard, and
/// <see cref="DialectDescription.SelectKeywords"/>.
/// </summary>
internal sealed class ReferenceKeyword : Keyword
{
    private readonly SchemaReference reference;
    private readonly CompiledSchema? target;

    /// <param name="schema">The schema the keyword is in.</param>
    /// <param name="reference">The keyword as the registry found it.</param>
    /// <param name="target">
    /// The schema the URI names. For <c>$dynamicRef</c>, the schema it first resolves to.
    /// <see langword="null"/> only for a reference in a schema that evaluation cannot reach, whose URI names no schema.
    /// The eager check refuses any schema that can reach such a reference.
    /// </param>
    public ReferenceKeyword(CompiledSchema schema, SchemaReference reference, CompiledSchema? target)
        : base(schema, reference.KeywordName)
    {
        this.reference = reference;
        this.target = target;
    }

    /// <summary>The schema the URI names, or <see langword="null"/> when it names none.</summary>
    public CompiledSchema? Target => target;

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (target is null)
        {
            throw new InvalidOperationException(
                $"The reference at '{reference.AbsoluteKeywordLocation}' names no schema and was reached all the same. This is a fault in the library.");
        }

        // Section 8.2.3.2 of the Core standard: when the first target was named by $dynamicAnchor, the target is the schema with that
        // $dynamicAnchor in the outermost schema resource of the dynamic scope that has one.
        CompiledSchema applied = target;
        if (reference.DynamicAnchorName is string name)
        {
            applied = context.FindDynamicAnchor(name) ?? target;
        }
        else if (reference.ResolvesThroughRecursiveAnchor)
        {
            // Section 8.2.4.2 of the 2019-09 Core standard: "Simply stated, a "$recursiveRef" behaves identically to "$ref", except when
            // its target schema contains "$recursiveAnchor" with a value of true. In that case, the dynamic scope is examined to determine
            // a new base URI, and the URI-reference in "$recursiveRef" is re-evaluated against that base URI." Section 8.2.4.2.2:
            // "If no such schema exists, then the base URI is unchanged." The value is always "#", so the target is a resource root.
            applied = context.FindRecursiveAnchorTarget() ?? target;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = context.EvaluateReference(this, applied, instance);

        // In Basic output the boolean schema false and the keyword that names it share one unit, as for a keyword whose value is
        // one schema. In the output trees each has its own.
        if (!valid && (!applied.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, DescribeFailure(applied));
        }

        return valid;
    }

    /// <summary>
    /// The message of a reference that failed. When the dynamic scope led to another schema than the one the URI names, the message
    /// names the schema that was applied, because the one the URI names was not applied.
    /// </summary>
    private string DescribeFailure(CompiledSchema applied)
    {
        return applied == target
            ? $"The value is not valid against the schema that {Name} names, '{reference.AbsoluteUriText}'."
            : $"The value is not valid against the schema that {Name} resolves to in the dynamic scope, '{EvaluationContext.GetAbsoluteKeywordLocation(applied, null)}'.";
    }
}
