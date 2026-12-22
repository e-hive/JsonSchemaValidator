using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords of section 11 of the Core standard, "A Vocabulary for Unevaluated Locations".
// The compiler puts them after every other keyword of their schema object, because section 11.2 and 11.3 say
// every adjacent keyword and in-place applicator must be evaluated first.

/// <summary>
/// <c>unevaluatedItems</c>. Section 11.2 of the Core standard: it applies its subschema to each item that no adjacent keyword
/// and no in-place applicator under this schema object evaluated successfully. It marks the items it evaluated successfully,
/// so that an unevaluated keyword further out sees them.
/// </summary>
internal sealed class UnevaluatedItemsKeyword : Keyword
{
    private readonly CompiledSchema itemSchema;

    public UnevaluatedItemsKeyword(CompiledSchema schema, CompiledSchema itemSchema)
        : base(schema, "unevaluatedItems")
    {
        this.itemSchema = itemSchema;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        AddAnnotation(context, instance);

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        int index = 0;
        foreach (JsonElement item in instance.EnumerateArray())
        {
            if (!context.IsItemEvaluated(index))
            {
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


        // In Basic output the boolean schema false and the keyword that holds it share one unit, at each item it rejected. In the
        // output trees each has its own.
        if (!valid && (!itemSchema.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one item that no other keyword evaluated is not valid against the schema in unevaluatedItems.");
        }

        return valid;
    }

    /// <summary>
    /// Section 11.2 of the Core standard: the annotation is true when the keyword applies its subschema to any item. It is worked
    /// out before the items are evaluated, from the same record the loop reads, in a method of its own, so that
    /// <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    private void AddAnnotation(EvaluationContext context, JsonElement instance)
    {
        if (!ProducesApplicatorAnnotation(context))
        {
            return;
        }

        for (int index = 0; index < instance.GetArrayLength(); index++)
        {
            if (!context.IsItemEvaluated(index))
            {
                context.AddAnnotation(Schema, Name, AnnotationValues.True, isMetaDataExamples: false);
                return;
            }
        }
    }
}

/// <summary>
/// <c>unevaluatedProperties</c>. Section 11.3 of the Core standard: it applies its subschema to each property that no adjacent
/// keyword and no in-place applicator under this schema object evaluated successfully. It marks the properties it evaluated
/// successfully, so that an unevaluated keyword further out sees them.
/// </summary>
internal sealed class UnevaluatedPropertiesKeyword : Keyword
{
    private readonly CompiledSchema propertySchema;

    public UnevaluatedPropertiesKeyword(CompiledSchema schema, CompiledSchema propertySchema)
        : base(schema, "unevaluatedProperties")
    {
        this.propertySchema = propertySchema;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        AddAnnotation(context, instance);

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            string name = JsonText.GetName(property);
            if (context.IsPropertyEvaluated(name))
            {
                continue;
            }

            // A name is not marked here. An instance can have one name twice, and the mark of the first member would make the loop
            // skip the second.
            if (!context.EvaluateProperty(propertySchema, property.Value, name))
            {
                if (context.ShortCircuits)
                {
                    return false;
                }

                valid = false;
            }
        }

        if (valid)
        {
            MarkPropertiesEvaluated(context, instance);
        }

        // In Basic output the boolean schema false and the keyword that holds it share one unit, at each property it rejected. In
        // the output trees each has its own.
        if (!valid && (!propertySchema.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one property that no other keyword evaluated is not valid against the schema in unevaluatedProperties.");
        }

        return valid;
    }

    /// <summary>
    /// Marks every property as evaluated, after the keyword passed: each was evaluated before the keyword ran, or passed its
    /// subschema. When the keyword failed, its schema object failed and gives its record to no other, so no mark is needed. It is a
    /// method of its own, so that <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    private static void MarkPropertiesEvaluated(EvaluationContext context, JsonElement instance)
    {
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            context.MarkPropertyEvaluated(JsonText.GetName(property));
        }
    }

    /// <summary>
    /// Section 11.3 of the Core standard: the annotation is the set of names this keyword applies its subschema to. It is worked
    /// out before the properties are evaluated, from the same record the loop reads, in a method of its own, so that
    /// <see cref="Evaluate"/>, which recursion goes through, needs no more stack. In an instance that has one name twice, the
    /// annotation names it twice, as the loop applies the subschema to both members.
    /// </summary>
    private void AddAnnotation(EvaluationContext context, JsonElement instance)
    {
        if (ProducesApplicatorAnnotation(context))
        {
            context.AddPropertyNamesAnnotation(Schema, Name, instance.EnumerateObject().Where(property => !context.IsPropertyEvaluated(JsonText.GetName(property))).ToList());
        }
    }
}
