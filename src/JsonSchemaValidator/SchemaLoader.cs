using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;

namespace JsonSchemaValidator;

/// <summary>
/// Loads a schema for evaluation, as section 9 of the Core standard ("Loading and Processing Schemas") describes:
/// it checks every schema the schema can reach, checks each document reached against its meta-schemas, and compiles the documents.
/// Everything it throws comes before the instance is looked at, so it is the same for every instance.
/// One loader serves every thread of one validator. It holds its state under one lock.
/// A load keeps what it finds as provisional until the whole load has passed every check, and only then publishes it, so a load
/// that throws leaves nothing behind that a later call could take as checked. The same schema then throws the same way on every call.
/// </summary>
internal sealed class SchemaLoader
{
    // The built-in meta-schemas of each dialect, compiled once for the process with AssertFormat not set. An entry is complete before
    // it is in here, and nothing changes it afterwards. An exception while one is made leaves no entry, so a later call makes it.
    private static readonly ConcurrentDictionary<DialectDescription, SharedCompiledMetaSchemas> SharedMetaSchemasByDialect = new();

    private readonly SchemaRegistry registry;
    private readonly Lock stateLock = new();
    private readonly CompiledSet evaluationSet;

    // AssertFormat has no effect when a schema is checked against its meta-schema: the vocabularies of the meta-schema alone decide
    // there whether format asserts. So that check uses schemas compiled with AssertFormat not set. When AssertFormat is not set the
    // two sets are the same.
    private readonly CompiledSet metaSchemaSet;

    // Published: the documents a load that passed every check found valid against their meta-schemas.
    private readonly HashSet<SchemaDocument> documentsChecked = [];

    // Provisional, for the load in progress: published when it passes, dropped when it throws.
    private readonly HashSet<SchemaDocument> documentsCheckedInThisLoad = [];
    private readonly HashSet<SchemaDocument> documentsBeingChecked = [];

    // Facts about the schema graph alone, true whatever a load finds later: each location here starts no endless cycle.
    private readonly HashSet<SchemaLocation> locationsFreeOfCycles = [];

    // Facts about each document alone: each document here holds no refused resource. The registry sets every refusal while it is
    // built and makes no resource after that, so the answer never changes.
    private readonly HashSet<SchemaDocument> documentsFreeOfRefusedResources = [];

    // SchemaRuleBypassOptions.SchemaUriNotNormalized holds for the member names of $vocabulary too, which the loader checks.
    private readonly SchemaRuleBypassOptions schemaRuleBypassOptions;

    // Facts about each meta-schema resource alone: the problem with its $vocabulary, or null when it has none.
    private readonly Dictionary<SchemaResource, string?> vocabularyProblems = [];

    public SchemaLoader(SchemaRegistry registry, bool? assertFormat, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        this.registry = registry;
        this.schemaRuleBypassOptions = schemaRuleBypassOptions;

        // format is in several built-in meta-schemas, so with AssertFormat true their compiled schemas differ, and the set makes its
        // own. With false they are the same as with not set: those two differ only under a meta-schema that lists the 2019-09 Format
        // vocabulary with true, and the one the 2019-09 files name lists it with false.
        evaluationSet = new CompiledSet(assertFormat, schemaRuleBypassOptions, registry.UsesSharedMetaSchemas && assertFormat is not true);
        metaSchemaSet = assertFormat is null ? evaluationSet : new CompiledSet(assertFormat: null, schemaRuleBypassOptions, registry.UsesSharedMetaSchemas);
    }

    /// <summary>
    /// True when this loader reads the built-in meta-schemas every validator of the process shares. A load then throws
    /// <see cref="SharedMetaSchemaChangeException"/> when it would change them.
    /// </summary>
    public bool UsesSharedMetaSchemas => registry.UsesSharedMetaSchemas;

    /// <summary>Loads the schema an absolute URI names for evaluation and returns it compiled.</summary>
    /// <exception cref="UnresolvableReferenceException">The URI names no schema, or a schema it can reach names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema the URI can reach is broken.</exception>
    /// <exception cref="SharedMetaSchemaChangeException">The load needs a loader with its own index of the built-in meta-schemas.</exception>
    public CompiledSchema Load(UriReference schemaUri)
    {
        lock (stateLock)
        {
            // A pointer that lands on a JSON object or boolean that is not at a schema location is read as a schema in the resource
            // around it, for schemaUri as for a reached reference. Section 9.4.2 of the Core standard leaves this open.
            SchemaLocation location = registry.ResolveSchemaUri(schemaUri)
                ?? throw new UnresolvableReferenceException(
                    schemaUri.ToString(),
                    null,
                    $"The schema URI '{schemaUri}' names no schema that was added to this validator.");

            bool passed = false;
            try
            {
                CompiledSchema schema = Load(location, evaluationSet);
                Publish();
                passed = true;
                return schema;
            }
            finally
            {
                if (!passed)
                {
                    DropProvisional();
                }
            }
        }
    }

    private void Publish()
    {
        documentsChecked.UnionWith(documentsCheckedInThisLoad);
        documentsCheckedInThisLoad.Clear();
        foreach (CompiledSet set in (ReadOnlySpan<CompiledSet>)[evaluationSet, metaSchemaSet])
        {
            set.Loaded.UnionWith(set.LoadedInThisLoad);
            set.LoadedInThisLoad.Clear();
        }
    }

    private void DropProvisional()
    {
        documentsCheckedInThisLoad.Clear();
        documentsBeingChecked.Clear();
        evaluationSet.LoadedInThisLoad.Clear();
        metaSchemaSet.LoadedInThisLoad.Clear();
    }

    private CompiledSchema Load(SchemaLocation location, CompiledSet set)
    {
        // Load and CheckAgainstMetaSchemas call each other once for each meta-schema in a chain of $schema keywords, and each
        // document of the chain can be shallow, so the guards on nested JSON do not cover this recursion.
        RuntimeHelpers.EnsureSufficientExecutionStack();

        if (set.UsesShared(location.Document))
        {
            // Everything a built-in meta-schema can reach is in the built-in meta-schemas of its dialect, and is compiled already.
            return GetCompiledSchema(location, set);
        }

        if (set.Loaded.Contains(location) || set.LoadedInThisLoad.Contains(location))
        {
            CompiledSchema loadedSchema = GetCompiledSchema(location, set);
            if (!loadedSchema.UnevaluatedKeywordReachableIsKnown)
            {
                // Loaded as part of the reach of another schema. Its own reach is found again once.
                SetUnevaluatedKeywordReachable(loadedSchema, Reach(location).Locations, set);
            }

            return loadedSchema;
        }

        (List<SchemaLocation> reached, List<SchemaDocument> documents) = Reach(location);

        foreach (SchemaDocument document in documents)
        {
            if (!document.IsBuiltIn)
            {
                CheckAgainstMetaSchemas(document);
            }
        }

        foreach (SchemaDocument document in documents)
        {
            CompileDocument(document, set);
        }

        // What is left is a value a reached JSON Pointer made into a schema. It is compiled only because it is reached.
        foreach (SchemaLocation reachedLocation in reached)
        {
            if (!set.UsesShared(reachedLocation.Document) && !set.Compiled.Contains(reachedLocation))
            {
                CompileLocation(reachedLocation, set, new SchemaCompiler(reachedLocation.Document, set.AssertFormat, set.SchemaRuleBypassOptions, other => GetCompiledSchema(other, set)));
            }
        }

        CheckForEndlessCycles(reached);
        set.LoadedInThisLoad.UnionWith(reached);

        CompiledSchema schema = GetCompiledSchema(location, set);
        SetUnevaluatedKeywordReachable(schema, reached, set);
        return schema;
    }

    /// <summary>
    /// Decides before evaluation whether evaluation from a schema can meet <c>unevaluatedItems</c> or <c>unevaluatedProperties</c>.
    /// When it cannot, evaluation keeps no record of evaluated locations. Section 11 of the Core standard.
    /// </summary>
    private static void SetUnevaluatedKeywordReachable(CompiledSchema schema, List<SchemaLocation> reached, CompiledSet set)
    {
        bool reachable = false;
        foreach (SchemaLocation reachedLocation in reached)
        {
            if (GetCompiledSchema(reachedLocation, set).HasUnevaluatedKeyword)
            {
                reachable = true;
                break;
            }
        }

        schema.UnevaluatedKeywordReachable = reachable;
        schema.UnevaluatedKeywordReachableIsKnown = true;
    }

    /// <summary>
    /// Finds every schema location evaluation can reach from a location. This says what "reached" means:
    /// the location itself, the subschemas each reached schema applies (<see cref="SchemaLocation.AppliedSubschemas"/>, from
    /// <see cref="DialectDescription"/>), the schemas the reference keywords of a reached schema name, and for a <c>$dynamicRef</c>
    /// that resolves through the dynamic scope, every schema with the same <c>$dynamicAnchor</c> in a resource reached, and for a
    /// <c>$recursiveRef</c> that resolves through the dynamic scope, the root of every resource reached that has <c>"$recursiveAnchor": true</c>.
    /// A schema under <c>$defs</c> is reached only through a reference. Also checks that the <c>$schema</c> of every resource reached
    /// names a schema, and that every reference reached is a URI-reference. <see cref="UnresolvableReferenceSearch"/> follows the same rules,
    /// without stopping at the first thing this refuses.
    /// </summary>
    private (List<SchemaLocation> Locations, List<SchemaDocument> Documents) Reach(SchemaLocation start)
    {
        HashSet<SchemaLocation> visited = [start];
        List<SchemaLocation> order = [start];
        Queue<SchemaLocation> pending = new([start]);
        List<SchemaDocument> documents = [];
        HashSet<SchemaDocument> documentsFound = [];
        HashSet<SchemaResource> resources = [];
        HashSet<string> dynamicAnchorNames = new(StringComparer.Ordinal);

        // The same resources and names in the order the walk first met them. The search through the dynamic scope reads these
        // lists, so the order in which it queues schemas does not rest on the order of a HashSet.
        List<SchemaResource> resourcesInOrder = [];
        List<string> dynamicAnchorNamesInOrder = [];
        bool recursiveAnchorResolution = false;

        void Visit(SchemaLocation location)
        {
            if (visited.Add(location))
            {
                order.Add(location);
                pending.Enqueue(location);
            }
        }

        while (true)
        {
            while (pending.TryDequeue(out SchemaLocation? location))
            {
                if (documentsFound.Add(location.Document))
                {
                    documents.Add(location.Document);

                    // A document met for the first time is refused for its first refused resource, reached or not, before the $schema
                    // of this schema is checked and before any reference in it is followed. So which of two errors is thrown does not
                    // depend on the order of the members.
                    if (!location.Document.IsBuiltIn && !documentsFreeOfRefusedResources.Contains(location.Document))
                    {
                        foreach (SchemaResource documentResource in location.Document.Resources)
                        {
                            ThrowIfRefused(documentResource);
                        }

                        documentsFreeOfRefusedResources.Add(location.Document);
                    }
                }

                for (SchemaResource? resource = location.Resource; resource is not null && resources.Add(resource); resource = resource.Parent)
                {
                    resourcesInOrder.Add(resource);
                    if (resource.MetaSchemaReference is SchemaReference metaSchemaReference)
                    {
                        RequireMetaSchemaResourceRoot(metaSchemaReference, RequireTarget(metaSchemaReference));
                    }
                }

                foreach (SchemaLocation subschema in location.AppliedSubschemas)
                {
                    Visit(subschema);
                }

                foreach (string keyword in location.Resource.Dialect.ReferenceKeywords)
                {
                    if (location.Document.ReferencesBySchema.TryGetValue((location.Pointer, keyword), out SchemaReference? reference))
                    {
                        Visit(RequireTarget(reference));
                        if (reference.DynamicAnchorName is string name && dynamicAnchorNames.Add(name))
                        {
                            dynamicAnchorNamesInOrder.Add(name);
                        }

                        recursiveAnchorResolution |= reference.ResolvesThroughRecursiveAnchor;
                    }
                }
            }

            int before = visited.Count;
            // Visit adds no resource and no name, so the lists do not change while they are read here.
            foreach (SchemaResource resource in resourcesInOrder)
            {
                foreach (string name in dynamicAnchorNamesInOrder)
                {
                    if (resource.DynamicAnchors.TryGetValue(name, out string? pointer))
                    {
                        Visit(resource.Document.Locations[pointer]);
                    }
                }

                // A $recursiveRef that resolves through the dynamic scope can apply the root of any resource with a schema that has
                // "$recursiveAnchor": true. Section 8.2.4.2 of the 2019-09 Core standard.
                if (recursiveAnchorResolution && resource.ContainsRecursiveAnchor)
                {
                    Visit(resource.Document.Locations[resource.RootPointer]);
                }
            }

            if (visited.Count == before)
            {
                return (order, documents);
            }
        }
    }

    /// <summary>The schema a reached reference names. Throws when it names none, or when its value is not a URI the keyword allows.</summary>
    private SchemaLocation RequireTarget(SchemaReference reference)
    {
        if (reference.SyntaxProblem is string problem)
        {
            Uri retrievalUri = reference.Resource.Document.RetrievalUri;
            string keywordPointer = JsonPointer.Append(reference.SchemaPointer, reference.KeywordName);
            throw new InvalidSchemaException(
                retrievalUri,
                $"The schema with the retrieval URI '{retrievalUri.OriginalString}' is not valid. The value at '{keywordPointer}' {problem}.",
                [],
                null);
        }

        if (ResolveReached(reference) is SchemaLocation target)
        {
            return target;
        }

        string message = $"The {reference.KeywordName} at '{reference.AbsoluteKeywordLocation}' names '{reference.AbsoluteUriText}', and no schema that was added has that URI.";
        if (reference.KeywordName == "$schema")
        {
            // DialectDescription.All has the newest dialect first.
            string builtInUris = string.Join(", ", DialectDescription.All.Select(dialect => $"'{dialect.MetaSchemaUri}'"));
            message += $" The meta-schemas the library has built in, newest dialect first, are {builtInUris}. "
                + "Any other meta-schema must be added with AddSchema, because the library never fetches a schema.";
        }

        throw new UnresolvableReferenceException(reference.AbsoluteUriText, reference.AbsoluteKeywordLocation, message);
    }

    /// <summary>
    /// The schema a reached reference names, or <see langword="null"/>. A reference whose target is found only now names a value
    /// that a JSON Pointer made into a schema. The schema that holds it may have been compiled while the target was not known,
    /// so it is compiled again, in both sets. Nothing evaluated it before, because no load had reached it.
    /// </summary>
    private SchemaLocation? ResolveReached(SchemaReference reference)
    {
        SchemaLocation? target = registry.ResolveReachedReference(reference, out bool newlyResolved);
        if (newlyResolved && reference.Resource.Document.Locations.TryGetValue(reference.SchemaPointer, out SchemaLocation? holder))
        {
            evaluationSet.Compiled.Remove(holder);
            metaSchemaSet.Compiled.Remove(holder);
        }

        return target;
    }

    /// <summary>
    /// The meta-schema of a resource: the one its own <c>$schema</c> names, or the one of the resource around it, or the meta-schema
    /// of <see cref="ValidatorOptions.DefaultDialect"/> for a document root. Section 9.3.2 of the Core standard.
    /// <see langword="null"/> when the <c>$schema</c> that applies names nothing or is not a URI. The reach check and the compiler
    /// refuse those when the resource is reached or its document is compiled.
    /// </summary>
    private SchemaLocation? FindMetaSchema(SchemaResource resource)
    {
        for (SchemaResource? current = resource; current is not null; current = current.Parent)
        {
            if (current.MetaSchemaReference is SchemaReference reference)
            {
                SchemaLocation? metaSchema = reference.SyntaxProblem is null ? ResolveReached(reference) : null;
                return metaSchema is null ? null : RequireMetaSchemaResourceRoot(reference, metaSchema);
            }
        }

        return resource.Document.Resources[0].DefaultMetaSchema;
    }

    /// <summary>
    /// Refuses a <c>$schema</c> whose value names a schema that is not the root of a schema resource, or a value that is not at a
    /// schema location. Section 8.1.1 of the Core standard: "The "$schema" keyword is both used as a JSON Schema dialect identifier and
    /// as the identifier of a resource which is itself a JSON Schema". The standard does not say what happens otherwise, so this
    /// library refuses it. The registry takes no dialect and no vocabularies from such a value.
    /// </summary>
    private static SchemaLocation RequireMetaSchemaResourceRoot(SchemaReference reference, SchemaLocation metaSchema)
    {
        if (metaSchema.Pointer == metaSchema.Resource.RootPointer)
        {
            return metaSchema;
        }

        Uri retrievalUri = reference.Resource.Document.RetrievalUri;
        throw new InvalidSchemaException(
            retrievalUri,
            $"The $schema at '{reference.AbsoluteKeywordLocation}' names '{reference.AbsoluteUriText}', which is not the root of a schema resource. "
            + "Section 8.1.1 of the JSON Schema Core standard says the value of '$schema' identifies a meta-schema, and this library takes a "
            + "meta-schema only from the root of a schema resource: a document root, or a schema with an identifier of its own.",
            [],
            null);
    }

    /// <summary>
    /// Checks every schema resource of a document against its own meta-schema, using this library itself, as section 8.1.1 of the
    /// Core standard requires and section 9.3.3 recommends for a document with embedded resources: "Each Schema Resource SHOULD be
    /// separately validated against its associated meta-schema." A resource is checked without looking into the resources embedded in it.
    /// Each of those is checked on its own, against the meta-schema its own <c>$schema</c> names or the one it has from the resource around it.
    /// Every resource of the document is checked, reached or not.
    /// </summary>
    private void CheckAgainstMetaSchemas(SchemaDocument document)
    {
        if (documentsChecked.Contains(document) || documentsCheckedInThisLoad.Contains(document) || !documentsBeingChecked.Add(document))
        {
            // A document being checked is reached again while its own meta-schema is loaded, when a meta-schema refers back to it.
            // It is compiled without waiting for its own check, which goes on as soon as that load returns. Nothing is published
            // until the whole load has passed, so a document whose check then fails is not taken as checked by any later call.
            return;
        }

        try
        {
            foreach (SchemaResource resource in document.Resources)
            {
                CheckAgainstMetaSchema(document, resource);
            }
        }
        finally
        {
            documentsBeingChecked.Remove(document);
        }

        documentsCheckedInThisLoad.Add(document);
    }

    private void CheckAgainstMetaSchema(SchemaDocument document, SchemaResource resource)
    {
        ThrowIfRefused(resource);

        SchemaLocation? metaSchema = FindMetaSchema(resource);
        if (metaSchema is null)
        {
            // A $schema that names no schema, in a resource evaluation does not reach: the reach check refuses it when evaluation can reach it.
            return;
        }

        // The refusal of a resource comes before anything behind its $schema is looked at. A refused
        // meta-schema is refused here, before loading it follows its references, so the outcome does not depend on the order of resources.
        ThrowIfRefused(metaSchema.Resource);

        CompiledSchema compiledMetaSchema = Load(metaSchema, metaSchemaSet);

        if (FindVocabularyProblem(metaSchema.Resource) is string vocabularyProblem)
        {
            throw new InvalidSchemaException(
                document.RetrievalUri,
                $"The schema at '{resource.RootPointer}' in the document with the retrieval URI '{document.RetrievalUri.OriginalString}' uses the "
                + $"meta-schema '{metaSchema.Resource.CanonicalUriText}', which breaks a rule of section 8.1.2 of the JSON Schema Core standard. {vocabularyProblem}",
                [],
                null);
        }

        EvaluationResult result = new EvaluationContext(compiledMetaSchema, EmbeddedResourcePlaces.For(resource)).EvaluateRoot(resource.Root);
        if (!result.Valid)
        {
            // The instance location of each error is the JSON Pointer from the document root.
            OutputUnit[] errors = result.Errors
                .Select(unit => new OutputUnit(unit.KeywordLocation, unit.AbsoluteKeywordLocation, resource.RootPointer + unit.InstanceLocation, unit.Error))
                .ToArray();

            // The message names the failure deepest in the schema, then the one with the deepest keyword location.
            // "/" inside a name is written "~1", so the count of "/" is the count of tokens. Errors follows the order of the members
            // of the schema, so between failures that are equally deep the ordinal order of the two locations decides, and the
            // message does not depend on the order of the members.
            OutputUnit mostSpecific = errors
                .OrderByDescending(unit => unit.InstanceLocation.Count(character => character == '/'))
                .ThenByDescending(unit => unit.KeywordLocation.Count(character => character == '/'))
                .ThenBy(unit => unit.InstanceLocation, StringComparer.Ordinal)
                .ThenBy(unit => unit.KeywordLocation, StringComparer.Ordinal)
                .First();
            throw new InvalidSchemaException(
                document.RetrievalUri,
                $"The schema at '{resource.RootPointer}' in the document with the retrieval URI '{document.RetrievalUri.OriginalString}' is not valid "
                + $"against its meta-schema '{metaSchema.Resource.CanonicalUriText}'. The errors list each failure, with the schema as the instance. "
                + $"The most specific failure, the one deepest in the schema, is at '{mostSpecific.InstanceLocation}': {mostSpecific.Error}",
                errors,
                null);
        }
    }

    /// <summary>The problem with the <c>$vocabulary</c> of a meta-schema resource, or <see langword="null"/> when it has none.</summary>
    private string? FindVocabularyProblem(SchemaResource metaSchema)
    {
        if (metaSchemaSet.UsesShared(metaSchema.Document))
        {
            return GetSharedMetaSchemas(metaSchema.Document).VocabularyProblems[metaSchema];
        }

        if (!vocabularyProblems.TryGetValue(metaSchema, out string? vocabularyProblem))
        {
            vocabularyProblem = VocabularyUris.CheckVocabularies(metaSchema, schemaRuleBypassOptions);
            vocabularyProblems.Add(metaSchema, vocabularyProblem);
        }

        return vocabularyProblem;
    }

    /// <summary>The compiled built-in meta-schemas of the dialect of a shared built-in meta-schema.</summary>
    private static SharedCompiledMetaSchemas GetSharedMetaSchemas(SchemaDocument document)
    {
        return SharedMetaSchemasByDialect.GetOrAdd(document.Resources[0].Dialect, CompileSharedMetaSchemas);
    }

    /// <summary>
    /// Compiles every shared built-in meta-schema of a dialect, and sets everything a load would otherwise set on the compiled
    /// schemas later, so that no loader has a reason to write to them.
    /// </summary>
    private static SharedCompiledMetaSchemas CompileSharedMetaSchemas(DialectDescription dialect)
    {
        CompiledSet set = new(assertFormat: null, SchemaRuleBypassOptions.None, usesSharedMetaSchemas: false);
        Dictionary<SchemaResource, string?> vocabularyProblems = [];
        foreach (SchemaDocument document in SchemaRegistry.SharedMetaSchemaDocuments.Where(document => ReferenceEquals(document.Resources[0].Dialect, dialect)))
        {
            CompileDocument(document, set);
            foreach (SchemaResource resource in document.Resources)
            {
                vocabularyProblems.Add(resource, VocabularyUris.CheckVocabularies(resource, SchemaRuleBypassOptions.None));
            }
        }

        foreach ((SchemaLocation location, CompiledSchema schema) in set.Schemas)
        {
            if (!set.Compiled.Contains(location) || schema.HasUnevaluatedKeyword)
            {
                throw new InvalidOperationException(
                    $"The built-in meta-schemas of {dialect.Name} name a schema of another dialect, or use an unevaluated keyword, at "
                    + $"'{location.Resource.CanonicalUriText}#{location.Pointer}'. This is a fault in the library.");
            }

            // No schema in the set has an unevaluated keyword, so none can reach one.
            schema.UnevaluatedKeywordReachable = false;
            schema.UnevaluatedKeywordReachableIsKnown = true;
        }

        return new SharedCompiledMetaSchemas(set.Schemas, vocabularyProblems);
    }

    /// <summary>
    /// Refuses a resource whose vocabularies cannot be known: a member of a loop of custom meta-schemas across two dialects, or a
    /// resource whose meta-schema is found only inside a resource whose own vocabularies depend on it.
    /// Also refuses a resource whose <c>$schema</c> URI is not normalized. When both hold, the first is reported, because no member of
    /// <see cref="SchemaRuleBypassOptions"/> lets such a resource through.
    /// </summary>
    private static void ThrowIfRefused(SchemaResource resource)
    {
        if ((resource.VocabulariesProblem ?? resource.MetaSchemaUriProblem) is string problem)
        {
            SchemaDocument document = resource.Document;
            throw new InvalidSchemaException(
                document.RetrievalUri,
                $"The schema resource at '{resource.RootPointer}' in the document with the retrieval URI '{document.RetrievalUri.OriginalString}' "
                + $"cannot be processed. {problem}",
                [],
                null);
        }
    }

    /// <summary>
    /// Compiles every schema location the standard defines in a document that is not compiled yet. A location counts as compiled
    /// only when all its keywords are read.
    /// </summary>
    private static void CompileDocument(SchemaDocument document, CompiledSet set)
    {
        if (set.UsesShared(document) || set.FullyCompiledDocuments.Contains(document))
        {
            return;
        }

        SchemaCompiler compiler = new(document, set.AssertFormat, set.SchemaRuleBypassOptions, location => GetCompiledSchema(location, set));
        foreach (SchemaLocation location in document.LocationsInOrder)
        {
            CompileLocation(location, set, compiler);
        }

        // Recorded only when every location compiled. A compile that throws part of the way leaves the document out. A location
        // ResolveReached takes out of Compiled later is a reached one, and the loop over the reached locations in Load compiles it again.
        set.FullyCompiledDocuments.Add(document);
    }

    private static void CompileLocation(SchemaLocation location, CompiledSet set, SchemaCompiler compiler)
    {
        if (set.Compiled.Contains(location))
        {
            return;
        }

        compiler.Compile(location, GetCompiledSchema(location, set));
        set.Compiled.Add(location);
    }

    private static CompiledSchema GetCompiledSchema(SchemaLocation location, CompiledSet set)
    {
        if (set.UsesShared(location.Document))
        {
            return GetSharedMetaSchemas(location.Document).Schemas[location];
        }

        if (set.Schemas.TryGetValue(location, out CompiledSchema? schema))
        {
            return schema;
        }

        // Making the resource makes the schemas of its $dynamicAnchor keywords and, with $recursiveAnchor, its root. Either can be this one.
        CompiledResource resource = GetCompiledResource(location.Resource, set);
        if (set.Schemas.TryGetValue(location, out schema))
        {
            return schema;
        }

        bool? booleanValue = location.Element.ValueKind switch
        {
            System.Text.Json.JsonValueKind.True => true,
            System.Text.Json.JsonValueKind.False => false,
            _ => null,
        };
        schema = new CompiledSchema(booleanValue, resource, location.Pointer, location.HasRecursiveAnchor);
        set.Schemas.Add(location, schema);
        return schema;
    }

    private static CompiledResource GetCompiledResource(SchemaResource resource, CompiledSet set)
    {
        if (set.Resources.TryGetValue(resource, out CompiledResource? compiled))
        {
            return compiled;
        }

        compiled = new CompiledResource(resource);
        set.Resources.Add(resource, compiled);
        foreach ((string name, string pointer) in resource.DynamicAnchors)
        {
            compiled.DynamicAnchors.Add(name, GetCompiledSchema(resource.Document.Locations[pointer], set));
        }

        if (resource.ContainsRecursiveAnchor)
        {
            compiled.RecursiveAnchorRoot = GetCompiledSchema(resource.Document.Locations[resource.RootPointer], set);
        }

        return compiled;
    }

    /// <summary>
    /// Refuses a cycle of <c>$ref</c> and of the keywords that always apply their subschemas to the same place in the instance:
    /// <c>allOf</c>, <c>anyOf</c>, <c>oneOf</c>, <c>not</c> and <c>if</c>. Evaluation applies every subschema of those, so once it enters
    /// such a cycle it never leaves it. Section 9.4.1 of the Core standard. A cycle through <c>$dynamicRef</c>, <c>$recursiveRef</c>, <c>then</c>, <c>else</c>,
    /// <c>dependentSchemas</c> or a keyword that moves down into the instance is not certain to loop, and is not refused here.
    /// </summary>
    private void CheckForEndlessCycles(List<SchemaLocation> reached)
    {
        HashSet<SchemaLocation> onPath = [];
        List<SchemaLocation> path = [];

        void Search(SchemaLocation location)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();

            if (locationsFreeOfCycles.Contains(location))
            {
                return;
            }

            if (!onPath.Add(location))
            {
                throw EndlessCycle(path[path.IndexOf(location)..]);
            }

            path.Add(location);
            foreach (SchemaLocation subschema in location.AlwaysInPlaceSubschemas)
            {
                Search(subschema);
            }

            if (location.Document.ReferencesBySchema.TryGetValue((location.Pointer, "$ref"), out SchemaReference? reference) && reference.Target is not null)
            {
                Search(reference.Target);
            }

            path.RemoveAt(path.Count - 1);
            onPath.Remove(location);
            locationsFreeOfCycles.Add(location);
        }

        foreach (SchemaLocation location in reached)
        {
            Search(location);
        }
    }

    private static InvalidSchemaException EndlessCycle(List<SchemaLocation> cycle)
    {
        // The document of a $ref whose target is the next schema in the cycle. A cycle has one, because subschemas alone only go down.
        SchemaLocation holder = cycle.Where((location, index) =>
            location.Document.ReferencesBySchema.TryGetValue((location.Pointer, "$ref"), out SchemaReference? reference)
            && reference.Target == cycle[(index + 1) % cycle.Count]).First();
        StringBuilder names = new();
        foreach (SchemaLocation location in cycle.Append(cycle[0]))
        {
            if (names.Length > 0)
            {
                names.Append(" -> ");
            }

            names.Append(location.Resource.CanonicalUriText).Append('#').Append(JsonPointer.ToUriFragment(location.Pointer[location.Resource.RootPointer.Length..]));
        }

        return new InvalidSchemaException(
            holder.Document.RetrievalUri,
            $"These schemas apply each other at the same place in the instance through '$ref' and keywords that always apply their subschemas, "
            + $"so evaluation would never end: {names}. Section 9.4.1 of the JSON Schema Core standard forbids that.",
            [],
            null);
    }

    /// <summary>The compiled built-in meta-schemas of one dialect, which every validator of the process shares. Nobody changes them.</summary>
    /// <param name="Schemas">The compiled schema of every schema location in them.</param>
    /// <param name="VocabularyProblems">For each of their resources, the problem with its <c>$vocabulary</c>, or <see langword="null"/> when it has none.</param>
    private sealed record SharedCompiledMetaSchemas(
        IReadOnlyDictionary<SchemaLocation, CompiledSchema> Schemas,
        IReadOnlyDictionary<SchemaResource, string?> VocabularyProblems);

    /// <summary>
    /// The compiled schemas of one loader for one value of AssertFormat. The compiled schemas of the built-in meta-schemas are not in
    /// it when it uses the shared ones.
    /// </summary>
    private sealed class CompiledSet
    {
        private readonly bool usesSharedMetaSchemas;

        public CompiledSet(bool? assertFormat, SchemaRuleBypassOptions schemaRuleBypassOptions, bool usesSharedMetaSchemas)
        {
            AssertFormat = assertFormat;
            SchemaRuleBypassOptions = schemaRuleBypassOptions;
            this.usesSharedMetaSchemas = usesSharedMetaSchemas;
        }

        public bool? AssertFormat { get; }

        /// <summary>The checks that are switched off when a document is compiled into this set.</summary>
        public SchemaRuleBypassOptions SchemaRuleBypassOptions { get; }

        /// <summary>Whether the compiled schemas of a document are the shared ones, and not in this set.</summary>
        public bool UsesShared(SchemaDocument document)
        {
            return usesSharedMetaSchemas && document.IsBuiltIn;
        }

        /// <summary>The compiled schema of each location, made before its keywords are read.</summary>
        public Dictionary<SchemaLocation, CompiledSchema> Schemas { get; } = [];

        public Dictionary<SchemaResource, CompiledResource> Resources { get; } = [];

        /// <summary>The locations whose keywords are all read.</summary>
        public HashSet<SchemaLocation> Compiled { get; } = [];

        /// <summary>
        /// The documents every location of whose <see cref="SchemaDocument.LocationsInOrder"/> was compiled in this set at least once,
        /// so that compiling the document again need not go through its locations. A location that <see cref="ResolveReached"/> takes out
        /// of <see cref="Compiled"/> later stays out of it until a load reaches it, and the loop over the reached locations in
        /// <see cref="Load(SchemaLocation, CompiledSet)"/> then compiles it again. Evaluation uses only reached locations. The registry
        /// adds no location to that list after it is built.
        /// </summary>
        public HashSet<SchemaDocument> FullyCompiledDocuments { get; } = [];

        /// <summary>Published: the locations from which every reachable schema is checked and compiled, by a load that passed.</summary>
        public HashSet<SchemaLocation> Loaded { get; } = [];

        /// <summary>Provisional: the locations loaded by the load in progress. Published when it passes, dropped when it throws.</summary>
        public HashSet<SchemaLocation> LoadedInThisLoad { get; } = [];
    }
}
