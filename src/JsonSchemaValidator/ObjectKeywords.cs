using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace JsonSchemaValidator;

// The keywords for objects: section 6.5 of the Validation standard and section 10.3.2 of the Core standard.
// Each one ignores an instance that is not an object.

/// <summary>A property name from a schema, with what a lookup in an instance needs to know about it.</summary>
internal readonly record struct PropertyName(string Text, bool HasHalfSurrogatePair)
{
    public PropertyName(string text)
        : this(text, JsonText.HasHalfSurrogatePair(text))
    {
    }

    public bool IsIn(JsonElement instance)
    {
        return JsonText.TryGetProperty(instance, Text, HasHalfSurrogatePair, out _);
    }
}

/// <summary><c>maxProperties</c> or <c>minProperties</c>.</summary>
internal sealed class PropertyCountKeyword : Keyword
{
    private readonly bool isMaximum;
    private readonly long limit;

    public PropertyCountKeyword(CompiledSchema schema, string name, bool isMaximum, long limit)
        : base(schema, name)
    {
        this.isMaximum = isMaximum;
        this.limit = limit;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        int count = instance.GetPropertyCount();
        bool passes = isMaximum ? count <= limit : count >= limit;
        return passes || Fail(
            context,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The object has {count} property(ies). The schema allows {(isMaximum ? "at most" : "at least")} {limit}."));
    }
}

internal sealed class RequiredKeyword : Keyword
{
    // Looking up one name reads the members of the instance one after another. One pass over the members finds every name instead.
    // It costs more for each member than one lookup does, so it is used only from this many names on, and from this many reads
    // on, which is the number of names times the number of members. Measured: with names spread evenly over the
    // instance, 16 names were still slower in one pass over 10,000 members, and 20 names were not.
    private const int FewestNamesForOnePass = 20;
    private const long FewestReadsForOnePass = 256;

    private readonly PropertyName[] names;

    // The index of each name in the array above. The compiler refuses a schema that has one name twice.
    private readonly Dictionary<string, int> indexesByName = new(StringComparer.Ordinal);

    public RequiredKeyword(CompiledSchema schema, PropertyName[] names)
        : base(schema, "required")
    {
        this.names = names;
        for (int index = 0; index < names.Length; index++)
        {
            indexesByName.Add(names[index].Text, index);
        }
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        bool usesOnePass = names.Length >= FewestNamesForOnePass && (long)names.Length * instance.GetPropertyCount() >= FewestReadsForOnePass;
        bool[]? found = usesOnePass ? FindInOnePass(instance) : null;
        List<string>? missing = null;
        for (int index = 0; index < names.Length; index++)
        {
            if (found is null ? !names[index].IsIn(instance) : !found[index])
            {
                (missing ??= []).Add(names[index].Text);
            }
        }

        return missing is null
            || Fail(context, $"The object does not have the required property(ies) '{string.Join("', '", missing)}'.");
    }

    /// <summary>
    /// Reads the members of the instance once. Returns, for the index of each name, whether the instance has it, or
    /// <see langword="null"/> when the instance has a member name that is not valid UTF-8. Then each name is looked up instead, so
    /// that the result does not depend on the number of names.
    /// </summary>
    private bool[]? FindInOnePass(JsonElement instance)
    {
        bool[] found = new bool[names.Length];
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            if (JsonText.TryFindName(property, indexesByName, out int index, out bool nameIsValidUtf8))
            {
                found[index] = true;
            }
            else if (!nameIsValidUtf8)
            {
                return null;
            }
        }

        return found;
    }
}

/// <summary><c>dependentRequired</c>, or the members of <c>dependencies</c> whose values are arrays of names.</summary>
internal sealed class DependentRequiredKeyword : Keyword
{
    private readonly (PropertyName Name, PropertyName[] Required)[] dependencies;

    public DependentRequiredKeyword(CompiledSchema schema, string name, (PropertyName Name, PropertyName[] Required)[] dependencies)
        : base(schema, name)
    {
        this.dependencies = dependencies;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        List<string>? failures = null;
        foreach ((PropertyName name, PropertyName[] required) in dependencies)
        {
            if (!name.IsIn(instance))
            {
                continue;
            }

            foreach (PropertyName requiredName in required)
            {
                if (!requiredName.IsIn(instance))
                {
                    (failures ??= []).Add($"'{requiredName.Text}', which the property '{name.Text}' requires");
                }
            }
        }

        return failures is null
            || Fail(context, $"The object does not have the property(ies) {string.Join("; ", failures)}.");
    }
}

internal sealed class PropertiesKeyword : Keyword
{
    private readonly Dictionary<string, CompiledSchema> propertySchemas;

    public PropertiesKeyword(CompiledSchema schema, Dictionary<string, CompiledSchema> propertySchemas)
        : base(schema, "properties")
    {
        this.propertySchemas = propertySchemas;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            string name = JsonText.GetName(property);
            if (propertySchemas.TryGetValue(name, out CompiledSchema? propertySchema))
            {
                // Section 11 of the Core standard counts a property as evaluated only where its subschema passed.
                if (context.EvaluateProperty(propertySchema, property.Value, name))
                {
                    context.MarkPropertyEvaluated(name);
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
        }

        AddAnnotation(context, instance);

        if (!valid)
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one property is not valid against the schema properties gives for its name.");
        }

        return valid;
    }

    /// <summary>
    /// Section 10.3.2.1 of the Core standard: the annotation is the set of names this keyword matched, here in the instance's
    /// order. It is built in a method of its own, so that <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    private void AddAnnotation(EvaluationContext context, JsonElement instance)
    {
        if (ProducesApplicatorAnnotation(context))
        {
            context.AddPropertyNamesAnnotation(Schema, Name, instance.EnumerateObject().Where(property => propertySchemas.ContainsKey(JsonText.GetName(property))).ToList());
        }
    }
}

/// <summary>
/// The part of draft-03 <c>properties</c> that reads <c>"required": true</c> in the schema of each property it names. Section 5.7 of
/// the draft-03 standard: "This attribute indicates if the instance must have a value, and not be undefined." A property counts as
/// required when its schema has <c>"required": true</c>, or when a schema that replaces it or that it extends has it: the target of
/// its <c>$ref</c> (section 5.28: the validator "SHOULD replace the current schema with the schema referenced") and the schemas of its
/// <c>extends</c> (section 5.26: "validating an instance against all constraints in the extending schema as well as the extended
/// schema(s)"). Those are read when the instance is evaluated, so a reference resolved after compilation counts.
/// </summary>
internal sealed class BooleanRequiredKeyword : Keyword
{
    private readonly (PropertyName Name, CompiledSchema PropertySchema)[] propertySchemas;

    public BooleanRequiredKeyword(CompiledSchema schema, (PropertyName Name, CompiledSchema PropertySchema)[] propertySchemas)
        : base(schema, "properties")
    {
        this.propertySchemas = propertySchemas;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        List<string>? missing = null;
        foreach ((PropertyName name, CompiledSchema propertySchema) in propertySchemas)
        {
            if (!name.IsIn(instance) && IsRequired(propertySchema, []))
            {
                (missing ??= []).Add(name.Text);
            }
        }

        return missing is null
            || Fail(context, $"The object does not have the property(ies) '{string.Join("', '", missing)}', whose schema in properties says \"required\": true.");
    }

    private static bool IsRequired(CompiledSchema propertySchema, HashSet<CompiledSchema> visited)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (propertySchema.IsRequired)
        {
            return true;
        }

        // Only a schema whose dialect reads required as a boolean passes the question on. A cycle of $ref and extends is refused before
        // evaluation, and the visited set guards against one all the same.
        if (!propertySchema.Resource.Resource.Dialect.RequiredIsBooleanInPropertySchema || !visited.Add(propertySchema))
        {
            return false;
        }

        foreach (Keyword keyword in propertySchema.Keywords)
        {
            if (keyword is ReferenceKeyword { Target: CompiledSchema target } && IsRequired(target, visited))
            {
                return true;
            }

            if (keyword is AllOfKeyword { Name: "extends" } extends && extends.Branches.Any(branch => IsRequired(branch, visited)))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class PatternPropertiesKeyword : Keyword
{
    private readonly (EcmaScriptRegularExpression RegularExpression, CompiledSchema PropertySchema)[] patterns;

    public PatternPropertiesKeyword(CompiledSchema schema, (EcmaScriptRegularExpression RegularExpression, CompiledSchema PropertySchema)[] patterns)
        : base(schema, "patternProperties")
    {
        this.patterns = patterns;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            string name = JsonText.GetName(property);
            bool matched = false;
            bool propertyValid = true;
            foreach ((EcmaScriptRegularExpression regularExpression, CompiledSchema propertySchema) in patterns)
            {
                if (regularExpression.IsMatch(name))
                {
                    matched = true;
                    propertyValid &= context.EvaluateProperty(propertySchema, property.Value, name);
                }
            }

            // Flag stops only after every pattern that matches the name was applied. The patterns are in the order of the members of
            // the schema, and that order must not decide whether evaluation comes to a loop of references before it stops.
            if (!propertyValid && context.ShortCircuits)
            {
                return false;
            }

            // Section 11 of the Core standard counts a property as evaluated only where its subschemas passed.
            if (matched && propertyValid)
            {
                context.MarkPropertyEvaluated(name);
            }

            valid &= propertyValid;
        }

        AddAnnotation(context, instance);

        if (!valid)
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one property is not valid against a schema patternProperties gives for its name.");
        }

        return valid;
    }

    /// <summary>
    /// Section 10.3.2.2 of the Core standard: the annotation is the set of names this keyword matched. It is built in a method of
    /// its own, so that <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    private void AddAnnotation(EvaluationContext context, JsonElement instance)
    {
        if (ProducesApplicatorAnnotation(context))
        {
            context.AddPropertyNamesAnnotation(
                Schema,
                Name,
                instance.EnumerateObject().Where(property => patterns.Any(pattern => pattern.RegularExpression.IsMatch(JsonText.GetName(property)))).ToList());
        }
    }
}

/// <summary>
/// <c>additionalProperties</c>. It applies to the properties that <c>properties</c> and <c>patternProperties</c>
/// in the same schema do not name.
/// </summary>
internal sealed class AdditionalPropertiesKeyword : Keyword
{
    private readonly CompiledSchema propertySchema;
    private readonly HashSet<string> namedProperties;
    private readonly EcmaScriptRegularExpression[] namePatterns;

    public AdditionalPropertiesKeyword(CompiledSchema schema, CompiledSchema propertySchema, HashSet<string> namedProperties, EcmaScriptRegularExpression[] namePatterns)
        : base(schema, "additionalProperties")
    {
        this.propertySchema = propertySchema;
        this.namedProperties = namedProperties;
        this.namePatterns = namePatterns;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            string name = JsonText.GetName(property);
            if (namedProperties.Contains(name) || MatchesAPattern(name))
            {
                continue;
            }

            // Section 11 of the Core standard counts a property as evaluated only where its subschema passed.
            if (context.EvaluateProperty(propertySchema, property.Value, name))
            {
                context.MarkPropertyEvaluated(name);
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

        AddAnnotation(context, instance);

        // In Basic output the boolean schema false and the keyword that holds it share one unit, at each property it rejected. In
        // the output trees each has its own.
        if (!valid && (!propertySchema.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one additional property is not valid against the schema in additionalProperties.");
        }

        return valid;
    }

    /// <summary>
    /// Section 10.3.2.3 of the Core standard: the annotation is the set of names this keyword applied its subschema to. It is
    /// built in a method of its own, so that <see cref="Evaluate"/>, which recursion goes through, needs no more stack.
    /// </summary>
    private void AddAnnotation(EvaluationContext context, JsonElement instance)
    {
        if (ProducesApplicatorAnnotation(context))
        {
            context.AddPropertyNamesAnnotation(
                Schema,
                Name,
                instance.EnumerateObject().Where(property => !namedProperties.Contains(JsonText.GetName(property)) && !MatchesAPattern(JsonText.GetName(property))).ToList());
        }
    }

    private bool MatchesAPattern(string name)
    {
        foreach (EcmaScriptRegularExpression namePattern in namePatterns)
        {
            if (namePattern.IsMatch(name))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// <c>propertyNames</c>. Each property name is evaluated as a string instance.
/// The place in the instance of a failure is the place of the property that has the name.
/// </summary>
internal sealed class PropertyNamesKeyword : Keyword
{
    private readonly CompiledSchema nameSchema;

    public PropertyNamesKeyword(CompiledSchema schema, CompiledSchema nameSchema)
        : base(schema, "propertyNames")
    {
        this.nameSchema = nameSchema;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        // The schema true passes every name. In the output trees it still has a unit for each name.
        if (instance.ValueKind != JsonValueKind.Object || (nameSchema.BooleanValue == true && !context.BuildsOutputTree))
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach (JsonProperty property in instance.EnumerateObject())
        {
            // The name as a JSON string, built from the name's own text so that every escape in it is kept.
            ReadOnlySpan<byte> rawName = JsonMarshal.GetRawUtf8PropertyName(property);
            byte[] nameJson = new byte[rawName.Length + 2];
            nameJson[0] = (byte)'"';
            rawName.CopyTo(nameJson.AsSpan(1));
            nameJson[^1] = (byte)'"';

            using JsonDocument nameDocument = JsonDocument.Parse(nameJson);
            valid &= context.EvaluatePropertyName(nameSchema, nameDocument.RootElement, JsonText.GetName(property));
        }

        // In Basic output the boolean schema false and the keyword that holds it share one unit, at each property it rejected. In
        // the output trees each has its own.
        if (!valid && (!nameSchema.IsFalse || context.BuildsOutputTree))
        {
            context.InsertError(errorsBefore, Schema, Name, "At least one property name is not valid against the schema in propertyNames.");
        }

        return valid;
    }
}

/// <summary><c>dependentSchemas</c>, or the members of <c>dependencies</c> whose values are schemas.</summary>
internal sealed class DependentSchemasKeyword : Keyword
{
    private readonly (PropertyName Name, CompiledSchema DependentSchema)[] dependencies;

    public DependentSchemasKeyword(CompiledSchema schema, string name, (PropertyName Name, CompiledSchema DependentSchema)[] dependencies)
        : base(schema, name)
    {
        this.dependencies = dependencies;
    }

    public override bool Evaluate(EvaluationContext context, JsonElement instance)
    {
        if (instance.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        int errorsBefore = context.ErrorCount;
        bool valid = true;
        foreach ((PropertyName name, CompiledSchema dependentSchema) in dependencies)
        {
            if (name.IsIn(instance))
            {
                valid &= context.EvaluateInPlace(dependentSchema, instance);
            }
        }

        if (!valid)
        {
            context.InsertError(errorsBefore, Schema, Name, $"The object is not valid against a schema {Name} gives for a property it has.");
        }

        return valid;
    }
}
