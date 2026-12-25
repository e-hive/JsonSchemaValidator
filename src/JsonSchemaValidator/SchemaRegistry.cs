using System.Runtime.CompilerServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>One schema document: the JSON a program added, or a built-in meta-schema, with what the registry found in it.</summary>
internal sealed class SchemaDocument
{
    public SchemaDocument(Uri retrievalUri, JsonElement root, bool isBuiltIn, int? addedPosition)
    {
        RetrievalUri = retrievalUri;
        RetrievalUriReference = UriReference.FromAbsoluteUri(retrievalUri).WithoutFragment();
        Root = root;
        IsBuiltIn = isBuiltIn;
        AddedPosition = addedPosition;
    }

    /// <summary>
    /// The position of the document in the order of the calls to AddSchema, from 0, or <see langword="null"/> for a built-in
    /// meta-schema. It is used only to say which of two schemas that claim one URI was added later.
    /// </summary>
    public int? AddedPosition { get; }

    /// <summary>The retrieval URI the document was added with.</summary>
    public Uri RetrievalUri { get; }

    /// <summary>The retrieval URI as RFC 3986 components, normalised. It is the base URI of the document when the root has no <c>$id</c>.</summary>
    public UriReference RetrievalUriReference { get; }

    public JsonElement Root { get; }

    /// <summary>True for a meta-schema of the standard that the library holds.</summary>
    public bool IsBuiltIn { get; }

    /// <summary>
    /// Every schema location in the document, by its JSON Pointer from the document root, as plain text. It also holds the values a
    /// reached JSON Pointer reference made into schemas, which are not in <see cref="LocationsInOrder"/>.
    /// </summary>
    public Dictionary<string, SchemaLocation> Locations { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The schema locations the standard defines, in the order they were found: the root, and every value under a keyword that
    /// holds schemas. The whole document is compiled from this list.
    /// </summary>
    public List<SchemaLocation> LocationsInOrder { get; } = [];

    /// <summary>The schema resources of the document. The first is the root schema resource.</summary>
    public List<SchemaResource> Resources { get; } = [];

    /// <summary>
    /// Every reference keyword of its dialect (<c>$ref</c> with <c>$dynamicRef</c> or <c>$recursiveRef</c>) and every <c>$schema</c>
    /// at a schema location, in the order they were found.
    /// </summary>
    public List<SchemaReference> References { get; } = [];

    /// <summary>The same references, by the pointer of the schema that holds the keyword and by the keyword.</summary>
    public Dictionary<(string SchemaPointer, string KeywordName), SchemaReference> ReferencesBySchema { get; } = [];
}

/// <summary>
/// A schema resource, as section 4.3.5 of the Core standard defines it: a schema with a canonical absolute URI.
/// The root of every document is one. So is every subschema with an <c>$id</c>.
/// </summary>
internal sealed class SchemaResource
{
    public SchemaResource(SchemaDocument document, string rootPointer, JsonElement root, UriReference canonicalUri, SchemaResource? parent)
    {
        Document = document;
        RootPointer = rootPointer;
        Root = root;
        CanonicalUri = canonicalUri;
        CanonicalUriText = canonicalUri.ToString();
        Parent = parent;
    }

    public SchemaDocument Document { get; }

    /// <summary>The JSON Pointer from the document root to the root of this resource.</summary>
    public string RootPointer { get; }

    public JsonElement Root { get; }

    /// <summary>The canonical URI, with no fragment. It is the base URI of the keywords in the resource. Section 8.2.1 of the Core standard.</summary>
    public UriReference CanonicalUri { get; }

    public string CanonicalUriText { get; }

    /// <summary>The resource this one is embedded in, or <see langword="null"/> for the root resource of a document.</summary>
    public SchemaResource? Parent { get; }

    /// <summary>The resources embedded directly in this one: those whose <see cref="Parent"/> is this one, in the order they were found.</summary>
    public List<SchemaResource> EmbeddedResources { get; } = [];

    /// <summary>
    /// The schema locations the standard defines that are in this resource and not in a resource embedded in it, in the order they
    /// were found. A value a reached JSON Pointer made into a schema is not one of them.
    /// </summary>
    public List<SchemaLocation> Locations { get; } = [];

    /// <summary>
    /// The dialect of the resource: the one its <c>$schema</c> names, or the one of the resource around it, or
    /// <see cref="ValidatorOptions.DefaultDialect"/>. Section 9.3.2 of the Core standard.
    /// </summary>
    public DialectDescription Dialect { get; set; } = DialectDescription.Draft202012;

    /// <summary>
    /// The vocabularies in effect: those the meta-schema lists in <c>$vocabulary</c>, or every vocabulary of the dialect when it lists none.
    /// A resource with no <c>$schema</c> of its own has the vocabularies of the resource around it. Sections 8.1.2 and 9.3.2 of the Core standard.
    /// </summary>
    public Vocabularies Vocabularies { get; set; }

    /// <summary>
    /// True when the meta-schema of the resource, its own or the one it has from the resource around it, is the dialect's own meta-schema.
    /// Appendix A of the Validation standard makes <c>definitions</c> hold schemas only then, and in 2020-12 and 2019-09 the library
    /// applies <c>dependencies</c> only then.
    /// </summary>
    public bool UsesDialectMetaSchema { get; set; }

    /// <summary>
    /// True when this resource is the root of the built-in document that is its dialect's own meta-schema. Whether the dialect's own
    /// meta-schema applies to a schema comes from the resource its <c>$schema</c> names, and not from the text of the URI.
    /// </summary>
    public bool IsDialectMetaSchema => Document.IsBuiltIn && Parent is null && string.Equals(CanonicalUriText, Dialect.MetaSchemaUri, StringComparison.Ordinal);

    /// <summary>The <c>$schema</c> of this resource's root, or <see langword="null"/> when it has none.</summary>
    public SchemaReference? MetaSchemaReference { get; set; }

    /// <summary>For a document root with no <c>$schema</c>, the meta-schema of <see cref="ValidatorOptions.DefaultDialect"/>.</summary>
    public SchemaLocation? DefaultMetaSchema { get; set; }

    /// <summary>
    /// Why the vocabularies of the resource cannot be known, or <see langword="null"/>. Set when its meta-schema is found only by
    /// assuming the vocabularies that meta-schema would give, and when its meta-schema is in a loop of custom meta-schemas whose
    /// members are in places with different dialects. Checking a document that holds the resource throws.
    /// </summary>
    public string? VocabulariesProblem { get; set; }

    /// <summary>
    /// Why the URI in the <c>$schema</c> of the resource is refused, or <see langword="null"/>. Set when the URI is not normalized, the
    /// text of the resource's dialect says it must be, and <see cref="SchemaRuleBypassOptions.SchemaUriNotNormalized"/> is not set.
    /// Checking a document that holds the resource throws.
    /// </summary>
    public string? MetaSchemaUriProblem { get; set; }

    /// <summary>The plain-name fragments of the resource, from <c>$anchor</c> and <c>$dynamicAnchor</c>, with the pointer of the schema each names.</summary>
    public Dictionary<string, string> Anchors { get; } = new(StringComparer.Ordinal);

    /// <summary>The plain-name fragments made by <c>$dynamicAnchor</c>. Section 8.2.3.2 of the Core standard.</summary>
    public Dictionary<string, string> DynamicAnchors { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// True when a schema of the resource has <c>"$recursiveAnchor": true</c> in a dialect that has the keyword.
    /// A <c>$recursiveRef</c> can then resolve to the root of this resource. Section 8.2.4.2.2 of the 2019-09 Core standard.
    /// </summary>
    public bool ContainsRecursiveAnchor { get; set; }

    // Set while the registry is built, for a resource whose vocabularies were assumed because its meta-schema was not found.
    internal UriReference? AssumedMetaSchemaUri { get; set; }
}

/// <summary>A place in a document where a schema is: the root, or under a keyword that holds schemas.</summary>
internal sealed class SchemaLocation
{
    public SchemaLocation(SchemaResource resource, string pointer, JsonElement element)
    {
        Resource = resource;
        Pointer = pointer;
        Element = element;
    }

    /// <summary>The schema resource the schema is in.</summary>
    public SchemaResource Resource { get; }

    public SchemaDocument Document => Resource.Document;

    /// <summary>The JSON Pointer from the document root, as plain text.</summary>
    public string Pointer { get; }

    public JsonElement Element { get; }

    /// <summary>
    /// The subschemas this schema applies, in place or to a part of the instance, under the keywords of the vocabularies in effect.
    /// <see cref="DialectDescription"/> says which keywords apply their schemas.
    /// </summary>
    public List<SchemaLocation> AppliedSubschemas { get; } = [];

    /// <summary>
    /// The subschemas that evaluation always applies to the same place in the instance: those of <c>allOf</c>, <c>anyOf</c>,
    /// <c>oneOf</c>, <c>not</c> and <c>if</c>. A cycle of these and <c>$ref</c> never ends. Section 9.4.1 of the Core standard.
    /// </summary>
    public List<SchemaLocation> AlwaysInPlaceSubschemas { get; } = [];

    /// <summary>
    /// True when the schema has <c>"$recursiveAnchor": true</c> and its resource's dialect has that keyword. Like every identifier,
    /// it counts only at a schema location the standard defines. Section 8.2.4.2.2 of the 2019-09 Core standard.
    /// </summary>
    public bool HasRecursiveAnchor { get; set; }
}

/// <summary>One <c>$ref</c>, <c>$dynamicRef</c>, <c>$recursiveRef</c> or <c>$schema</c> keyword, with the URI it resolves to and the schema that URI names.</summary>
internal sealed class SchemaReference
{
    public SchemaReference(string keywordName, string schemaPointer, SchemaResource resource, UriReference absoluteUri, string absoluteKeywordLocation, string? syntaxProblem)
    {
        KeywordName = keywordName;
        SchemaPointer = schemaPointer;
        Resource = resource;
        AbsoluteUri = absoluteUri;
        AbsoluteUriText = absoluteUri.ToString();
        AbsoluteKeywordLocation = absoluteKeywordLocation;
        SyntaxProblem = syntaxProblem;
    }

    public string KeywordName { get; }

    /// <summary>The pointer of the schema that holds the keyword.</summary>
    public string SchemaPointer { get; }

    /// <summary>The resource of the schema that holds the keyword. Its canonical URI is the base URI the value was resolved against.</summary>
    public SchemaResource Resource { get; }

    /// <summary>The value of the keyword resolved against the base URI, by RFC 3986 section 5.2.</summary>
    public UriReference AbsoluteUri { get; }

    public string AbsoluteUriText { get; }

    /// <summary>The keyword's location, in the form of <see cref="OutputUnit.AbsoluteKeywordLocation"/>.</summary>
    public string AbsoluteKeywordLocation { get; }

    /// <summary>
    /// Why the value is not a URI the keyword allows, or <see langword="null"/> when it is one. Sections 8.1.1 and 8.2.3 of the Core
    /// standard. A reference with a problem is never resolved.
    /// </summary>
    public string? SyntaxProblem { get; }

    /// <summary>
    /// The schema the URI names, or <see langword="null"/> when it names none, or names a value that is not at a schema location
    /// and no reached keyword has named it yet. The loader sets that case, under its lock.
    /// </summary>
    public SchemaLocation? Target { get; set; }

    /// <summary>
    /// For <c>$dynamicRef</c>: the plain name of its fragment when the schema it first resolves to was named by <c>$dynamicAnchor</c>
    /// with that name. Only then is it resolved again through the dynamic scope. Section 8.2.3.2 of the Core standard.
    /// <see langword="null"/> otherwise, and then it behaves as <c>$ref</c>.
    /// </summary>
    public string? DynamicAnchorName { get; set; }

    /// <summary>
    /// For <c>$recursiveRef</c>: true when the schema it first resolves to has <c>"$recursiveAnchor": true</c>. Only then is it
    /// resolved again through the dynamic scope. Section 8.2.4.2 of the 2019-09 Core standard. False otherwise, and then it
    /// behaves as <c>$ref</c>.
    /// </summary>
    public bool ResolvesThroughRecursiveAnchor { get; set; }
}

/// <summary>
/// Thrown when a load would add a schema to a built-in meta-schema that other validators use too. <see cref="Validator"/> catches it
/// and loads again with an index of the built-in meta-schemas of its own, so a program never sees it.
/// </summary>
internal sealed class SharedMetaSchemaChangeException : Exception;

/// <summary>
/// Every schema document a validator has, with every identifier in them. The built-in meta-schemas are indexed once for the process,
/// and every registry reads that one index, unless its validator needs its own (<see cref="BuildWithOwnMetaSchemas"/>).
/// It is built once, at the first call to <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/> or <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement, OutputFormat)"/> that passes its argument checks. After that only the loader changes it, under its lock,
/// when a reached JSON Pointer names a value that is not at a schema location.
/// Each call to <see cref="Validator.GetUnresolvableReferences"/> or <see cref="Validator.GetInvalidSchemas"/> builds a registry of its
/// own, which it does not keep. That one reads the shared index too, and has its own index of the built-in meta-schemas only when it has to add a schema to one.
/// </summary>
internal sealed class SchemaRegistry
{
    // The index of the built-in meta-schemas that every validator of the process shares. It is complete before anything can read it,
    // and nothing changes it afterwards: every reference in it has its target, and ResolveLocation refuses to add a schema to it.
    // PublicationOnly keeps no exception, so a first call on a thread with too little stack does not stop a later call.
    private static readonly Lazy<SchemaRegistry> SharedMetaSchemas = new(BuildSharedMetaSchemas, LazyThreadSafetyMode.PublicationOnly);

    private readonly Dictionary<string, SchemaResource> resourcesByUri;
    private readonly Indexer indexer;

    private SchemaRegistry(List<SchemaDocument> documents, Indexer indexer, bool usesSharedMetaSchemas)
    {
        Documents = documents;
        this.indexer = indexer;
        UsesSharedMetaSchemas = usesSharedMetaSchemas;
        resourcesByUri = indexer.ResourcesByUri;
    }

    /// <summary>The built-in meta-schemas as every validator of the process shares them. Nothing may change them.</summary>
    public static IReadOnlyList<SchemaDocument> SharedMetaSchemaDocuments => SharedMetaSchemas.Value.Documents;

    /// <summary>
    /// The documents this registry indexed itself: the added documents, and the built-in meta-schemas when
    /// <see cref="UsesSharedMetaSchemas"/> is false.
    /// </summary>
    public IReadOnlyList<SchemaDocument> Documents { get; }

    /// <summary>
    /// True when the built-in meta-schemas this registry finds are the ones every validator of the process shares. False when it
    /// has its own index of them.
    /// </summary>
    public bool UsesSharedMetaSchemas { get; }

    /// <summary>
    /// Finds every identifier in the added documents, and resolves every reference that names a schema location. The built-in
    /// meta-schemas are the shared ones.
    /// </summary>
    /// <exception cref="InvalidSchemaException">Two different schemas claim the same URI.</exception>
    public static SchemaRegistry Build(IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> addedDocuments, Dialect defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        return Build(SharedMetaSchemas.Value, addedDocuments, defaultDialect, schemaRuleBypassOptions);
    }

    /// <summary>
    /// The same as <see cref="Build(IReadOnlyList{ValueTuple{Uri, JsonElement}}, Dialect, SchemaRuleBypassOptions)"/>, with an index of the built-in
    /// meta-schemas that belongs to this registry alone, so that the registry may add schemas to it.
    /// </summary>
    /// <exception cref="InvalidSchemaException">Two different schemas claim the same URI.</exception>
    public static SchemaRegistry BuildWithOwnMetaSchemas(IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> addedDocuments, Dialect defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        return Build(sharedMetaSchemas: null, addedDocuments, defaultDialect, schemaRuleBypassOptions);
    }

    private static SchemaRegistry BuildSharedMetaSchemas()
    {
        // The root of every built-in meta-schema has a $schema that names a built-in meta-schema, so the default dialect decides nothing here.
        SchemaRegistry registry = BuildWithOwnMetaSchemas([], Dialect.Draft202012, SchemaRuleBypassOptions.None);
        foreach (SchemaReference reference in registry.Documents.SelectMany(document => document.References))
        {
            if (reference.Target is null)
            {
                // A load would look for the target again and set it, and an added document could be what it names.
                throw new InvalidOperationException(
                    $"The {reference.KeywordName} at '{reference.AbsoluteKeywordLocation}' in a built-in meta-schema names no schema in the built-in meta-schemas. This is a fault in the library.");
            }
        }

        return registry;
    }

    /// <param name="sharedMetaSchemas">The shared index of the built-in meta-schemas, or <see langword="null"/> to index them again for this registry.</param>
    /// <param name="addedDocuments">The added documents, in the order of the calls to AddSchema.</param>
    /// <param name="defaultDialect">The value of <see cref="ValidatorOptions.DefaultDialect"/>.</param>
    /// <param name="schemaRuleBypassOptions">The value of <see cref="ValidatorOptions.SchemaRuleBypassOptions"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">One of the two options is not a value the library has.</exception>
    private static SchemaRegistry Build(SchemaRegistry? sharedMetaSchemas, IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> addedDocuments, Dialect defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        // The added documents are read in the ordinal order of their retrieval URIs, normalized and without the fragment, whatever
        // the order of the calls to AddSchema, so that the result does not depend on that order. The built-in meta-schemas come first,
        // in their own order. The shared ones are walked already, and both walks below start with the URIs they claim.
        List<SchemaDocument> sources = [];
        if (sharedMetaSchemas is null)
        {
            sources.AddRange(MetaSchemas.All.Select(document => new SchemaDocument(document.RetrievalUri, document.Schema, isBuiltIn: true, addedPosition: null)));
        }

        sources.AddRange(addedDocuments
            .Select((document, position) => new SchemaDocument(document.RetrievalUri, document.Schema, isBuiltIn: false, addedPosition: position))
            .OrderBy(document => document.RetrievalUriReference.ToString(), StringComparer.Ordinal));
        DialectDescription dialect = DialectDescription.For(defaultDialect);
        if ((schemaRuleBypassOptions & ~SchemaRuleBypassOptions.All) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(schemaRuleBypassOptions), schemaRuleBypassOptions, "The value has a bit that is not a member of SchemaRuleBypassOptions.");
        }

        UriReference defaultMetaSchemaUri = UriReference.Parse(dialect.MetaSchemaUri).Normalize();

        // The vocabularies of a resource decide where its subschemas are, so they decide which identifiers count. The dialect of a
        // resource decides which keyword is its identifier. Both come from the meta-schema its $schema names, which is found by its
        // identifier. Sections 8.1.1, 8.1.2 and 9.3.2 of the Core standard.
        // So a first walk finds the resources with a work list. A schema object whose meta-schema is not found yet waits for the URI
        // it needs, and only the objects waiting for a URI are walked again when a resource claims it. A dialect is taken only from
        // a resource whose own dialect is known. When nothing more can be learned and objects still wait, loops of custom
        // meta-schemas are settled first, and then the objects whose $schema names nothing take the dialect around them. Each of
        // those decisions rests only on what is known at that point, so the result does not depend on the order of the documents.
        Indexer discovery = Indexer.ForDiscovery(sources, sharedMetaSchemas?.indexer, defaultMetaSchemaUri, dialect, schemaRuleBypassOptions);
        discovery.Discover();

        // The last walk goes into every resource and builds the registry. It makes the decisions the first walk made: a decision
        // the first walk settled when nothing more could be learned is read back as it was made, and is not worked out again from
        // what the first walk found afterwards.
        Indexer final = Indexer.ForFinalWalk(discovery, sharedMetaSchemas?.indexer, defaultMetaSchemaUri, dialect, schemaRuleBypassOptions);
        List<SchemaDocument> documents = [];
        foreach (SchemaDocument discovered in discovery.DiscoveredDocuments)
        {
            SchemaDocument document = new(discovered.RetrievalUri, discovered.Root, discovered.IsBuiltIn, discovered.AddedPosition);
            final.IndexDocument(document, discovered);
            documents.Add(document);
        }

        SchemaRegistry registry = new(documents, final, usesSharedMetaSchemas: sharedMetaSchemas is not null);
        foreach (SchemaResource resource in documents.SelectMany(document => document.Resources))
        {
            if (resource.AssumedMetaSchemaUri is UriReference assumed
                && registry.ResolveLocation(assumed, readValuesAsSchemas: false) is SchemaLocation metaSchema
                && metaSchema.Pointer == metaSchema.Resource.RootPointer)
            {
                // The meta-schema exists, but only inside a resource whose own vocabularies depend on it.
                resource.VocabulariesProblem =
                    $"Its meta-schema '{assumed}' is inside a schema resource that is found only by assuming vocabularies no confirmed meta-schema gives, "
                    + "because the meta-schemas involved depend on each other. So the vocabularies of this resource cannot be known. "
                    + "Sections 8.1.2 and 9.3.2 of the JSON Schema Core standard.";
            }
        }

        registry.ResolveReferences(defaultMetaSchemaUri);
        return registry;
    }

    /// <summary>
    /// Finds the schema an absolute URI names, for the <c>schemaUri</c> argument of <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/> or <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement, OutputFormat)"/>.
    /// Returns <see langword="null"/> when it names no schema. Call it only under the loader's lock.
    /// </summary>
    public SchemaLocation? ResolveSchemaUri(UriReference absoluteUri)
    {
        return ResolveLocation(absoluteUri, readValuesAsSchemas: true);
    }

    /// <summary>
    /// Finds the schema a reached reference names, and sets <see cref="SchemaReference.Target"/>. A JSON Pointer that lands on a value
    /// that is not at a schema location makes that value a schema now, because a reached keyword names it. Call it only under the loader's lock.
    /// </summary>
    /// <param name="reference">The reference.</param>
    /// <param name="newlyResolved">True when this call set the target.</param>
    /// <returns>The schema, or <see langword="null"/> when the URI names none or the value is not a URI the keyword allows.</returns>
    public SchemaLocation? ResolveReachedReference(SchemaReference reference, out bool newlyResolved)
    {
        newlyResolved = false;
        if (reference.Target is not null || reference.SyntaxProblem is not null)
        {
            return reference.Target;
        }

        reference.Target = ResolveLocation(reference.AbsoluteUri, readValuesAsSchemas: true);
        if (reference.Target is null)
        {
            return null;
        }

        SetDynamicAnchorName(reference);
        SetRecursiveResolution(reference);
        newlyResolved = true;
        return reference.Target;
    }

    private void ResolveReferences(UriReference defaultMetaSchemaUri)
    {
        SchemaLocation defaultMetaSchema = ResolveLocation(defaultMetaSchemaUri, readValuesAsSchemas: false)
            ?? throw new InvalidOperationException($"The built-in meta-schema '{defaultMetaSchemaUri}' is missing. This is a fault in the library.");

        foreach (SchemaReference reference in Documents.SelectMany(document => document.References))
        {
            if (reference.SyntaxProblem is not null)
            {
                continue;
            }

            // A JSON Pointer to a value that is not at a schema location is resolved when a reached keyword names it, and not here,
            // so that a reference evaluation never reaches cannot make data a schema.
            reference.Target = ResolveLocation(reference.AbsoluteUri, readValuesAsSchemas: false);
            SetDynamicAnchorName(reference);
            SetRecursiveResolution(reference);
        }

        foreach (SchemaDocument document in Documents)
        {
            SchemaResource root = document.Resources[0];
            if (root.MetaSchemaReference is null)
            {
                root.DefaultMetaSchema = defaultMetaSchema;
            }
        }
    }

    // Section 8.2.3.2 of the Core standard: the dynamic behaviour applies only when the fragment of the URI the reference first
    // resolves to was made by $dynamicAnchor.
    private void SetDynamicAnchorName(SchemaReference reference)
    {
        if (reference.Target is null || reference.KeywordName != reference.Resource.Dialect.DynamicReferenceKeyword)
        {
            return;
        }

        if (!UriReference.TryPercentDecode(reference.AbsoluteUri.Fragment ?? string.Empty, out string fragment)
            || fragment.Length == 0
            || fragment[0] == '/')
        {
            return;
        }

        SchemaResource resource = resourcesByUri[reference.AbsoluteUri.WithoutFragment().ToString()];
        reference.DynamicAnchorName = resource.DynamicAnchors.ContainsKey(fragment) ? fragment : null;
    }

    // Section 8.2.4.2.1 of the 2019-09 Core standard: "The schema identified by the resulting URI is examined for the presence of
    // "$recursiveAnchor"". Section 8.2.4.2.2: only the value true changes the base URI. A $recursiveAnchor in a resource of a dialect
    // that does not have the keyword is an unknown keyword there, so it does not count.
    private static void SetRecursiveResolution(SchemaReference reference)
    {
        reference.ResolvesThroughRecursiveAnchor = reference.Target is { HasRecursiveAnchor: true }
            && reference.KeywordName == reference.Resource.Dialect.RecursiveReferenceKeyword;
    }

    /// <summary>
    /// Finds the schema a URI names: the resource by the URI without its fragment, then the fragment.
    /// No fragment or an empty one names the resource root. A fragment that starts with "/" is a JSON Pointer from the resource root,
    /// read after percent-decoding. Any other fragment is a plain name made by <c>$anchor</c> or <c>$dynamicAnchor</c>.
    /// A fragment whose percent-encoding is not UTF-8 names nothing. Section 5 and section 9.2 of the Core standard.
    /// </summary>
    /// <param name="absoluteUri">The URI, with a scheme.</param>
    /// <param name="readValuesAsSchemas">
    /// When a JSON Pointer names a JSON object or boolean that is not at a schema location, such as a value under an unknown keyword,
    /// true adds the value as a schema in the resource around it. Section 9.4.2 of the Core standard leaves that case undefined.
    /// False means such a value names no schema yet.
    /// </param>
    /// <exception cref="SharedMetaSchemaChangeException">The value would be added to a built-in meta-schema that other validators use too.</exception>
    private SchemaLocation? ResolveLocation(UriReference absoluteUri, bool readValuesAsSchemas)
    {
        if (!resourcesByUri.TryGetValue(absoluteUri.WithoutFragment().ToString(), out SchemaResource? resource))
        {
            return null;
        }

        SchemaDocument document = resource.Document;
        if (!UriReference.TryPercentDecode(absoluteUri.Fragment ?? string.Empty, out string fragment))
        {
            return null;
        }

        if (fragment.Length == 0)
        {
            return document.Locations[resource.RootPointer];
        }

        if (fragment[0] != '/')
        {
            return resource.Anchors.TryGetValue(fragment, out string? anchorPointer) ? document.Locations[anchorPointer] : null;
        }

        if (!JsonPointer.TryParse(fragment, out List<string> tokens))
        {
            return null;
        }

        string pointer = resource.RootPointer;
        JsonElement value = resource.Root;
        SchemaResource enclosingResource = resource;
        foreach (string token in tokens)
        {
            if (!TryGetChild(value, token, out value))
            {
                return null;
            }

            pointer = JsonPointer.Append(pointer, token);
            if (document.Locations.TryGetValue(pointer, out SchemaLocation? passed))
            {
                enclosingResource = passed.Resource;
            }
        }

        if (document.Locations.TryGetValue(pointer, out SchemaLocation? location))
        {
            return location;
        }

        if (!readValuesAsSchemas || value.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
        {
            return null;
        }

        if (UsesSharedMetaSchemas && document.IsBuiltIn)
        {
            throw new SharedMetaSchemaChangeException();
        }

        return indexer.IndexValueAsSchema(document, value, pointer, enclosingResource);
    }

    private static bool TryGetChild(JsonElement value, string token, out JsonElement child)
    {
        child = default;
        if (value.ValueKind == JsonValueKind.Object)
        {
            return JsonText.TryGetProperty(value, token, JsonText.HasHalfSurrogatePair(token), out child);
        }

        // RFC 6901 section 4: an array index is "0" or digits with no leading zero.
        if (value.ValueKind != JsonValueKind.Array
            || token.Length == 0
            || (token.Length > 1 && token[0] == '0')
            || !token.All(char.IsAsciiDigit)
            || !int.TryParse(token, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)
            || index >= value.GetArrayLength())
        {
            return false;
        }

        child = value[index];
        return true;
    }

    /// <summary>
    /// Why a <c>$recursiveRef</c> value other than "#" is refused. Section 8.2.4.2.1 of the 2019-09 Core standard: "The behavior of
    /// this keyword is defined only for the value "#". Implementations MAY choose to consider other values to be errors."
    /// </summary>
    public static string RecursiveReferenceProblem(string value)
    {
        return $"is '{value}'. Section 8.2.4.2.1 of the JSON Schema 2019-09 Core standard defines '$recursiveRef' only for the value '#', "
            + "and this library refuses any other value";
    }

    /// <summary>
    /// Why the value of a reference keyword is refused, or <see langword="null"/> when it is not. The registry and the compiler both ask
    /// here, so they cannot disagree. Sections 8.2.3.1 and 8.2.3.2 of the Core standard: the value is a URI-reference.
    /// </summary>
    /// <param name="text">The value of the keyword.</param>
    /// <param name="keyword">The reference keyword.</param>
    /// <param name="dialect">The dialect of the schema resource.</param>
    /// <param name="schemaRuleBypassOptions">The checks that are switched off.</param>
    /// <param name="uriReference">
    /// The value to resolve: <paramref name="text"/>, or the same with its fragment percent-encoded when
    /// <see cref="SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters"/> lets it through.
    /// </param>
    public static string? ReferenceProblem(string text, string keyword, DialectDescription dialect, SchemaRuleBypassOptions schemaRuleBypassOptions, out string uriReference)
    {
        uriReference = text;
        bool isRecursiveReference = keyword == dialect.RecursiveReferenceKeyword;
        if (UriReference.IsUriReference(text))
        {
            return isRecursiveReference && text != "#" ? RecursiveReferenceProblem(text) : null;
        }

        string problem = $"is '{text}', which is not a URI-reference by RFC 3986";

        // The only value of $recursiveRef the library accepts is "#", so percent-encoding cannot make another value one it accepts.
        string encoded = UriReference.PercentEncodeFragment(text);
        if (isRecursiveReference || !UriReference.IsUriReference(encoded))
        {
            return problem;
        }

        if ((schemaRuleBypassOptions & SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters) == 0)
        {
            return $"{problem}. {BypassAdvice(SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters)}";
        }

        uriReference = encoded;
        return null;
    }

    /// <summary>The sentence, without its full stop, that ends the message of a refusal a member of the option would have let through.</summary>
    public static string BypassAdvice(SchemaRuleBypassOptions member)
    {
        return $"Correct the schema, or set {nameof(SchemaRuleBypassOptions)}.{member}";
    }

    /// <summary>
    /// True when an identifier is only "#" and a JSON Pointer that starts with "/", such as <c>"#/properties/blobs"</c>. The pointer
    /// is read after percent-decoding, as the fragment of a reference is. No dialect lets such a value identify a schema.
    /// </summary>
    public static bool IsPointerFragmentIdentifier(string text)
    {
        return text.StartsWith("#/", StringComparison.Ordinal)
            && UriReference.TryPercentDecode(text[1..], out string pointer)
            && JsonPointer.TryParse(pointer, out _);
    }

    /// <summary>
    /// Reads an identifier that is only a fragment with a plain name, such as <c>"#foo"</c>, in a dialect where that is a
    /// location-independent identifier. Section 8.2.3 of the draft-07 Core standard: "This value MUST begin with the number sign that
    /// specifies a fragment ("#"), then a letter ([A-Za-z]), followed by any number of letters, digits ([0-9]), hyphens ("-"),
    /// underscores ("_"), colons (":"), or periods (".")."
    /// </summary>
    /// <remarks>
    /// In a dialect with <see cref="DialectDescription.PlainNameFragmentAfterPathInIdentifier"/>, the fragment may also follow a URI,
    /// as in <c>"t/inner.json#a"</c>. Section 7.2.2 of the draft-04 Core standard.
    /// </remarks>
    public static bool TryReadPlainNameIdentifier(string text, DialectDescription dialect, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? name)
    {
        name = null;
        int hash = text.IndexOf('#', StringComparison.Ordinal);
        if (!dialect.PlainNameFragmentInIdentifier
            || hash < 0
            || (hash > 0 && !dialect.PlainNameFragmentAfterPathInIdentifier)
            || !dialect.AnchorPattern.IsMatch(text[(hash + 1)..]))
        {
            return false;
        }

        name = text[(hash + 1)..];
        return true;
    }

    /// <summary>
    /// Reads the value of a <c>$schema</c> when it is a string that holds a URI with a scheme. Section 8.1.1 of the Core standard.
    /// The registry and the compiler both read a value here, so they cannot disagree on the URI it is.
    /// </summary>
    public static bool TryReadMetaSchemaUri(JsonElement value, SchemaDocument document, out UriReference metaSchemaUri)
    {
        metaSchemaUri = default;
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string text = JsonText.GetString(value);
        if (!UriReference.IsUri(text))
        {
            return false;
        }

        // The value has a scheme, so the base URI does not change the result. It is resolved only to normalise it the same way
        // the reference to it is normalised.
        metaSchemaUri = document.RetrievalUriReference.Resolve(UriReference.Parse(text));
        return true;
    }

    /// <summary>
    /// The dialect whose own meta-schema a <c>$schema</c> names, or <see langword="null"/> when it names another schema or nothing.
    /// It is for a <c>$schema</c> the registry does not read. The fragment is followed in the built-in meta-schemas as
    /// the one of a <c>$schema</c> at a document root is, so a plain name of the root counts.
    /// </summary>
    /// <param name="metaSchemaUri">The URI, as <see cref="TryReadMetaSchemaUri"/> gives it.</param>
    public static DialectDescription? FindDialectByMetaSchema(UriReference metaSchemaUri)
    {
        return SharedMetaSchemas.Value.indexer.FindDialectMetaSchema(metaSchemaUri)?.Dialect;
    }

    /// <summary>Reads the members of a JSON object. When a name appears twice, the last one wins, as System.Text.Json does.</summary>
    public static Dictionary<string, JsonElement> ReadKeywords(JsonElement value)
    {
        Dictionary<string, JsonElement> keywords = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            keywords[JsonText.GetName(property)] = property.Value;
        }

        return keywords;
    }

    /// <summary>Walks documents and records their schema locations, resources, identifiers and references.</summary>
    private sealed class Indexer
    {
        private readonly bool strict;
        private readonly UriReference defaultMetaSchemaUri;
        private readonly DialectDescription defaultDialect;
        private readonly SchemaRuleBypassOptions schemaRuleBypassOptions;

        // The first walk finds the meta-schemas. During the first walk this is the indexer itself. During the last walk it is the
        // first walk's indexer, whose resources and settled decisions no longer change, so the last walk makes the same decisions.
        private readonly Indexer discovery;
        private readonly bool discovering;

        // Only the first walk uses these.
        private readonly List<SchemaDocument> documents;
        private readonly Dictionary<string, JsonElement> builtInRootsByUri;
        private readonly Dictionary<string, List<WaitingSchema>> waitingByUri = new(StringComparer.Ordinal);
        private readonly Queue<WaitingSchema> ready = new();
        private List<WaitingSchema> waitingForFragments = [];
        private int locationCount;

        // The decisions made when nothing more could be learned, by the first walk's document and the pointer of the resource root.
        private readonly Dictionary<(SchemaDocument Document, string Pointer), MetaSchemaDecision> settledDecisions = [];

        // For each document this indexer walks, the same document as the first walk walked it. The first walk maps each to itself.
        private readonly Dictionary<SchemaDocument, SchemaDocument> discoveredDocuments = [];

        private bool readingValueAsSchema;

        private Indexer(bool strict, Indexer? discovery, List<SchemaDocument> documents, Indexer? sharedMetaSchemas, UriReference defaultMetaSchemaUri, DialectDescription defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
        {
            this.strict = strict;
            this.discovery = discovery ?? this;
            discovering = discovery is null;
            this.documents = documents;
            this.defaultMetaSchemaUri = defaultMetaSchemaUri;
            this.defaultDialect = defaultDialect;
            this.schemaRuleBypassOptions = schemaRuleBypassOptions;
            if (sharedMetaSchemas is not null)
            {
                // The claims are copied, because this walk adds its own. The roots are only read.
                ResourcesByUri = new Dictionary<string, SchemaResource>(sharedMetaSchemas.ResourcesByUri, StringComparer.Ordinal);
                builtInRootsByUri = sharedMetaSchemas.discovery.builtInRootsByUri;
                return;
            }

            ResourcesByUri = new Dictionary<string, SchemaResource>(StringComparer.Ordinal);
            builtInRootsByUri = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (SchemaDocument document in documents.Where(document => document.IsBuiltIn))
            {
                builtInRootsByUri.TryAdd(document.RetrievalUriReference.ToString(), document.Root);
            }
        }

        /// <summary>The URIs claimed so far, with the resource that claimed each.</summary>
        public Dictionary<string, SchemaResource> ResourcesByUri { get; }

        /// <summary>The documents the first walk walked, in the order they were given.</summary>
        public IReadOnlyList<SchemaDocument> DiscoveredDocuments => documents;

        /// <summary>
        /// The indexer of the first walk. Two schemas that claim one URI are not refused here: the first claim is kept, and the last
        /// walk refuses them.
        /// </summary>
        /// <param name="documents">
        /// Every document to walk. The built-in meta-schemas come first, when they are not shared. The first walk records what it finds in them.
        /// </param>
        /// <param name="sharedMetaSchemas">The indexer of the shared built-in meta-schemas, or <see langword="null"/> when <paramref name="documents"/> holds them.</param>
        /// <param name="defaultMetaSchemaUri">The meta-schema of a document root with no <c>$schema</c>.</param>
        /// <param name="defaultDialect">The dialect of a document root with no <c>$schema</c>.</param>
        /// <param name="schemaRuleBypassOptions">The checks that are switched off.</param>
        public static Indexer ForDiscovery(List<SchemaDocument> documents, Indexer? sharedMetaSchemas, UriReference defaultMetaSchemaUri, DialectDescription defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
        {
            return new Indexer(strict: false, discovery: null, documents, sharedMetaSchemas, defaultMetaSchemaUri, defaultDialect, schemaRuleBypassOptions);
        }

        /// <summary>The indexer of the last walk. It refuses two schemas that claim one URI.</summary>
        public static Indexer ForFinalWalk(Indexer discovery, Indexer? sharedMetaSchemas, UriReference defaultMetaSchemaUri, DialectDescription defaultDialect, SchemaRuleBypassOptions schemaRuleBypassOptions)
        {
            return new Indexer(strict: true, discovery, [], sharedMetaSchemas, defaultMetaSchemaUri, defaultDialect, schemaRuleBypassOptions);
        }

        /// <summary>
        /// The first walk. Every document is walked, and each schema object that waits for a URI is walked again as soon as a
        /// resource claims that URI. A wait for a fragment is tried again once nothing else is left to do, until a round of tries
        /// finds no new schema location. When objects still wait after that, <see cref="SettleWhatCannotBeKnown"/> decides for some
        /// of them, and the work goes on, until no object waits.
        /// </summary>
        public void Discover()
        {
            foreach (SchemaDocument document in documents)
            {
                IndexDocument(document, document);
                WalkReady();
            }

            while (true)
            {
                RetryFragments();
                if (!SettleWhatCannotBeKnown())
                {
                    return;
                }

                WalkReady();
            }
        }

        /// <summary>Walks a document from its root.</summary>
        /// <param name="document">The document to walk.</param>
        /// <param name="discovered">The same document as the first walk walked it. On the first walk, the document itself.</param>
        public void IndexDocument(SchemaDocument document, SchemaDocument discovered)
        {
            discoveredDocuments.Add(document, discovered);
            WalkSchema(document, document.Root, string.Empty, parent: null, identifiers: true);
        }

        private void RetryFragments()
        {
            while (waitingForFragments.Count > 0)
            {
                int locationsBefore = locationCount;
                foreach (WaitingSchema waiting in waitingForFragments)
                {
                    ready.Enqueue(waiting);
                }

                waitingForFragments = [];
                WalkReady();
                if (locationCount == locationsBefore)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Decides for schema objects that still wait when nothing more can be learned, and queues them to be walked. Every object
        /// that waits is the root of a schema resource with a <c>$schema</c>. Its fallback dialect is the dialect of the resource
        /// around it, or the default dialect for a document root, and it is the only dialect it is ever given here.
        /// When the <c>$schema</c> of the objects name each other in a loop, every loop is settled: a loop whose members have the same
        /// fallback dialect takes it, with the vocabularies of the member each one names, and a loop whose members have different
        /// fallback dialects is refused. When there is no loop, every object whose <c>$schema</c> names nothing takes its fallback
        /// dialect, all at once. Every decision rests on the set of waiting objects and on what is claimed, not on any order.
        /// </summary>
        /// <returns>False when no object waits.</returns>
        private bool SettleWhatCannotBeKnown()
        {
            List<WaitingSchema> waitingSchemas = [.. waitingByUri.Values.SelectMany(waiting => waiting), .. waitingForFragments];
            if (waitingSchemas.Count == 0)
            {
                return false;
            }

            // A URI is known when a resource claims it, when it is the retrieval URI of a document whose root waits, or when the
            // resource around a waiting object gives that object its identifier. A URI given to two waiting objects names neither,
            // and the last walk refuses the two claims.
            Dictionary<string, List<WaitingSchema>> waitingByKnownUri = new(StringComparer.Ordinal);
            Dictionary<string, List<WaitingSchema>> rootsByFallbackIdentifier = new(StringComparer.Ordinal);
            foreach (WaitingSchema waiting in waitingSchemas)
            {
                UriReference knownUri = waiting.Parent is null ? waiting.Document.RetrievalUriReference : waiting.EmbeddedIdentifier!.Value;
                AddToList(waitingByKnownUri, knownUri.ToString(), waiting);
                if (waiting.Parent is null
                    && ReadId(defaultDialect.SelectKeywords(ReadKeywords(waiting.Element), isResourceRoot: true), defaultDialect, waiting.Document.RetrievalUriReference) is UriReference rootIdentifier)
                {
                    AddToList(rootsByFallbackIdentifier, rootIdentifier.ToString(), waiting);
                }
            }

            Dictionary<WaitingSchema, WaitingSchema?> named = new(ReferenceEqualityComparer.Instance);
            foreach (WaitingSchema waiting in waitingSchemas)
            {
                named.Add(waiting, Named(waiting, waitingByKnownUri, rootsByFallbackIdentifier));
            }

            Dictionary<WaitingSchema, MetaSchemaDecision> decisions = new(ReferenceEqualityComparer.Instance);
            foreach (List<WaitingSchema> loop in FindLoops(waitingSchemas, named))
            {
                DialectDescription sharedFallback = loop[0].FallbackDialect;
                bool sameFallback = loop.All(member => ReferenceEquals(member.FallbackDialect, sharedFallback));
                foreach (WaitingSchema member in loop)
                {
                    decisions.Add(member, sameFallback
                        ? new MetaSchemaDecision(sharedFallback, VocabularyUris.ReadVocabularies(named[member]!.Element, sharedFallback), false, null, null, null)
                        : new MetaSchemaDecision(member.FallbackDialect, member.FallbackDialect.DefaultVocabularies, false, null, null, LoopAcrossDialectsProblem(member)));
                }
            }

            if (decisions.Count == 0)
            {
                // There is no loop, so at least one object names nothing.
                foreach (WaitingSchema waiting in waitingSchemas.Where(waiting => named[waiting] is null))
                {
                    decisions.Add(waiting, new MetaSchemaDecision(waiting.FallbackDialect, waiting.FallbackDialect.DefaultVocabularies, false, waiting.MetaSchemaUri, null, null));
                }
            }

            if (decisions.Count == 0)
            {
                throw new InvalidOperationException("Schema objects wait for their meta-schemas, and none of them could be settled. This is a fault in the library.");
            }

            waitingByUri.Clear();
            waitingForFragments = [];
            foreach (WaitingSchema waiting in waitingSchemas)
            {
                if (decisions.TryGetValue(waiting, out MetaSchemaDecision decision))
                {
                    settledDecisions.Add((waiting.Document, waiting.Pointer), decision);
                    ready.Enqueue(waiting);
                }
                else
                {
                    Wait(waiting);
                }
            }

            return true;
        }

        /// <summary>
        /// What the <c>$schema</c> of a waiting object names when nothing more can be learned: a waiting object, or
        /// <see langword="null"/> for nothing. A fragment that is not empty names nothing. A known URI names the object that has it.
        /// A URI that is not known names the document root whose identifier, read with its fallback dialect, gives that URI, when
        /// only one waiting document root does.
        /// </summary>
        private WaitingSchema? Named(WaitingSchema waiting, Dictionary<string, List<WaitingSchema>> waitingByKnownUri, Dictionary<string, List<WaitingSchema>> rootsByFallbackIdentifier)
        {
            if (!string.IsNullOrEmpty(waiting.MetaSchemaUri.Fragment))
            {
                return null;
            }

            string uri = waiting.MetaSchemaUri.WithoutFragment().ToString();
            if (ResourcesByUri.ContainsKey(uri))
            {
                // A claimed URI walks again every object that waits for it, and the object then takes the dialect of the resource.
                throw new InvalidOperationException($"A schema object waits for the meta-schema '{uri}', which is claimed. This is a fault in the library.");
            }

            if (waitingByKnownUri.TryGetValue(uri, out List<WaitingSchema>? owners))
            {
                return owners.Count == 1 ? owners[0] : null;
            }

            return rootsByFallbackIdentifier.TryGetValue(uri, out List<WaitingSchema>? roots) && roots.Count == 1 ? roots[0] : null;
        }

        /// <summary>
        /// The loops among waiting objects, each in the order its members name each other. Each object names at most one, so it is
        /// in at most one loop, and the loops do not depend on the order of the list.
        /// </summary>
        private static List<List<WaitingSchema>> FindLoops(List<WaitingSchema> waitingSchemas, Dictionary<WaitingSchema, WaitingSchema?> named)
        {
            List<List<WaitingSchema>> loops = [];
            HashSet<WaitingSchema> finished = new(ReferenceEqualityComparer.Instance);
            foreach (WaitingSchema start in waitingSchemas)
            {
                Dictionary<WaitingSchema, int> positions = new(ReferenceEqualityComparer.Instance);
                List<WaitingSchema> path = [];
                WaitingSchema? node = start;
                while (node is not null && !finished.Contains(node))
                {
                    if (positions.TryGetValue(node, out int loopStart))
                    {
                        loops.Add(path[loopStart..]);
                        break;
                    }

                    positions.Add(node, path.Count);
                    path.Add(node);
                    node = named[node];
                }

                finished.UnionWith(path);
            }

            return loops;
        }

        private static string LoopAcrossDialectsProblem(WaitingSchema member)
        {
            return $"Its meta-schema '{member.MetaSchemaUri}' is in a loop of custom meta-schemas that name each other, and the members of the loop "
                + "are in places with different dialects, so no dialect can be taken from the loop. So the dialect and the vocabularies of this "
                + "resource cannot be known. Sections 8.1.2 and 9.3.2 of the JSON Schema Core standard.";
        }

        private static void AddToList(Dictionary<string, List<WaitingSchema>> lists, string key, WaitingSchema waiting)
        {
            if (!lists.TryGetValue(key, out List<WaitingSchema>? list))
            {
                list = [];
                lists.Add(key, list);
            }

            list.Add(waiting);
        }

        /// <summary>
        /// Adds a value that is not at a schema location as a schema, because a reached JSON Pointer reference names it.
        /// Identifiers inside it are not identifiers, because the standard does not say a schema is there. It is in the resource around it.
        /// Its locations are not in <see cref="SchemaDocument.LocationsInOrder"/>, so they are compiled only when they are reached.
        /// </summary>
        public SchemaLocation IndexValueAsSchema(SchemaDocument document, JsonElement value, string pointer, SchemaResource enclosingResource)
        {
            readingValueAsSchema = true;
            try
            {
                return WalkSchema(document, value, pointer, enclosingResource, identifiers: false)!;
            }
            finally
            {
                readingValueAsSchema = false;
            }
        }

        private void WalkReady()
        {
            while (ready.TryDequeue(out WaitingSchema? waiting))
            {
                WalkSchema(waiting.Document, waiting.Element, waiting.Pointer, waiting.Parent, waiting.Identifiers);
            }
        }

        /// <summary>
        /// Walks one schema and the schemas under it. Returns <see langword="null"/> when the value is not a schema, and on the first walk
        /// also when the schema waits for its meta-schema.
        /// </summary>
        private SchemaLocation? WalkSchema(SchemaDocument document, JsonElement element, string pointer, SchemaResource? parent, bool identifiers)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();

            if (element.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            if (document.Locations.TryGetValue(pointer, out SchemaLocation? existing))
            {
                return existing;
            }

            DialectDescription fallbackDialect = parent?.Dialect ?? defaultDialect;
            if (element.ValueKind != JsonValueKind.Object)
            {
                SchemaResource booleanResource = parent
                    ?? AddResource(document, pointer, element, document.RetrievalUriReference, null, Decide(defaultMetaSchemaUri, document, pointer, fallbackDialect));
                return AddLocation(document, new SchemaLocation(booleanResource, pointer, element));
            }

            Dictionary<string, JsonElement> keywords = ReadKeywords(element);

            // A subschema is the root of an embedded resource when it has the identifier keyword of the resource around it. Section
            // 9.3.1 of the Core standard: "Each embedded JSON Schema Resource MUST identify itself with a URI using the "$id" keyword".
            // The identifier is read with the dialect around the object, so an identifier next to $ref is not one in a dialect where
            // $ref makes the other keywords ignored. Section 8.3 of the draft-07 Core standard.
            UriReference? embeddedId = parent is not null && identifiers
                ? ReadId(parent.Dialect.SelectKeywords(keywords, isResourceRoot: false), parent.Dialect, parent.CanonicalUri)
                : null;

            // $schema is read at a document root, where the dialect it names decides which keyword is the identifier, and at the root
            // of an embedded resource, where it decides the dialect inside the resource. Section 8.1.1 of the Core standard allows
            // $schema only at the root of a schema resource. Section 9.3.2: a resource with no $schema of its own has the dialect of
            // the resource around it. In a dialect that allows $schema only at the root of a document, such as draft-07, a $schema in
            // a subschema is not read here, and the compiler refuses it, or ignores it under SchemaRuleBypassOptions.SchemaKeywordInSubschema.
            MetaSchemaDecision? decision = null;
            if ((parent is null || (embeddedId is not null && !parent.Dialect.MetaSchemaKeywordOnlyAtDocumentRoot))
                && keywords.TryGetValue(DialectDescription.MetaSchemaKeyword, out JsonElement metaSchemaValue)
                && TryReadMetaSchemaUri(metaSchemaValue, document, out UriReference metaSchemaUri))
            {
                MetaSchemaDecision made = Decide(metaSchemaUri, document, pointer, fallbackDialect);
                if (made.Waiting is MetaSchemaTarget waiting)
                {
                    Wait(new WaitingSchema(document, element, pointer, parent, identifiers, metaSchemaUri, embeddedId, fallbackDialect, waiting.WaitForUri));
                    return null;
                }

                decision = made;
            }

            SchemaResource resource;
            if (parent is null)
            {
                // The identifier of a document root is read with the dialect $schema named, or the default one. In a dialect where
                // $ref makes the other keywords ignored, an identifier next to $ref is not one. Section 8.3 of the draft-07 Core standard.
                // Section 9.1.1 of the Core standard: the retrieval URI is the base URI of the document, unless the root has an $id.
                DialectDescription rootDialect = decision?.Dialect ?? fallbackDialect;
                Dictionary<string, JsonElement> identifierKeywords = rootDialect.SelectKeywords(keywords, isResourceRoot: true);
                UriReference canonicalUri = ReadId(identifierKeywords, rootDialect, document.RetrievalUriReference) ?? document.RetrievalUriReference;
                resource = AddResource(document, pointer, element, canonicalUri, null, decision ?? Decide(defaultMetaSchemaUri, document, pointer, fallbackDialect));
            }
            else if (embeddedId is UriReference id)
            {
                // Section 8.2.1 of the Core standard: an $id in a subschema starts a schema resource embedded in the document.
                resource = AddResource(document, pointer, element, id, parent, decision);
            }
            else
            {
                resource = parent;
            }

            // From here the object is read with the dialect of its resource, which knows only its own keywords.
            Dictionary<string, JsonElement> selected = resource.Dialect.SelectKeywords(keywords, isResourceRoot: pointer == resource.RootPointer);
            SchemaLocation location = AddLocation(document, new SchemaLocation(resource, pointer, element));
            if (identifiers)
            {
                ReadAnchors(selected, document, resource, pointer);
                ReadRecursiveAnchor(selected, location);
                if (embeddedId is not null && parent is not null && !ReferenceEquals(resource.Dialect, parent.Dialect))
                {
                    ReadEnclosingPlainName(keywords, document, resource, parent.Dialect, pointer);
                }
            }

            foreach (string keyword in resource.Dialect.ReferenceKeywords)
            {
                AddReference(selected, document, resource, pointer, keyword);
            }

            WalkSubschemas(selected, document, location, identifiers);
            return location;
        }

        /// <param name="metaSchemaUri">The <c>$schema</c> of a resource, or the meta-schema of the default dialect for a document root with none.</param>
        /// <param name="document">The document of the schema object the decision is for.</param>
        /// <param name="pointer">The pointer of the schema object the decision is for.</param>
        /// <param name="fallback">The dialect the object has when its meta-schema is not found: the dialect around it, or the default one.</param>
        private MetaSchemaDecision Decide(UriReference metaSchemaUri, SchemaDocument document, string pointer, DialectDescription fallback)
        {
            // A decision the first walk settled when nothing more could be learned is kept as it was made. What the first walk found
            // after it, such as a resource that now has the URI of the $schema, does not change it.
            if (discovery.settledDecisions.TryGetValue((discoveredDocuments[document], pointer), out MetaSchemaDecision settled))
            {
                return settled;
            }

            // The built-in meta-schemas name each other before all of them are walked, so their plain URIs are known from the start.
            if (DialectDescription.ForMetaSchemaUri(metaSchemaUri) is DialectDescription named)
            {
                JsonElement namedRoot = discovery.builtInRootsByUri[named.MetaSchemaUri];
                return new MetaSchemaDecision(named, VocabularyUris.ReadVocabularies(namedRoot, named), UsesDialectMetaSchema: true, AssumedMetaSchemaUri: null, Waiting: null, VocabulariesProblem: null);
            }

            MetaSchemaTarget target = discovery.Find(metaSchemaUri);
            switch (target.Kind)
            {
                case MetaSchemaTargetKind.Resource:
                    // A custom meta-schema gives the dialect its own $schema gave it, so its $vocabulary is read with that dialect's URIs.
                    // A resource is made only once its dialect is known, so the dialect is taken only from what is known.
                    // It can also be the dialect's own meta-schema, named by a plain name of its root, such as "#meta" in 2020-12.
                    SchemaResource metaSchema = target.Resource!;
                    return new MetaSchemaDecision(metaSchema.Dialect, VocabularyUris.ReadVocabularies(metaSchema.Root, metaSchema.Dialect), metaSchema.IsDialectMetaSchema, null, null, null);

                case MetaSchemaTargetKind.NotResourceRoot:
                    // The value names a schema that is not the root of a schema resource. The loader refuses it. Until then nothing is
                    // taken from it.
                    return new MetaSchemaDecision(fallback, fallback.DefaultVocabularies, false, null, null, null);

                default:
                    if (discovering)
                    {
                        // The object waits. A $schema that can never name a schema, such as a fragment whose percent-encoding is not
                        // UTF-8, waits with the fragments, and is settled when nothing more can be learned.
                        return new MetaSchemaDecision(fallback, Vocabularies.None, false, null, target, null);
                    }

                    // Every object that waited on the first walk was either walked again once its meta-schema was found, or settled.
                    // So the last walk does not come here. If it did, the object would take what a $schema that names nothing gives.
                    return new MetaSchemaDecision(fallback, fallback.DefaultVocabularies, false, metaSchemaUri, null, null);
            }
        }

        /// <summary>
        /// Finds what a meta-schema URI names on the first walk: a resource the walk made, or a reason it names nothing yet. The last
        /// walk asks the indexer of the first walk. A finished index of the built-in meta-schemas answers for them too.
        /// </summary>
        private MetaSchemaTarget Find(UriReference metaSchemaUri)
        {
            string baseUri = metaSchemaUri.WithoutFragment().ToString();
            bool claimed = ResourcesByUri.TryGetValue(baseUri, out SchemaResource? resource);
            if (!UriReference.TryPercentDecode(metaSchemaUri.Fragment ?? string.Empty, out string fragment))
            {
                return new MetaSchemaTarget(MetaSchemaTargetKind.NeverFound, null, null);
            }

            if (!claimed)
            {
                return new MetaSchemaTarget(MetaSchemaTargetKind.Missing, null, baseUri);
            }

            if (fragment.Length == 0)
            {
                return new MetaSchemaTarget(MetaSchemaTargetKind.Resource, resource, null);
            }

            // Section 9.2 of the Core standard: a fragment is a JSON Pointer from the resource root, or a plain name.
            string? pointer;
            if (fragment[0] == '/')
            {
                if (!JsonPointer.TryParse(fragment, out List<string> tokens))
                {
                    return new MetaSchemaTarget(MetaSchemaTargetKind.NeverFound, null, null);
                }

                pointer = resource!.RootPointer;
                foreach (string token in tokens)
                {
                    pointer = JsonPointer.Append(pointer, token);
                }
            }
            else
            {
                pointer = resource!.Anchors.GetValueOrDefault(fragment);
            }

            if (pointer is null || !resource.Document.Locations.TryGetValue(pointer, out SchemaLocation? location))
            {
                // The schema may be in a part of the document that waits for its own meta-schema.
                return new MetaSchemaTarget(MetaSchemaTargetKind.FragmentPending, null, null);
            }

            return location.Pointer == location.Resource.RootPointer
                ? new MetaSchemaTarget(MetaSchemaTargetKind.Resource, location.Resource, null)
                : new MetaSchemaTarget(MetaSchemaTargetKind.NotResourceRoot, null, null);
        }

        /// <summary>The dialect's own meta-schema a URI names, whatever its fragment, or <see langword="null"/> when it names something else.</summary>
        public SchemaResource? FindDialectMetaSchema(UriReference metaSchemaUri)
        {
            return Find(metaSchemaUri).Resource is { IsDialectMetaSchema: true } metaSchema ? metaSchema : null;
        }

        private void Wait(WaitingSchema waitingSchema)
        {
            if (waitingSchema.WaitForUri is string uri)
            {
                AddToList(waitingByUri, uri, waitingSchema);
            }
            else
            {
                waitingForFragments.Add(waitingSchema);
            }
        }

        private SchemaResource AddResource(SchemaDocument document, string pointer, JsonElement element, UriReference canonicalUri, SchemaResource? parent, MetaSchemaDecision? decision)
        {
            SchemaResource resource = new(document, pointer, element, canonicalUri, parent);
            document.Resources.Add(resource);
            parent?.EmbeddedResources.Add(resource);

            if (parent is null)
            {
                // A root $id that resolves to the retrieval URI is the same schema named twice. Section 4.3.5 of the Core standard.
                Claim(document.RetrievalUriReference.ToString(), resource, pointer);
            }

            Claim(resource.CanonicalUriText, resource, pointer);

            // Section 8.1.1 of the Core standard: $schema counts only at the root of a schema resource.
            // Section 9.3.2: a resource with no $schema has the dialect of the resource around it.
            DialectDescription fallbackDialect = parent?.Dialect ?? defaultDialect;
            if ((parent is null || !parent.Dialect.MetaSchemaKeywordOnlyAtDocumentRoot)
                && element.ValueKind == JsonValueKind.Object
                && JsonText.TryGetProperty(element, DialectDescription.MetaSchemaKeyword, out JsonElement schemaValue)
                && schemaValue.ValueKind == JsonValueKind.String)
            {
                string text = JsonText.GetString(schemaValue);
                UriReference metaSchemaUri = canonicalUri.Resolve(UriReference.Parse(text));
                string? problem = UriReference.IsUri(text) ? null : $"is '{text}', which is not a URI with a scheme. It must be an absolute URI";
                resource.MetaSchemaReference = CreateReference(document, resource, pointer, DialectDescription.MetaSchemaKeyword, metaSchemaUri, problem);
                if (problem is null)
                {
                    Apply(resource, decision ?? throw new InvalidOperationException($"The meta-schema of the resource '{resource.CanonicalUriText}' was not decided before the resource was made. This is a fault in the library."));
                    resource.MetaSchemaUriProblem = FindMetaSchemaUriProblem(text, metaSchemaUri.ToString(), JsonPointer.Append(pointer, DialectDescription.MetaSchemaKeyword), resource.Dialect);
                }
                else
                {
                    // The value is refused when the document is checked. Until then the resource has the dialect around it.
                    resource.Dialect = fallbackDialect;
                    resource.Vocabularies = fallbackDialect.DefaultVocabularies;
                }
            }
            else if (parent is not null)
            {
                resource.Dialect = parent.Dialect;
                resource.Vocabularies = parent.Vocabularies;
                resource.UsesDialectMetaSchema = parent.UsesDialectMetaSchema;
            }
            else
            {
                Apply(resource, decision ?? throw new InvalidOperationException($"The meta-schema of the document '{document.RetrievalUri.OriginalString}' was not decided. This is a fault in the library."));
            }

            return resource;
        }

        /// <summary>
        /// Why a <c>$schema</c> URI is refused for not being normalized, or <see langword="null"/>. The rule is the one in the text of
        /// the dialect the resource has, which is the dialect the value names, or the fallback when it names nothing. The text of
        /// draft-03 has no such rule. The dialect does not depend on the order of the documents, so this does not either.
        /// </summary>
        /// <param name="text">The value of the <c>$schema</c>, a URI with a scheme.</param>
        /// <param name="normalized">
        /// The normalized URI the library reads the value as. It is equal to <paramref name="text"/> exactly when that is normalized.
        /// </param>
        /// <param name="keywordPointer">The JSON Pointer to the <c>$schema</c> from the document root.</param>
        /// <param name="dialect">The dialect of the resource.</param>
        private string? FindMetaSchemaUriProblem(string text, string normalized, string keywordPointer, DialectDescription dialect)
        {
            if (dialect.NormalizedMetaSchemaUriSection is not string section
                || (schemaRuleBypassOptions & SchemaRuleBypassOptions.SchemaUriNotNormalized) != 0
                || string.Equals(text, normalized, StringComparison.Ordinal))
            {
                return null;
            }

            return $"The value at '{keywordPointer}' is '{text}', which is not a normalized URI. Its normalized form is '{normalized}'. "
                + $"Section {section} of the JSON Schema {dialect.Name} Core standard says the URI in '$schema' must be normalized. "
                + $"{BypassAdvice(SchemaRuleBypassOptions.SchemaUriNotNormalized)}.";
        }

        private static void Apply(SchemaResource resource, MetaSchemaDecision decision)
        {
            resource.Dialect = decision.Dialect;
            resource.Vocabularies = decision.Vocabularies;
            resource.UsesDialectMetaSchema = decision.UsesDialectMetaSchema;
            resource.AssumedMetaSchemaUri = decision.AssumedMetaSchemaUri;
            resource.VocabulariesProblem = decision.VocabulariesProblem;
        }

        private void Claim(string uri, SchemaResource resource, string pointer)
        {
            if (ResourcesByUri.TryAdd(uri, resource))
            {
                // On the first walk, the schema objects that waited for this URI are walked again.
                if (discovering && waitingByUri.Remove(uri, out List<WaitingSchema>? waiting))
                {
                    foreach (WaitingSchema waitingSchema in waiting)
                    {
                        ready.Enqueue(waitingSchema);
                    }
                }

                return;
            }

            SchemaResource existing = ResourcesByUri[uri];
            if (existing == resource || !strict)
            {
                return;
            }

            // Section 9.1.2 of the Core standard: no URI may identify more than one schema, and a validator should raise an error.
            throw ClaimedTwice(uri, existing.Document, existing.RootPointer, resource.Document, pointer);
        }

        private void ReadAnchors(Dictionary<string, JsonElement> keywords, SchemaDocument document, SchemaResource resource, string pointer)
        {
            foreach (string keyword in resource.Dialect.AnchorKeywords)
            {
                if (!keywords.TryGetValue(keyword, out JsonElement value) || value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                string name = JsonText.GetString(value);
                if (!resource.Dialect.AnchorPattern.IsMatch(name))
                {
                    continue;
                }

                AddAnchor(document, resource, pointer, name, isDynamic: keyword == resource.Dialect.DynamicAnchorKeyword);
            }

            // Section 8.2.3 of the draft-07 Core standard: an identifier that is only a plain-name fragment names the schema with that
            // plain name, resolved against the base URI of the resource it is in.
            if (keywords.TryGetValue(resource.Dialect.IdentifierKeyword, out JsonElement identifier)
                && identifier.ValueKind == JsonValueKind.String
                && TryReadPlainNameIdentifier(JsonText.GetString(identifier), resource.Dialect, out string? plainName))
            {
                AddAnchor(document, resource, pointer, plainName, isDynamic: false);
            }
        }

        /// <summary>
        /// Names the root of an embedded resource by the plain name in the identifier keyword of the dialect around it, when that
        /// dialect differs from the resource's own. The identifier of the dialect around it identifies the root, so its fragment
        /// belongs to the root too. In draft-04 and draft-03 an <c>id</c> of the form <c>path#name</c> starts a resource at
        /// <c>path</c> and names its schema there. Section 7.2.2 of the draft-04 Core standard. <see cref="ReadAnchors"/> reads
        /// plain names with the resource's own dialect, which may not read them from that keyword at all.
        /// </summary>
        private void ReadEnclosingPlainName(Dictionary<string, JsonElement> keywords, SchemaDocument document, SchemaResource resource, DialectDescription enclosingDialect, string pointer)
        {
            Dictionary<string, JsonElement> enclosingKeywords = enclosingDialect.SelectKeywords(keywords, isResourceRoot: false);
            if (enclosingKeywords.TryGetValue(enclosingDialect.IdentifierKeyword, out JsonElement identifier)
                && identifier.ValueKind == JsonValueKind.String
                && TryReadPlainNameIdentifier(JsonText.GetString(identifier), enclosingDialect, out string? plainName))
            {
                AddAnchor(document, resource, pointer, plainName, isDynamic: false);
            }
        }

        private void AddAnchor(SchemaDocument document, SchemaResource resource, string pointer, string name, bool isDynamic)
        {
            if (resource.Anchors.TryGetValue(name, out string? existingPointer) && existingPointer != pointer)
            {
                if (strict)
                {
                    // Section 8.2.2 of the Core standard leaves the same fragment name twice in one resource undefined.
                    // It is refused as two schemas that claim the same URI.
                    throw ClaimedTwice(resource.CanonicalUriText + "#" + name, document, existingPointer, document, pointer);
                }

                return;
            }

            resource.Anchors[name] = pointer;
            if (isDynamic)
            {
                resource.DynamicAnchors[name] = pointer;
            }
        }

        /// <summary>
        /// Marks a schema with <c>"$recursiveAnchor": true</c>, when the dialect of its resource has the keyword.
        /// Section 8.2.4.2.2 of the 2019-09 Core standard. A value that is not a boolean is refused when the document is checked.
        /// </summary>
        private static void ReadRecursiveAnchor(Dictionary<string, JsonElement> keywords, SchemaLocation location)
        {
            if (location.Resource.Dialect.RecursiveAnchorKeyword is string keyword
                && keywords.TryGetValue(keyword, out JsonElement value)
                && value.ValueKind == JsonValueKind.True)
            {
                location.HasRecursiveAnchor = true;
                location.Resource.ContainsRecursiveAnchor = true;
            }
        }

        private void AddReference(Dictionary<string, JsonElement> keywords, SchemaDocument document, SchemaResource resource, string pointer, string keyword)
        {
            if (!keywords.TryGetValue(keyword, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            {
                return;
            }

            // Sections 8.2.3.1 and 8.2.3.2 of the Core standard: the value is a URI-reference, resolved against the current base URI.
            string text = JsonText.GetString(value);
            string? problem = ReferenceProblem(text, keyword, resource.Dialect, schemaRuleBypassOptions, out string uriReference);
            UriReference absoluteUri = resource.CanonicalUri.Resolve(UriReference.Parse(uriReference));
            CreateReference(document, resource, pointer, keyword, absoluteUri, problem);
        }

        private static SchemaReference CreateReference(SchemaDocument document, SchemaResource resource, string pointer, string keyword, UriReference absoluteUri, string? syntaxProblem)
        {
            string fromResourceRoot = JsonPointer.Append(pointer[resource.RootPointer.Length..], keyword);
            SchemaReference reference = new(keyword, pointer, resource, absoluteUri, resource.CanonicalUriText + "#" + JsonPointer.ToUriFragment(fromResourceRoot), syntaxProblem);
            document.References.Add(reference);
            document.ReferencesBySchema[(pointer, keyword)] = reference;
            return reference;
        }

        /// <summary>Walks the keywords that hold schemas in effect for the schema's resource, as <see cref="DialectDescription"/> lists them.</summary>
        private void WalkSubschemas(Dictionary<string, JsonElement> keywords, SchemaDocument document, SchemaLocation location, bool identifiers)
        {
            SchemaResource resource = location.Resource;
            foreach (SubschemaKeyword keyword in resource.Dialect.SubschemaKeywords)
            {
                if (!DialectDescription.HoldsSchemas(keyword, resource) || !keywords.TryGetValue(keyword.Name, out JsonElement value))
                {
                    continue;
                }

                bool applied = DialectDescription.IsApplied(keyword, keywords);
                string keywordPointer = JsonPointer.Append(location.Pointer, keyword.Name);
                switch (keyword.Shape)
                {
                    case SubschemaShape.Schema:
                        AddChild(location, WalkSchema(document, value, keywordPointer, resource, identifiers), applied, keyword.AlwaysAppliesInPlace);
                        break;

                    case SubschemaShape.SchemaOrArrayOfSchemas when value.ValueKind != JsonValueKind.Array:
                        AddChild(location, WalkSchema(document, value, keywordPointer, resource, identifiers), applied, keyword.AlwaysAppliesInPlace);
                        break;

                    // A type name in a draft-03 type or disallow is not a schema. WalkSchema finds no schema there.
                    case SubschemaShape.ArrayOfSchemas or SubschemaShape.SchemaOrArrayOfSchemas or SubschemaShape.TypeNameOrArrayOfTypeNamesAndSchemas
                        when value.ValueKind == JsonValueKind.Array:
                        int index = 0;
                        foreach (JsonElement item in value.EnumerateArray())
                        {
                            AddChild(location, WalkSchema(document, item, JsonPointer.Append(keywordPointer, index), resource, identifiers), applied, keyword.AlwaysAppliesInPlace);
                            index++;
                        }

                        break;

                    // A member whose value is an array or a string is not a schema. WalkSchema finds no schema there.
                    case SubschemaShape.ObjectOfSchemas or SubschemaShape.ObjectOfSchemasOrArrays or SubschemaShape.ObjectOfSchemasArraysOrStrings
                        when value.ValueKind == JsonValueKind.Object:
                        foreach ((string name, JsonElement member) in ReadMembersInOrdinalOrder(value))
                        {
                            AddChild(location, WalkSchema(document, member, JsonPointer.Append(keywordPointer, name), resource, identifiers), applied, keyword.AlwaysAppliesInPlace);
                        }

                        break;
                }
            }
        }

        /// <summary>
        /// Reads the members of a JSON object in the ordinal order of their names, whatever their order in the JSON text, so that the
        /// order of what the walk records does not depend on it. When a name appears twice, the last one wins.
        /// The keywords of a schema object are read by the fixed lists of its dialect, not in the order of the JSON text, so they
        /// need no sorting.
        /// </summary>
        private static IEnumerable<KeyValuePair<string, JsonElement>> ReadMembersInOrdinalOrder(JsonElement value)
        {
            return ReadKeywords(value).OrderBy(member => member.Key, StringComparer.Ordinal);
        }

        private static void AddChild(SchemaLocation location, SchemaLocation? child, bool applied, bool alwaysInPlace)
        {
            if (child is null)
            {
                return;
            }

            if (applied)
            {
                location.AppliedSubschemas.Add(child);
            }

            if (alwaysInPlace)
            {
                location.AlwaysInPlaceSubschemas.Add(child);
            }
        }

        private SchemaLocation AddLocation(SchemaDocument document, SchemaLocation location)
        {
            document.Locations.Add(location.Pointer, location);
            locationCount++;
            if (!readingValueAsSchema)
            {
                document.LocationsInOrder.Add(location);
                location.Resource.Locations.Add(location);
            }

            return location;
        }

        /// <summary>
        /// Reads <c>$id</c>, resolved against the base URI, with no fragment. Section 8.2.1 of the Core standard.
        /// A value that is not a string, that is not a URI-reference, or that has a fragment that is not empty, is not an identifier.
        /// The check against the meta-schema and the compiler refuse it when the document is evaluated. The compiler lets a JSON Pointer
        /// fragment through under <see cref="SchemaRuleBypassOptions.IdentifierWithPointerFragment"/>, and it is not an identifier then either.
        /// </summary>
        private static UriReference? ReadId(Dictionary<string, JsonElement> keywords, DialectDescription dialect, UriReference baseUri)
        {
            if (!keywords.TryGetValue(dialect.IdentifierKeyword, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string text = JsonText.GetString(value);
            if (!UriReference.IsUriReference(text))
            {
                return null;
            }

            UriReference id = UriReference.Parse(text);
            if (!string.IsNullOrEmpty(id.Fragment)
                && !(TryReadPlainNameIdentifier(text, dialect, out _) && text[0] != '#'))
            {
                return null;
            }

            return baseUri.Resolve(id).WithoutFragment();
        }

        private static InvalidSchemaException ClaimedTwice(string uri, SchemaDocument firstDocument, string firstPointer, SchemaDocument secondDocument, string secondPointer)
        {
            // The exception names the document added later. The walk reads documents in the order of their retrieval
            // URIs, so the claim it meets second may be in the document added first.
            SchemaDocument addedLater = firstDocument.AddedPosition > secondDocument.AddedPosition ? firstDocument : secondDocument;
            return new InvalidSchemaException(
                addedLater.RetrievalUri,
                $"Two different schemas claim the URI '{uri}': the schema at '{firstPointer}' in the document with the retrieval URI "
                + $"'{firstDocument.RetrievalUri.OriginalString}', and the schema at '{secondPointer}' in the document with the retrieval URI "
                + $"'{secondDocument.RetrievalUri.OriginalString}'. Section 9.1.2 of the JSON Schema Core standard says a URI identifies one schema.",
                [],
                null);
        }

        /// <summary>
        /// The root of a schema resource whose meta-schema the first walk has not found yet. The first walk walks it again when the
        /// URI it waits for is claimed, or when it is settled. Two of them are the same only when they are the same object.
        /// </summary>
        /// <param name="Document">The document of the object.</param>
        /// <param name="Element">The object.</param>
        /// <param name="Pointer">The pointer of the object.</param>
        /// <param name="Parent">The resource around the object, or <see langword="null"/> for a document root.</param>
        /// <param name="Identifiers">Whether identifiers in the object count.</param>
        /// <param name="MetaSchemaUri">The <c>$schema</c> of the object.</param>
        /// <param name="EmbeddedIdentifier">For an embedded resource, the identifier the dialect around it gives it. <see langword="null"/> for a document root.</param>
        /// <param name="FallbackDialect">The dialect of the resource around the object, or the default dialect for a document root.</param>
        /// <param name="WaitForUri">The URI without its fragment that must be claimed first, or <see langword="null"/> when the object waits for a fragment.</param>
        private sealed class WaitingSchema(
            SchemaDocument Document,
            JsonElement Element,
            string Pointer,
            SchemaResource? Parent,
            bool Identifiers,
            UriReference MetaSchemaUri,
            UriReference? EmbeddedIdentifier,
            DialectDescription FallbackDialect,
            string? WaitForUri)
        {
            public SchemaDocument Document { get; } = Document;

            public JsonElement Element { get; } = Element;

            public string Pointer { get; } = Pointer;

            public SchemaResource? Parent { get; } = Parent;

            public bool Identifiers { get; } = Identifiers;

            public UriReference MetaSchemaUri { get; } = MetaSchemaUri;

            public UriReference? EmbeddedIdentifier { get; } = EmbeddedIdentifier;

            public DialectDescription FallbackDialect { get; } = FallbackDialect;

            public string? WaitForUri { get; } = WaitForUri;
        }

        private enum MetaSchemaTargetKind
        {
            /// <summary>The root of a schema resource the first walk made.</summary>
            Resource,

            /// <summary>A schema that is not the root of a schema resource.</summary>
            NotResourceRoot,

            /// <summary>Nothing claims the URI yet.</summary>
            Missing,

            /// <summary>The URI is claimed, and its fragment names no schema yet.</summary>
            FragmentPending,

            /// <summary>The URI can never name a schema, such as a fragment whose percent-encoding is not UTF-8.</summary>
            NeverFound,
        }

        /// <param name="WaitForUri">For <see cref="MetaSchemaTargetKind.Missing"/>, the URI without its fragment that must be claimed first.</param>
        private readonly record struct MetaSchemaTarget(MetaSchemaTargetKind Kind, SchemaResource? Resource, string? WaitForUri);

        /// <summary>What a schema resource takes from its meta-schema.</summary>
        /// <param name="AssumedMetaSchemaUri">The meta-schema URI when it was not found and the vocabularies were assumed.</param>
        /// <param name="Waiting">On the first walk, what the decision waits for, or <see langword="null"/> when it is made.</param>
        /// <param name="VocabulariesProblem">
        /// Why the vocabularies of the resource cannot be known, or <see langword="null"/>. Set for the members of a loop of custom
        /// meta-schemas whose members are in places with different dialects.
        /// </param>
        private readonly record struct MetaSchemaDecision(
            DialectDescription Dialect,
            Vocabularies Vocabularies,
            bool UsesDialectMetaSchema,
            UriReference? AssumedMetaSchemaUri,
            MetaSchemaTarget? Waiting,
            string? VocabulariesProblem);
    }
}
