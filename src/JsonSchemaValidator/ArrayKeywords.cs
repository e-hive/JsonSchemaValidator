using System.Globalization;
using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords for arrays: section 6.4 of the Validation standard and section 10.3.1 of the Core standard.
// Each one ignores an instance that is not an array.

/// <summary><c>maxItems</c> or <c>minItems</c>.</summary>
internal sealed class ItemCountKeyword : Keyword
{
    private readonly bool isMaximum;
    private readonly long limit;

    public ItemCountKeyword(CompiledSchema schema, string name, bool isMaximum, long limit)
        : base(schema, name)
    {
        this.isMaximum = isMaximum;
        this.limit = limit;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        int count = instance.GetArrayLength();
        bool passes = isMaximum ? count <= limit : count >= limit;
        return passes || Fail(
            context,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The array has {count} item(s). The schema allows {(isMaximum ? "at most" : "at least")} {limit}."));
    }
}

/// <summary><c>uniqueItems</c> with the value <c>true</c>. With <c>false</c> the keyword checks nothing and is not kept.</summary>
internal sealed class UniqueItemsKeyword : Keyword
{
    public UniqueItemsKeyword(CompiledSchema schema)
        : base(schema, "uniqueItems")
    {
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array || instance.GetArrayLength() < 2)
        {
            return true;
        }

        Dictionary<JsonElement, int> firstIndexes = new(JsonEquality.Instance);
        int index = 0;
        foreach (JsonElement item in instance.EnumerateArray())
        {
            if (!firstIndexes.TryAdd(item, index))
            {
                return Fail(
                    context,
                    string.Create(CultureInfo.InvariantCulture, $"The items at index {firstIndexes[item]} and index {index} are equal. The schema requires unique items."));
            }

            index++;
        }

        return true;
    }
}

/// <summary>
/// The keyword whose array of schemas applies to the items by position: <c>prefixItems</c> in 2020-12, or <c>items</c> with an
/// array value in 2019-09, draft-07 and draft-06. <see cref="DialectDescription.PositionalItemsKeyword"/> names it.
/// </summary>
internal sealed class PrefixItemsKeyword : Keyword
{
    private readonly CompiledSchema[] itemSchemas;

    public PrefixItemsKeyword(CompiledSchema schema, string name, CompiledSchema[] itemSchemas)
        : base(schema, name)
    {
        this.itemSchemas = itemSchemas;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        int index = 0;
        foreach (JsonElement item in instance.EnumerateArray())
        {
            if (index >= itemSchemas.Length)
            {
                break;
            }

            // Section 11 of the Core standard counts an item as evaluated only where its subschema passed.
            if (context.EvaluateItem(itemSchemas[index], item, index))
            {
                context.MarkItemEvaluated(index);
            }
            else
            {
                if (context.ShortCircuits)
                {
                    return false;
                }

                valid = false;
            }

            index++;
        }

        AddAnnotation(context, index);

        if (!valid)
        {
            context.InsertError(errorsBefore, Schema, Name, $"At least one item is not valid against the schema {Name} gives for its position.");
        }

        return valid;
    }

    /// <summary>
    /// Section 10.3.1.1 of the Core standard: the annotation is the largest index the keyword applied a subschema to. It may be
    /// true when that is every index, and this library always gives the number. It is added in a method of its own, so that
    /// <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="appliedCount">How many items the keyword applied a subschema to.</param>
    private void AddAnnotation(EvaluationContext context, int appliedCount)
    {
        if (appliedCount > 0 && ProducesApplicatorAnnotation(context))
        {
            context.AddAnnotation(Schema, Name, AnnotationValues.FromIndex(appliedCount - 1), isMetaDataExamples: false);
        }
    }
}

/// <summary>
/// The keyword whose one schema applies to every item after the ones the positional keyword in the same schema covers:
/// <c>items</c> in 2020-12, or <c>additionalItems</c> in 2019-09, draft-07 and draft-06. Also <c>items</c> with one schema in those three
/// dialects, which covers every item.
/// </summary>
internal sealed class ItemsKeyword : Keyword
{
    private readonly CompiledSchema itemSchema;
    private readonly int prefixItemCount;

    public ItemsKeyword(CompiledSchema schema, string name, CompiledSchema itemSchema, int prefixItemCount)
        : base(schema, name)
    {
        this.itemSchema = itemSchema;
        this.prefixItemCount = prefixItemCount;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        int index = 0;
        foreach (JsonElement item in instance.EnumerateArray())
        {
            if (index >= prefixItemCount)
            {
                // Section 11 of the Core standard counts an item as evaluated only where its subschema passed.
                if (context.EvaluateItem(itemSchema, item, index))
                {
                    context.MarkItemEvaluated(index);
                }
                else
                {
                    if (context.ShortCircuits)
                    {
                        return false;
                    }

                    valid = false;
                }
            }

            index++;
        }

        AddAnnotation(context, index);

        // In Basic output the boolean schema false and the keyword that holds it share one unit, at each item it rejected. In the
        // output trees each has its own.
        if (!valid && (!itemSchema.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, $"At least one item is not valid against the schema in {Name}.");
        }

        return valid;
    }

    /// <summary>
    /// Section 10.3.1.2 of the Core standard: the annotation is true when the keyword applied its subschema to any item. It is
    /// added in a method of its own, so that <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="itemCount">The number of items in the array.</param>
    private void AddAnnotation(EvaluationContext context, int itemCount)
    {
        if (itemCount > prefixItemCount && ProducesApplicatorAnnotation(context))
        {
            context.AddAnnotation(Schema, Name, AnnotationValues.True, isMetaDataExamples: false);
        }
    }
}

/// <summary>
/// <c>contains</c>, with <c>minContains</c> and <c>maxContains</c> from the same schema.
/// The standard makes the two limits depend on <c>contains</c>. Without it they check nothing.
/// </summary>
internal sealed class ContainsKeyword : Keyword
{
    private readonly CompiledSchema itemSchema;
    private readonly long? minimum;
    private readonly long? maximum;
    private readonly bool evaluatesItems;

    /// <param name="schema">The schema the keyword is in.</param>
    /// <param name="itemSchema">The schema of <c>contains</c>.</param>
    /// <param name="minimum">The value of <c>minContains</c>, or <see langword="null"/>.</param>
    /// <param name="maximum">The value of <c>maxContains</c>, or <see langword="null"/>.</param>
    /// <param name="evaluatesItems">Whether the items that matched count as evaluated for <c>unevaluatedItems</c>. <see cref="DialectDescription.ContainsEvaluatesItems"/>.</param>
    public ContainsKeyword(CompiledSchema schema, CompiledSchema itemSchema, long? minimum, long? maximum, bool evaluatesItems)
        : base(schema, "contains")
    {
        this.itemSchema = itemSchema;
        this.minimum = minimum;
        this.maximum = maximum;
        this.evaluatesItems = evaluatesItems;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            // In the output trees contains, minContains and maxContains each have a unit, which passes for an instance that is not an array.
            context.CompleteKeyword(true);
            AddLimitResult(context, "minContains", minimum, null);
            AddLimitResult(context, "maxContains", maximum, null);
            return true;
        }

        // An item that does not match is not a reason the instance is not valid, so it gets no output unit.
        // Section 10.3.1.3 of the Core standard: the subschema is applied to every item, also after the first match.
        long matches = 0;
        int index = 0;
        List<int>? matchedIndexes = evaluatesItems && ProducesApplicatorAnnotation(context) ? [] : null;
        context.BeginWithoutErrors();
        foreach (JsonElement item in instance.EnumerateArray())
        {
            // Section 10.3.1.3 of the Core standard: the annotation of contains is the indexes of the items that matched.
            // Section 9.3.1.4 of the 2019-09 Core standard gives contains no annotation, so there it marks nothing.
            if (context.EvaluateItem(itemSchema, item, index))
            {
                matches++;
                matchedIndexes?.Add(index);
                if (evaluatesItems)
                {
                    context.MarkItemEvaluated(index);
                }
            }

            index++;
        }

        context.EndWithoutErrors();

        // Section 10.3.1.3 of the Core standard: "The annotation MUST be present if the instance array to which this keyword's
        // schema applies is empty." It is produced also when contains fails.
        if (matchedIndexes is not null)
        {
            context.AddIndexesAnnotation(Schema, Name, matchedIndexes);
        }

        bool containsValid = matches > 0 || minimum == 0;
        if (!containsValid)
        {
            Fail(context, "No item is valid against the schema in contains.");
        }

        context.CompleteKeyword(containsValid);
        bool minimumValid = AddLimitResult(
            context,
            "minContains",
            minimum,
            minimum is long minimumValue && matches < minimumValue
                ? string.Create(CultureInfo.InvariantCulture, $"{matches} item(s) are valid against the schema in contains. The schema requires at least {minimumValue}.")
                : null);
        bool maximumValid = AddLimitResult(
            context,
            "maxContains",
            maximum,
            maximum is long maximumValue && matches > maximumValue
                ? string.Create(CultureInfo.InvariantCulture, $"{matches} item(s) are valid against the schema in contains. The schema allows at most {maximumValue}.")
                : null);

        return containsValid && minimumValid && maximumValid;
    }

    /// <summary>
    /// Gives the result of <c>minContains</c> or <c>maxContains</c>, when the schema has it: its output unit when it failed, and in
    /// the output trees a unit of its own whether it failed or not. Returns whether it passed.
    /// </summary>
    private bool AddLimitResult(EvaluationContext context, string keywordName, long? limit, string? error)
    {
        if (limit is null)
        {
            return true;
        }

        context.BeginKeyword(Schema, keywordName);
        if (error is not null)
        {
            context.AddError(Schema, keywordName, error);
        }

        context.CompleteKeyword(error is null);
        return error is null;
    }
}
