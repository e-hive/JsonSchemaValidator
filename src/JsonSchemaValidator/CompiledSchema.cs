namespace JsonSchemaValidator;

/// <summary>
/// One schema, read once from its JSON and held in the form evaluation uses.
/// It is made before its keywords are read, so that a reference can point at it even when the references form a cycle.
/// </summary>
internal sealed class CompiledSchema
{
    public CompiledSchema(bool? booleanValue, CompiledResource resource, string documentPointer, bool hasRecursiveAnchor)
    {
        BooleanValue = booleanValue;
        Resource = resource;
        DocumentPointer = documentPointer;
        HasRecursiveAnchor = hasRecursiveAnchor;
    }

    /// <summary>The value of a boolean schema. <see langword="null"/> for a schema that is a JSON object.</summary>
    public bool? BooleanValue { get; }

    /// <summary>True for the boolean schema <c>false</c>.</summary>
    public bool IsFalse => BooleanValue == false;

    /// <summary>The schema resource this schema is in.</summary>
    public CompiledResource Resource { get; }

    /// <summary>The canonical URI of the schema resource this schema is in, with no fragment.</summary>
    public string ResourceUri => Resource.Resource.CanonicalUriText;

    /// <summary>The JSON Pointer from the root of the schema document to this schema, as plain text.</summary>
    public string DocumentPointer { get; }

    /// <summary>
    /// True when the schema has <c>"$recursiveAnchor": true</c> in a dialect that has the keyword. Evaluation then keeps it in the
    /// dynamic scope that <c>$recursiveRef</c> examines. Section 8.2.4.2.2 of the 2019-09 Core standard.
    /// </summary>
    public bool HasRecursiveAnchor { get; }

    /// <summary>The length of <see cref="DocumentPointer"/> of the root of the schema resource this schema is in.</summary>
    public int ResourceRootPointerLength => Resource.Resource.RootPointer.Length;

    /// <summary>The keywords of an object schema that take part in evaluation. Empty for a boolean schema.</summary>
    public Keyword[] Keywords
    {
        get => keywords;
        set
        {
            keywords = value;
            HasUnevaluatedKeyword = Array.Exists(value, keyword => keyword is UnevaluatedItemsKeyword or UnevaluatedPropertiesKeyword);
        }
    }

    /// <summary>
    /// The members of an object schema whose only effect is an annotation, such as <c>title</c>. Evaluation reads them only when
    /// annotations are collected. Empty for a boolean schema. The compiler sets it.
    /// </summary>
    public AnnotationKeyword[] AnnotationKeywords { get; set; } = [];

    /// <summary>
    /// The members of an object schema that a vocabulary in effect defines and that neither assert, apply a schema nor produce an
    /// annotation, such as <c>"uniqueItems": false</c> or <c>minContains</c> without <c>contains</c>. Each has a unit of its own,
    /// that passes, in the Detailed and Verbose output trees. Empty for a boolean schema. The compiler sets it.
    /// </summary>
    public string[] KeywordsWithNoEffect { get; set; } = [];

    /// <summary>
    /// True when the schema has <c>"required": true</c> in a dialect where <c>required</c> is a boolean in the schema of a property.
    /// Section 5.7 of the draft-03 standard. The compiler sets it.
    /// </summary>
    public bool IsRequired { get; set; }

    /// <summary>True when the schema has <c>unevaluatedItems</c> or <c>unevaluatedProperties</c> in effect. Section 11 of the Core standard.</summary>
    public bool HasUnevaluatedKeyword { get; private set; }

    /// <summary>
    /// True when a schema that evaluation from this one can reach has <c>unevaluatedItems</c> or <c>unevaluatedProperties</c>.
    /// The loader sets it, under its lock, before it hands this schema out as the root of an evaluation. For a built-in meta-schema that
    /// validators share it is set before any of them can see the schema.
    /// When it is false, evaluation keeps no record of evaluated locations.
    /// </summary>
    public bool UnevaluatedKeywordReachable { get; set; }

    /// <summary>Whether the loader has set <see cref="UnevaluatedKeywordReachable"/>.</summary>
    public bool UnevaluatedKeywordReachableIsKnown { get; set; }

    private Keyword[] keywords = [];
}

/// <summary>
/// A schema resource as evaluation uses it. Evaluation keeps the dynamic scope as a list of these.
/// </summary>
internal sealed class CompiledResource
{
    public CompiledResource(SchemaResource resource)
    {
        Resource = resource;
    }

    public SchemaResource Resource { get; }

    /// <summary>The schemas the resource names with <c>$dynamicAnchor</c>, by name. Section 8.2.3.2 of the Core standard.</summary>
    public Dictionary<string, CompiledSchema> DynamicAnchors { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The root schema of the resource, when a schema of the resource has <c>"$recursiveAnchor": true</c>, and otherwise
    /// <see langword="null"/>. A <c>$recursiveRef</c> whose value is "#" resolves to it when that schema is the outermost one with
    /// <c>"$recursiveAnchor": true</c> in the dynamic scope. Section 8.2.4.2 of the 2019-09 Core standard.
    /// </summary>
    public CompiledSchema? RecursiveAnchorRoot { get; set; }
}

/// <summary>
/// One keyword of one schema, or a group of keywords the standard defines together, such as
/// <c>contains</c> with <c>minContains</c> and <c>maxContains</c>.
/// </summary>
internal abstract class Keyword
{
    protected Keyword(CompiledSchema schema, string name)
    {
        Schema = schema;
        Name = name;
    }

    /// <summary>The schema the keyword is in.</summary>
    public CompiledSchema Schema { get; }

    /// <summary>The keyword as the schema writes it, such as <c>required</c>.</summary>
    public string Name { get; }

    /// <summary>
    /// Evaluates the instance at the context's current place. Returns whether the instance passed this keyword.
    /// A keyword that fails adds its output unit to the context.
    /// </summary>
    public abstract bool Evaluate(EvaluationContext context, System.Text.Json.JsonElement instance);

    /// <summary>Adds this keyword's output unit at the current place in the instance and returns <see langword="false"/>.</summary>
    protected bool Fail(EvaluationContext context, string error)
    {
        context.AddError(Schema, Name, error);
        return false;
    }

    /// <summary>
    /// Whether an applicator of this keyword's dialect produces its annotation here: annotations are collected, the place is not
    /// under <c>propertyNames</c>, and the dialect defines annotations for applicators. Section 10.3 of the Core standard does, and
    /// section 9.3 of the 2019-09 Core standard. The drafts before 2019-09 do not.
    /// </summary>
    protected bool ProducesApplicatorAnnotation(EvaluationContext context)
    {
        return context.CollectsAnnotations && Schema.Resource.Resource.Dialect.ApplicatorsProduceAnnotations;
    }
}
