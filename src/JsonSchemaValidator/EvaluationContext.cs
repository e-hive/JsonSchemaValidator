using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// The state of one call to <see cref="Validator.Evaluate(Uri, JsonElement, OutputFormat)"/> or
/// <see cref="Validator.Evaluate(Uri, JsonElement)"/>: the current place in the instance and the output so far.
/// One context is used by one thread.
/// <para>
/// Keywords call the same methods in every output format. What sits behind them is chosen once, when the context is made. The
/// two-argument call keeps the flat list of error units of Basic output and nothing else. Basic from the overload keeps that list
/// and a flat list of retained annotations. Detailed and Verbose build a tree of <see cref="OutputNode"/> and also keep the
/// retained annotations of <c>examples</c>, which <see cref="EvaluationResult.GetExamples"/> reads. Flag keeps nothing. It stops
/// evaluating a schema object at its first failed keyword, and most keywords that hold schemas as soon as their result is known.
/// </para>
/// </summary>
internal class EvaluationContext
{
    private const string FalseSchemaError = "The schema is false, so no value is valid here.";

    private readonly List<OutputUnit> errors = [];
    private readonly List<InstanceStep> instancePath = [];
    private readonly CompiledSchema rootSchema;

    // The dynamic scope of section 7.1 of the Core standard: the schema resources on the path evaluation took, outermost first,
    // with no resource twice in a row.
    private readonly List<CompiledResource> dynamicScope = [];

    // The reference keywords on the path evaluation took, outermost first. The keyword location of a unit is built from them.
    private readonly List<ReferenceStep> referencePath = [];

    // The distinct resources in the dynamic scope. Along one path of evaluation this set only grows, in the order the resources
    // were first entered, and that order is all a $dynamicRef depends on: it takes the outermost resource with the anchor.
    private readonly HashSet<CompiledResource> resourcesInDynamicScope = [];

    // The reference keywords on the path, by the schema each applied, the depth in the instance it applied it at, and the count of
    // distinct resources in the dynamic scope then. Section 9.4.1 of the Core standard: a schema must not run into an endless loop.
    // Two entries on one path with the same three values apply the same schema at the same place with the same dynamic scope, so
    // evaluation would repeat itself for ever. The count is at most the number of resources, so a true loop still repeats an entry.
    // The fourth value is the outermost schema with "$recursiveAnchor": true on the path, which is what a $recursiveRef depends on.
    // Along one path it changes at most once, from none to one schema, so a true loop still repeats an entry.
    private readonly HashSet<(CompiledSchema Target, int InstanceDepth, int ResourcesInDynamicScope, CompiledSchema? OutermostRecursiveAnchor)> activeReferences = [];

    // Section 8.2.4.2.2 of the 2019-09 Core standard: the outermost schema in the dynamic scope that has "$recursiveAnchor": true,
    // or null. The dynamic scope there is the schemas on the path evaluation took, so this is the first such schema evaluation entered.
    private CompiledSchema? outermostRecursiveAnchor;

    // While a schema resource is checked against its meta-schema: the places of the resources embedded in it, below the current
    // place. Section 9.3.3 of the Core standard: each is checked on its own, so evaluation does not look into it here.
    private EmbeddedResourcePlaces? embeddedResourcePlaces;

    private int withoutErrorsDepth;

    // Whether any schema evaluation can reach has unevaluatedItems or unevaluatedProperties. The loader decides it before
    // evaluation starts. When it is false, nothing below is touched and no record of evaluated locations is made.
    private readonly bool tracksEvaluatedLocations;

    // Whether the schema object being evaluated at the current place must keep a record of what it evaluated: it has an
    // unevaluated keyword itself, or a schema object above it at the same place in the instance has one. Section 11 of the Core standard.
    private bool collectsEvaluatedLocations;

    // The record of the schema object being evaluated at the current place. Made on the first property or item it marks.
    private EvaluatedLocations? evaluatedLocations;

    // The format asked for, or null for the two-argument Evaluate, which gives Basic output without annotations.
    private readonly OutputFormat? outputFormat;

    // Whether the flat list of error units of Basic output is kept: in the two-argument call and with Basic.
    private readonly bool keepsErrorList;

    // Whether annotations are collected: with Basic, Detailed and Verbose from the overload.
    private readonly bool collectsAnnotations;

    // Whether the tree of OutputNode is built: with Detailed and Verbose.
    private readonly bool buildsOutputTree;

    // Section 12.4.1 of the Core standard: with Flag, evaluation may stop as soon as the result is known.
    private readonly bool shortCircuits;

    // The annotations retained so far, in evaluation order. Section 7.7.1.2 of the Core standard: when a schema object fails,
    // the ones added since it started are removed. With Detailed and Verbose only the Meta-Data examples are kept here.
    // Null when annotations are not collected.
    private readonly List<RetainedAnnotation>? retainedAnnotations;

    // How many propertyNames are being evaluated, one inside another. No annotation is collected under propertyNames, because the
    // standard gives a property name no place in the instance.
    private int propertyNamesDepth;

    // With Detailed and Verbose: the node of the schema object being evaluated, the node of its keyword being evaluated, and
    // whether that keyword's node already has its result.
    private OutputNode? currentSchemaNode;
    private OutputNode? currentKeywordNode;
    private bool currentKeywordComplete;

    public EvaluationContext(CompiledSchema rootSchema)
        : this(rootSchema, embeddedResourcePlaces: null)
    {
    }

    /// <param name="rootSchema">The schema to evaluate against.</param>
    /// <param name="embeddedResourcePlaces">
    /// When the instance is a schema resource checked against its meta-schema, the places of the resources embedded in it.
    /// Evaluation counts each of those places as valid without looking into it. <see langword="null"/> otherwise.
    /// </param>
    public EvaluationContext(CompiledSchema rootSchema, EmbeddedResourcePlaces? embeddedResourcePlaces)
        : this(rootSchema, embeddedResourcePlaces, outputFormat: null)
    {
    }

    private EvaluationContext(CompiledSchema rootSchema, EmbeddedResourcePlaces? embeddedResourcePlaces, OutputFormat? outputFormat)
    {
        this.rootSchema = rootSchema;
        this.embeddedResourcePlaces = embeddedResourcePlaces;
        tracksEvaluatedLocations = rootSchema.UnevaluatedKeywordReachable;
        this.outputFormat = outputFormat;
        keepsErrorList = outputFormat is null or OutputFormat.Basic;
        collectsAnnotations = outputFormat is OutputFormat.Basic or OutputFormat.Detailed or OutputFormat.Verbose;
        buildsOutputTree = outputFormat is OutputFormat.Detailed or OutputFormat.Verbose;
        shortCircuits = outputFormat is OutputFormat.Flag;
        retainedAnnotations = collectsAnnotations ? [] : null;
    }

    /// <summary>
    /// Makes the context of one call to <see cref="Validator.Evaluate(Uri, JsonElement)"/>, when <paramref name="outputFormat"/> is
    /// <see langword="null"/>, or of one call to <see cref="Validator.Evaluate(Uri, JsonElement, OutputFormat)"/>.
    /// </summary>
    public static EvaluationContext Create(CompiledSchema rootSchema, OutputFormat? outputFormat)
    {
        return outputFormat is null ? new EvaluationContext(rootSchema) : new EvaluationContextWithOutputFormat(rootSchema, outputFormat.Value);
    }

    /// <summary>The count of output units so far. A keyword reads it before it evaluates the schemas it holds.</summary>
    public int ErrorCount => errors.Count;

    /// <summary>
    /// Whether an annotation produced at the current place is collected. A keyword whose annotation costs work to build, such as
    /// the names of <c>properties</c>, builds it only then. It is <see langword="false"/> under <c>propertyNames</c>.
    /// </summary>
    public bool CollectsAnnotations => collectsAnnotations && propertyNamesDepth == 0;

    /// <summary>
    /// Whether evaluation may stop as soon as the result is known, as section 12.4.1 of the Core standard allows for Flag.
    /// Where it stops is not specified.
    /// </summary>
    public bool ShortCircuits => shortCircuits;

    /// <summary>
    /// Whether <c>anyOf</c> may leave out the branches after the first that passes. It may not while a record of evaluated
    /// locations is kept at the current place: the branches left can still evaluate more properties or items, and an unevaluated
    /// keyword reads that record.
    /// </summary>
    public bool ShortCircuitsAfterPass => shortCircuits && !collectsEvaluatedLocations;

    /// <summary>
    /// Whether the output tree of the Detailed and Verbose formats is built. Then every schema applied has a node, also the
    /// <c>true</c> schema of <c>propertyNames</c>, and a keyword whose one schema is <c>false</c> gives its own message too.
    /// </summary>
    public bool BuildsOutputTree => buildsOutputTree;

    /// <summary>Evaluates the whole instance against the root schema.</summary>
    public EvaluationResult EvaluateRoot(JsonElement instance)
    {
        if (buildsOutputTree)
        {
            return EvaluateRootAsTree(instance);
        }

        bool valid = EvaluateInPlace(rootSchema, instance);
        if (keepsErrorList)
        {
            if (valid && errors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The instance is valid and {errors.Count} output unit(s) were left behind. This is a fault in the library.");
            }

            if (!valid && errors.Count == 0)
            {
                throw new InvalidOperationException("The instance is not valid and no output unit says why. This is a fault in the library.");
            }
        }

        switch (outputFormat)
        {
            case null:
                return new EvaluationResult(valid, errors.ToArray());
            case OutputFormat.Flag:
                return new EvaluationResult(valid, OutputFormat.Flag, annotationsCollected: false, [], [], []);
            default:
                OutputUnit[] annotations = valid ? retainedAnnotations!.Select(annotation => annotation.Unit).ToArray() : [];
                return new EvaluationResult(valid, OutputFormat.Basic, annotationsCollected: true, errors.ToArray(), annotations, GetExamplesAnnotations(valid));
        }
    }

    private EvaluationResult EvaluateRootAsTree(JsonElement instance)
    {
        // The root schema's node is the one nested result of this holder, which stands for the top object of the output.
        OutputNode holder = new(string.Empty, string.Empty, string.Empty);
        currentKeywordNode = holder;
        currentKeywordComplete = false;
        bool valid = EvaluateInPlace(rootSchema, instance);
        OutputNode rootNode = holder.NestedResults[0];
        if (rootNode.Valid != valid)
        {
            throw new InvalidOperationException("The output tree and the evaluation disagree about the result. This is a fault in the library.");
        }

        OutputUnit[] units;
        if (rootSchema.BooleanValue is not null)
        {
            // A boolean root schema has no keywords. The schema false is its own one unit, the one Basic gives.
            units = valid ? [] : [rootNode.ToUnit()];
        }
        else
        {
            units = outputFormat == OutputFormat.Verbose ? OutputNode.ToVerboseUnits(rootNode) : OutputNode.ToDetailedUnits(rootNode, valid);
        }

        if (!valid && units.Length == 0)
        {
            throw new InvalidOperationException("The instance is not valid and no output unit says why. This is a fault in the library.");
        }

        return new EvaluationResult(
            valid,
            outputFormat!.Value,
            annotationsCollected: true,
            valid ? [] : units,
            valid ? units : [],
            GetExamplesAnnotations(valid));
    }

    private OutputUnit[] GetExamplesAnnotations(bool valid)
    {
        return valid
            ? retainedAnnotations!.Where(annotation => annotation.IsMetaDataExamples).Select(annotation => annotation.Unit).ToArray()
            : [];
    }

    /// <summary>
    /// Evaluates a schema against the instance at the current place. This is the code of the two-argument Evaluate. The overload
    /// with an output format runs <see cref="EvaluationContextWithOutputFormat.EvaluateInPlace"/> instead, so that this method
    /// needs no check for a format and no more stack for each schema object.
    /// </summary>
    public virtual bool EvaluateInPlace(CompiledSchema schema, JsonElement instance)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();

        if (schema.BooleanValue is bool booleanValue)
        {
            if (!booleanValue)
            {
                AddError(schema, null, FalseSchemaError);
            }

            return booleanValue;
        }

        bool entersResource = dynamicScope.Count == 0 || dynamicScope[^1] != schema.Resource;
        bool firstInDynamicScope = false;
        if (entersResource)
        {
            dynamicScope.Add(schema.Resource);
            firstInDynamicScope = resourcesInDynamicScope.Add(schema.Resource);
        }

        bool setsOutermostRecursiveAnchor = schema.HasRecursiveAnchor && outermostRecursiveAnchor is null;
        if (setsOutermostRecursiveAnchor)
        {
            outermostRecursiveAnchor = schema;
        }

        bool parentCollects = collectsEvaluatedLocations;
        EvaluatedLocations? parentLocations = evaluatedLocations;
        if (tracksEvaluatedLocations)
        {
            // Each schema object starts a record of its own, so that a record never leaks sideways or downward.
            collectsEvaluatedLocations = parentCollects || schema.HasUnevaluatedKeyword;
            evaluatedLocations = null;
        }

        bool valid = true;
        foreach (Keyword keyword in schema.Keywords)
        {
            // Every keyword runs, also after a failure, so that the result holds every failure.
            valid &= keyword.Evaluate(this, instance);
        }

        if (tracksEvaluatedLocations)
        {
            EvaluatedLocations? ownLocations = evaluatedLocations;
            collectsEvaluatedLocations = parentCollects;
            evaluatedLocations = parentLocations;

            // Section 7.7.1.2 of the Core standard: a schema object that failed produces no annotations.
            // Section 7.7.1.3: one that passed gives its record to the schema object that applied it in place.
            if (valid && parentCollects && ownLocations is not null)
            {
                if (evaluatedLocations is null)
                {
                    evaluatedLocations = ownLocations;
                }
                else
                {
                    evaluatedLocations.AddFrom(ownLocations);
                }
            }
        }

        if (setsOutermostRecursiveAnchor)
        {
            outermostRecursiveAnchor = null;
        }

        if (entersResource)
        {
            dynamicScope.RemoveAt(dynamicScope.Count - 1);
            if (firstInDynamicScope)
            {
                resourcesInDynamicScope.Remove(schema.Resource);
            }
        }

        return valid;
    }

    /// <summary>
    /// Evaluates a schema at the current place and gives nothing it evaluated to the schema object above it.
    /// For <c>not</c>, which section 11 of the Core standard leaves out of the in-place applicators that give annotations.
    /// </summary>
    public bool EvaluateInPlaceWithoutEvaluatedLocations(CompiledSchema schema, JsonElement instance)
    {
        if (!tracksEvaluatedLocations)
        {
            return EvaluateInPlace(schema, instance);
        }

        bool parentCollects = collectsEvaluatedLocations;
        EvaluatedLocations? parentLocations = evaluatedLocations;
        collectsEvaluatedLocations = false;
        evaluatedLocations = null;
        bool valid = EvaluateInPlace(schema, instance);
        collectsEvaluatedLocations = parentCollects;
        evaluatedLocations = parentLocations;
        return valid;
    }

    /// <summary>Marks a property of the instance at the current place as evaluated successfully, when a record is kept here.</summary>
    public void MarkPropertyEvaluated(string propertyName)
    {
        if (collectsEvaluatedLocations)
        {
            (evaluatedLocations ??= new EvaluatedLocations()).AddProperty(propertyName);
        }
    }

    /// <summary>Marks an item of the instance at the current place as evaluated successfully, when a record is kept here.</summary>
    public void MarkItemEvaluated(int index)
    {
        if (collectsEvaluatedLocations)
        {
            (evaluatedLocations ??= new EvaluatedLocations()).AddItem(index);
        }
    }

    /// <summary>
    /// Whether the schema object being evaluated, its adjacent keywords and the in-place applicators under it evaluated
    /// the property successfully. Only an unevaluated keyword asks, and its schema object always keeps a record.
    /// </summary>
    public bool IsPropertyEvaluated(string propertyName)
    {
        return evaluatedLocations is not null && evaluatedLocations.HasProperty(propertyName);
    }

    /// <summary>The same as <see cref="IsPropertyEvaluated"/>, for an item.</summary>
    public bool IsItemEvaluated(int index)
    {
        return evaluatedLocations is not null && evaluatedLocations.HasItem(index);
    }

    /// <summary>
    /// Applies the schema a reference keyword names to the instance at the current place.
    /// </summary>
    /// <exception cref="InvalidSchemaException">
    /// The keyword applies a schema that a reference keyword on the path already applies at the same place in the instance,
    /// so evaluation would never end.
    /// </exception>
    public bool EvaluateReference(Keyword keyword, CompiledSchema target, JsonElement instance)
    {
        // While an earlier entry is on the path, the instance path holds at least the steps it had then, so an equal depth
        // is the same place in the instance. The dynamic scope then holds at least the resources it had, so an equal count is the same set.
        (CompiledSchema, int, int, CompiledSchema?) entry = (target, instancePath.Count, resourcesInDynamicScope.Count, outermostRecursiveAnchor);
        if (!activeReferences.Add(entry))
        {
            SchemaDocument document = keyword.Schema.Resource.Resource.Document;
            throw new InvalidSchemaException(
                document.RetrievalUri,
                $"The reference '{GetAbsoluteKeywordLocation(keyword.Schema, keyword.Name)}' applies the schema "
                + $"'{GetAbsoluteKeywordLocation(target, null)}' at the instance location '{GetInstanceLocation()}', where a reference on the "
                + "same path already applies it, so evaluation would never end. Section 9.4.1 of the JSON Schema Core standard forbids that.",
                [],
                null);
        }

        referencePath.Add(new ReferenceStep(keyword.Schema, keyword.Name, target));
        bool valid = EvaluateInPlace(target, instance);
        referencePath.RemoveAt(referencePath.Count - 1);
        activeReferences.Remove(entry);
        return valid;
    }

    /// <summary>
    /// Finds the schema with the given <c>$dynamicAnchor</c> in the outermost schema resource of the dynamic scope that has one.
    /// Returns <see langword="null"/> when no resource in the dynamic scope has one. Section 8.2.3.2 of the Core standard.
    /// </summary>
    public CompiledSchema? FindDynamicAnchor(string name)
    {
        foreach (CompiledResource resource in dynamicScope)
        {
            if (resource.DynamicAnchors.TryGetValue(name, out CompiledSchema? schema))
            {
                return schema;
            }
        }

        return null;
    }

    /// <summary>
    /// The schema a <c>$recursiveRef</c> with the value "#" applies when the schema it first resolves to has <c>"$recursiveAnchor": true</c>:
    /// the root of the resource of the outermost schema in the dynamic scope that has <c>"$recursiveAnchor": true</c>. Returns
    /// <see langword="null"/> when there is none, and then the base URI is unchanged. Section 8.2.4.2.2 of the 2019-09 Core standard:
    /// "a new base URI is determined by examining the dynamic scope for the outermost schema that also contains "$recursiveAnchor" with
    /// a value of true. The base URI of that schema is then used as the dynamic base URI." "#" resolved against that base URI names
    /// the root of that schema's resource.
    /// </summary>
    public CompiledSchema? FindRecursiveAnchorTarget()
    {
        return outermostRecursiveAnchor?.Resource.RecursiveAnchorRoot;
    }

    /// <summary>Evaluates a schema against the value of one property of the instance at the current place.</summary>
    public bool EvaluateProperty(CompiledSchema schema, JsonElement value, string propertyName)
    {
        return EvaluateStep(schema, value, new InstanceStep(propertyName, 0), propertyName);
    }

    /// <summary>
    /// Evaluates a schema against the name of one property of the instance at the current place, as <c>propertyNames</c> does.
    /// The place in the instance is the place of the property. A name is never a schema resource, so no embedded resource is below it.
    /// </summary>
    public bool EvaluatePropertyName(CompiledSchema schema, JsonElement name, string propertyName)
    {
        EmbeddedResourcePlaces? placesAbove = embeddedResourcePlaces;
        embeddedResourcePlaces = null;
        instancePath.Add(new InstanceStep(propertyName, 0));

        // The standard gives a property name no place in the instance, so an annotation here would annotate the property's value.
        propertyNamesDepth++;
        bool valid = EvaluateAtChildPlace(schema, name);
        propertyNamesDepth--;
        instancePath.RemoveAt(instancePath.Count - 1);
        embeddedResourcePlaces = placesAbove;
        return valid;
    }

    /// <summary>Evaluates a schema against one item of the instance at the current place.</summary>
    public bool EvaluateItem(CompiledSchema schema, JsonElement value, int index)
    {
        return EvaluateStep(schema, value, new InstanceStep(null, index), embeddedResourcePlaces is null ? null : index.ToString(CultureInfo.InvariantCulture));
    }

    private bool EvaluateStep(CompiledSchema schema, JsonElement value, InstanceStep step, string? token)
    {
        EmbeddedResourcePlaces? placesAbove = embeddedResourcePlaces;
        EmbeddedResourcePlaces? places = placesAbove is null || token is null ? null : placesAbove.Find(token);
        if (places is { IsEmbeddedResource: true })
        {
            // A schema resource embedded in the one being checked against its meta-schema. Section 9.3.3 of the Core standard:
            // it is checked on its own against its own meta-schema, so here it counts as valid and nothing looks into it.
            return true;
        }

        embeddedResourcePlaces = places;
        instancePath.Add(step);
        bool valid = EvaluateAtChildPlace(schema, value);
        instancePath.RemoveAt(instancePath.Count - 1);
        embeddedResourcePlaces = placesAbove;
        return valid;
    }

    /// <summary>
    /// Evaluates a schema at a place one step down in the instance. A record of evaluated locations belongs to one place,
    /// so the record of the place above is set aside until the step returns.
    /// </summary>
    private bool EvaluateAtChildPlace(CompiledSchema schema, JsonElement value)
    {
        return EvaluateInPlaceWithoutEvaluatedLocations(schema, value);
    }

    /// <summary>
    /// Starts a part of evaluation whose failures are not a reason the instance is not valid,
    /// such as the schema of <c>not</c> or of <c>if</c>. No output unit is added until the matching
    /// <see cref="EndWithoutErrors"/>.
    /// </summary>
    /// <remarks>
    /// In the output tree the messages there are kept, and the keyword being evaluated is marked so that the Detailed format
    /// does not choose its failed nested results.
    /// </remarks>
    public void BeginWithoutErrors()
    {
        withoutErrorsDepth++;
        if (buildsOutputTree && currentKeywordNode is not null)
        {
            currentKeywordNode.FailedNestedResultsAreReasons = false;
        }
    }

    public void EndWithoutErrors()
    {
        withoutErrorsDepth--;
    }

    /// <summary>
    /// Removes every output unit added since <see cref="ErrorCount"/> had the given value. In the output tree nothing is removed:
    /// the keyword being evaluated is marked so that the Detailed format does not choose its failed nested results.
    /// </summary>
    public void RemoveErrorsFrom(int count)
    {
        if (buildsOutputTree)
        {
            if (currentKeywordNode is not null)
            {
                currentKeywordNode.FailedNestedResultsAreReasons = false;
            }

            return;
        }

        if (errors.Count > count)
        {
            errors.RemoveRange(count, errors.Count - count);
        }
    }

    /// <summary>
    /// Adds an output unit at the current place in the instance. In the output tree the message goes on the keyword being
    /// evaluated, whose name is <paramref name="keywordName"/>.
    /// </summary>
    /// <param name="schema">The schema that failed, or the schema the failed keyword is in.</param>
    /// <param name="keywordName">The keyword that failed. <see langword="null"/> when the boolean schema <c>false</c> failed.</param>
    /// <param name="error">The message.</param>
    public void AddError(CompiledSchema schema, string? keywordName, string error)
    {
        InsertError(errors.Count, schema, keywordName, error);
    }

    /// <summary>
    /// Adds an output unit before the units added since <see cref="ErrorCount"/> had the given value,
    /// so that the unit of a keyword that holds schemas comes before the units under it.
    /// </summary>
    public void InsertError(int index, CompiledSchema schema, string? keywordName, string error)
    {
        if (buildsOutputTree)
        {
            if (keywordName is null || currentKeywordNode is null || currentKeywordComplete || currentKeywordNode.Error is not null)
            {
                throw new InvalidOperationException(
                    $"The message '{error}' for '{GetAbsoluteKeywordLocation(schema, keywordName)}' has no keyword in the output tree to go on. "
                    + "This is a fault in the library.");
            }

            currentKeywordNode.Error = error;
            return;
        }

        if (withoutErrorsDepth > 0 || !keepsErrorList)
        {
            return;
        }

        errors.Insert(index, new OutputUnit(
            GetKeywordLocation(schema, keywordName),
            GetAbsoluteKeywordLocation(schema, keywordName),
            GetInstanceLocation(),
            error));
    }

    /// <summary>
    /// In the output tree, starts the node of a keyword of the schema object being evaluated. Evaluation does it for each
    /// keyword. <c>if</c> and <c>contains</c> do it for <c>then</c>, <c>else</c>, <c>minContains</c> and <c>maxContains</c>,
    /// after <see cref="CompleteKeyword"/> for their own. Without the output tree it does nothing.
    /// </summary>
    public void BeginKeyword(CompiledSchema schema, string keywordName)
    {
        if (!buildsOutputTree)
        {
            return;
        }

        OutputNode node = new(GetKeywordLocation(schema, keywordName), GetAbsoluteKeywordLocation(schema, keywordName), GetInstanceLocation());
        currentSchemaNode!.AddNestedResult(node);
        currentKeywordNode = node;
        currentKeywordComplete = false;
    }

    /// <summary>
    /// In the output tree, gives the keyword being evaluated its own result. Evaluation does it with the result the keyword
    /// returns, unless the keyword did it first. Without the output tree it does nothing.
    /// </summary>
    public void CompleteKeyword(bool valid)
    {
        if (!buildsOutputTree)
        {
            return;
        }

        if (currentKeywordNode is null || currentKeywordComplete)
        {
            throw new InvalidOperationException("A keyword was given its result twice in the output tree. This is a fault in the library.");
        }

        // In the output tree every failed keyword has a message, and only a failed one.
        if (valid == currentKeywordNode.Error is not null)
        {
            throw new InvalidOperationException(
                $"The keyword at '{currentKeywordNode.AbsoluteKeywordLocation}' has the result {valid} and "
                + $"{(valid ? "a message" : "no message")}. This is a fault in the library.");
        }

        currentKeywordNode.Valid = valid;
        currentKeywordComplete = true;
    }

    /// <summary>
    /// Adds an annotation the keyword produced at the current place, when annotations are collected and the place is not under
    /// <c>propertyNames</c>. In Basic output it is retained while every schema object above it passes. In the output tree it goes
    /// on the keyword being evaluated, whatever its result.
    /// </summary>
    /// <param name="schema">The schema the keyword is in.</param>
    /// <param name="keywordName">The keyword.</param>
    /// <param name="value">The value, as RFC 8259 JSON.</param>
    /// <param name="isMetaDataExamples">Whether the keyword is <c>examples</c> of the Meta-Data vocabulary.</param>
    public void AddAnnotation(CompiledSchema schema, string keywordName, JsonElement value, bool isMetaDataExamples)
    {
        if (!CollectsAnnotations)
        {
            return;
        }

        if (buildsOutputTree)
        {
            currentKeywordNode!.Annotation = value;
            if (!isMetaDataExamples)
            {
                return;
            }
        }

        OutputUnit unit = new(true, GetKeywordLocation(schema, keywordName), GetAbsoluteKeywordLocation(schema, keywordName), GetInstanceLocation(), null, value, [], []);
        retainedAnnotations!.Add(new RetainedAnnotation(unit, isMetaDataExamples));
    }

    /// <summary>Adds the annotation of a keyword that is the names of the properties it applied a schema to.</summary>
    /// <exception cref="InvalidOperationException">The array of names would be larger than a <see cref="JsonElement"/> can hold.</exception>
    public void AddPropertyNamesAnnotation(CompiledSchema schema, string keywordName, List<JsonProperty> properties)
    {
        JsonElement value = AnnotationValues.FromPropertyNames(properties, out long size) ?? throw AnnotationTooLarge(schema, keywordName, size);
        AddAnnotation(schema, keywordName, value, isMetaDataExamples: false);
    }

    /// <summary>Adds the annotation of a keyword that is the indexes of items, such as <c>contains</c>.</summary>
    /// <exception cref="InvalidOperationException">The array of indexes would be larger than a <see cref="JsonElement"/> can hold.</exception>
    public void AddIndexesAnnotation(CompiledSchema schema, string keywordName, List<int> indexes)
    {
        JsonElement value = AnnotationValues.FromIndexes(indexes, out long size) ?? throw AnnotationTooLarge(schema, keywordName, size);
        AddAnnotation(schema, keywordName, value, isMetaDataExamples: false);
    }

    private InvalidOperationException AnnotationTooLarge(CompiledSchema schema, string keywordName, long size)
    {
        return new InvalidOperationException(string.Create(
            CultureInfo.InvariantCulture,
            $"The annotation of '{GetAbsoluteKeywordLocation(schema, keywordName)}' at the instance location '{GetInstanceLocation()}' "
            + $"would be a JSON array of {size} bytes, more than the {Array.MaxLength} bytes a JsonElement can hold."));
    }

    /// <summary>
    /// Adds the annotations of the members whose only effect is an annotation: the Meta-Data and Content keywords, <c>format</c>
    /// when it does not assert, and unknown keywords where they are annotations. In the output tree each has a node, also when it
    /// produces nothing at this place.
    /// </summary>
    private void AddAnnotationKeywords(CompiledSchema schema, JsonElement instance, bool buildsNodes)
    {
        foreach (AnnotationKeyword annotationKeyword in schema.AnnotationKeywords)
        {
            if (buildsNodes)
            {
                BeginKeyword(schema, annotationKeyword.Name);
            }

            if (!annotationKeyword.AppliesOnlyToStrings || instance.ValueKind == JsonValueKind.String)
            {
                AddAnnotation(schema, annotationKeyword.Name, annotationKeyword.Value, annotationKeyword.IsMetaDataExamples);
            }

            if (buildsNodes)
            {
                CompleteKeyword(true);
            }
        }
    }

    private void AddToCurrentKeyword(OutputNode schemaNode)
    {
        if (currentKeywordNode is null || currentKeywordComplete)
        {
            throw new InvalidOperationException("A schema was applied outside a keyword in the output tree. This is a fault in the library.");
        }

        currentKeywordNode.AddNestedResult(schemaNode);
    }

    /// <summary>The current place in the instance, as a JSON Pointer in plain text. It is the instance location of every output unit.</summary>
    public string GetInstanceLocation()
    {
        if (instancePath.Count == 0)
        {
            return string.Empty;
        }

        StringBuilder builder = new();
        foreach (InstanceStep step in instancePath)
        {
            builder.Append('/');
            if (step.PropertyName is null)
            {
                builder.Append(step.Index.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                builder.Append(JsonPointer.EscapeToken(step.PropertyName));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// The path evaluation took to the keyword, with each reference keyword in it, as section 12.3.1 of the Core standard says.
    /// Between two reference keywords evaluation only goes down from the schema the first one applied, so that schema's pointer
    /// starts the pointer of every schema reached before the next reference keyword.
    /// </summary>
    private string GetKeywordLocation(CompiledSchema schema, string? keywordName)
    {
        StringBuilder builder = new();
        string startPointer = rootSchema.DocumentPointer;
        foreach (ReferenceStep step in referencePath)
        {
            builder.Append(step.ReferencingSchema.DocumentPointer, startPointer.Length, step.ReferencingSchema.DocumentPointer.Length - startPointer.Length);
            builder.Append('/').Append(JsonPointer.EscapeToken(step.KeywordName));
            startPointer = step.Target.DocumentPointer;
        }

        builder.Append(schema.DocumentPointer, startPointer.Length, schema.DocumentPointer.Length - startPointer.Length);
        if (keywordName is not null)
        {
            builder.Append('/').Append(JsonPointer.EscapeToken(keywordName));
        }

        return builder.ToString();
    }

    /// <summary>
    /// The canonical URI of the schema resource a schema is in, and the JSON Pointer from there to the schema, or to one of its
    /// keywords when <paramref name="keywordName"/> is not <see langword="null"/>.
    /// </summary>
    public static string GetAbsoluteKeywordLocation(CompiledSchema schema, string? keywordName)
    {
        string fromResourceRoot = schema.DocumentPointer[schema.ResourceRootPointerLength..];
        string pointer = keywordName is null ? fromResourceRoot : JsonPointer.Append(fromResourceRoot, keywordName);
        return schema.ResourceUri + "#" + JsonPointer.ToUriFragment(pointer);
    }

    private readonly record struct InstanceStep(string? PropertyName, int Index);

    /// <param name="Unit">The annotation as a unit of Basic output.</param>
    /// <param name="IsMetaDataExamples">Whether <see cref="EvaluationResult.GetExamples"/> combines it.</param>
    private readonly record struct RetainedAnnotation(OutputUnit Unit, bool IsMetaDataExamples);

    private readonly record struct ReferenceStep(CompiledSchema ReferencingSchema, string KeywordName, CompiledSchema Target);

    /// <summary>
    /// The context of one call to <see cref="Validator.Evaluate(Uri, JsonElement, OutputFormat)"/>. Its <see cref="EvaluateInPlace"/>
    /// handles the dynamic scope and the record of evaluated locations exactly as the one of the two-argument call. In addition it
    /// stops at the first failed keyword with Flag, collects annotations with Basic, Detailed and Verbose, removes the retained
    /// annotations of a schema object that failed, and builds the output tree with Detailed and Verbose. It is a class of its own
    /// so that the two-argument call needs no check to choose and no more stack for each schema object.
    /// </summary>
    private sealed class EvaluationContextWithOutputFormat : EvaluationContext
    {
        public EvaluationContextWithOutputFormat(CompiledSchema rootSchema, OutputFormat outputFormat)
            : base(rootSchema, embeddedResourcePlaces: null, outputFormat)
        {
        }

        public override bool EvaluateInPlace(CompiledSchema schema, JsonElement instance)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();

            OutputNode? schemaNode = null;
            if (buildsOutputTree)
            {
                schemaNode = new OutputNode(GetKeywordLocation(schema, null), GetAbsoluteKeywordLocation(schema, null), GetInstanceLocation());
                AddToCurrentKeyword(schemaNode);
            }

            if (schema.BooleanValue is bool booleanValue)
            {
                if (schemaNode is not null)
                {
                    schemaNode.Valid = booleanValue;
                    schemaNode.Error = booleanValue ? null : FalseSchemaError;
                }
                else if (!booleanValue)
                {
                    AddError(schema, null, FalseSchemaError);
                }

                return booleanValue;
            }

            bool entersResource = dynamicScope.Count == 0 || dynamicScope[^1] != schema.Resource;
            bool firstInDynamicScope = false;
            if (entersResource)
            {
                dynamicScope.Add(schema.Resource);
                firstInDynamicScope = resourcesInDynamicScope.Add(schema.Resource);
            }

            bool setsOutermostRecursiveAnchor = schema.HasRecursiveAnchor && outermostRecursiveAnchor is null;
            if (setsOutermostRecursiveAnchor)
            {
                outermostRecursiveAnchor = schema;
            }

            bool parentCollects = collectsEvaluatedLocations;
            EvaluatedLocations? parentLocations = evaluatedLocations;
            if (tracksEvaluatedLocations)
            {
                collectsEvaluatedLocations = parentCollects || schema.HasUnevaluatedKeyword;
                evaluatedLocations = null;
            }

            int retainedBefore = retainedAnnotations?.Count ?? 0;
            OutputNode? schemaNodeAbove = currentSchemaNode;
            OutputNode? keywordNodeAbove = currentKeywordNode;
            bool keywordAboveComplete = currentKeywordComplete;
            if (schemaNode is not null)
            {
                currentSchemaNode = schemaNode;
            }

            bool valid = true;
            string? previousKeywordName = null;
            OutputNode? previousKeywordNode = null;
            foreach (Keyword keyword in schema.Keywords)
            {
                OutputNode? keywordNode = null;
                if (schemaNode is not null)
                {
                    BeginKeyword(schema, keyword.Name);
                    keywordNode = currentKeywordNode;
                }

                bool keywordValid = keyword.Evaluate(this, instance);
                if (schemaNode is not null)
                {
                    if (!currentKeywordComplete)
                    {
                        CompleteKeyword(keywordValid);
                    }

                    // The output tree has one node for each member. The compiler builds two keywords from one member for
                    // dependencies that holds both arrays and schemas, in every dialect, and for draft-03 properties with its
                    // "required": true check, one after the other. When both failed, each has its own message and its own unit in
                    // Basic output, so each keeps its node, and the output formats agree on what failed.
                    if (previousKeywordNode is not null
                        && string.Equals(previousKeywordName, keyword.Name, StringComparison.Ordinal)
                        && (previousKeywordNode.Valid || keywordNode!.Valid))
                    {
                        previousKeywordNode.TakeInKeywordOfSameMember(schemaNode, keywordNode!);
                        keywordNode = previousKeywordNode;
                    }

                    previousKeywordName = keyword.Name;
                    previousKeywordNode = keywordNode;
                }

                valid &= keywordValid;

                // Section 12.4.1 of the Core standard: Flag may stop as soon as the result is known. A schema object that failed gives
                // nothing to the schema object above it, so the keywords after the first failure change nothing.
                if (!valid && ShortCircuits)
                {
                    break;
                }
            }

            if (collectsAnnotations)
            {
                AddAnnotationKeywords(schema, instance, schemaNode is not null);
                if (schemaNode is not null)
                {
                    // The members that neither assert, apply a schema nor produce an annotation here, such as "uniqueItems": false.
                    foreach (string name in schema.KeywordsWithNoEffect)
                    {
                        BeginKeyword(schema, name);
                        CompleteKeyword(true);
                    }

                    schemaNode.Valid = valid;
                    currentSchemaNode = schemaNodeAbove;
                    currentKeywordNode = keywordNodeAbove;
                    currentKeywordComplete = keywordAboveComplete;
                }

                // Section 7.7.1.2 of the Core standard: a schema object that failed produces no annotation, from its own keywords or
                // from keywords in its subschemas.
                if (!valid && retainedAnnotations!.Count > retainedBefore)
                {
                    retainedAnnotations.RemoveRange(retainedBefore, retainedAnnotations.Count - retainedBefore);
                }
            }

            if (tracksEvaluatedLocations)
            {
                EvaluatedLocations? ownLocations = evaluatedLocations;
                collectsEvaluatedLocations = parentCollects;
                evaluatedLocations = parentLocations;
                if (valid && parentCollects && ownLocations is not null)
                {
                    if (evaluatedLocations is null)
                    {
                        evaluatedLocations = ownLocations;
                    }
                    else
                    {
                        evaluatedLocations.AddFrom(ownLocations);
                    }
                }
            }

            if (setsOutermostRecursiveAnchor)
            {
                outermostRecursiveAnchor = null;
            }

            if (entersResource)
            {
                dynamicScope.RemoveAt(dynamicScope.Count - 1);
                if (firstInDynamicScope)
                {
                    resourcesInDynamicScope.Remove(schema.Resource);
                }
            }

            return valid;
        }
    }
}
