using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// Finds every reference that a load would refuse because it names no schema, for <see cref="Validator.GetUnresolvableReferences"/>.
/// It follows references by the rules of the walk in <see cref="SchemaLoader"/>, which <see cref="Validator.Evaluate(Uri, JsonElement)"/>
/// runs from one schema and which throws at the first thing it refuses. This search goes on past that, from many schemas, and
/// compiles nothing and checks nothing against a meta-schema.
/// <para>
/// The start schemas are the roots of every schema resource in the added documents: each document root and each schema with a URI
/// of its own. A custom meta-schema is one of them, so what the check against a meta-schema reaches is covered. The search finds what
/// the walks from each start alone find, taken together. What a <c>$dynamicRef</c> or a <c>$recursiveRef</c> leads to through the
/// dynamic scope depends on everything the same walk reaches, so there the walks cannot be made as one.
/// </para>
/// One search serves one call, on a registry that nothing else uses.
/// </summary>
internal sealed class UnresolvableReferenceSearch
{
    private readonly SchemaRegistry registry;
    private readonly HashSet<SchemaReference> unresolvable = [];

    // What each schema, resource and document leads to. It does not depend on where a walk starts, so each is read once.
    private readonly Dictionary<SchemaLocation, ReachedSchema> schemasByLocation = [];
    private readonly Dictionary<SchemaResource, bool> resourcesRead = [];
    private readonly Dictionary<SchemaDocument, bool> documentsRefused = [];

    // The schemas of schemasByLocation, in the order they were met.
    private readonly List<ReachedSchema> schemas = [];

    private UnresolvableReferenceSearch(SchemaRegistry registry)
    {
        this.registry = registry;
    }

    /// <summary>Searches the added documents of a registry.</summary>
    /// <returns>Each reference once, in no fixed order.</returns>
    /// <exception cref="SharedMetaSchemaChangeException">The search needs a registry with its own index of the built-in meta-schemas.</exception>
    public static IReadOnlyCollection<SchemaReference> Find(SchemaRegistry registry)
    {
        UnresolvableReferenceSearch search = new(registry);
        search.Run();
        return search.unresolvable;
    }

    private void Run()
    {
        List<ReachedSchema> starts = registry.Documents
            .Where(document => !document.IsBuiltIn)
            .SelectMany(document => document.Resources)
            .Select(resource => GetSchema(resource.Document.Locations[resource.RootPointer]))
            .ToList();

        // One walk from every start together, without the dynamic scope. Following a schema adds the schemas it leads to at the end of
        // the list. Each schema met here is reached from at least one start alone.
        for (int index = 0; index < schemas.Count; index++)
        {
            Follow(schemas[index]);
        }

        // A walk alone reaches more only when a dynamic scope leads to a schema that is not met yet.
        if (!CanDynamicScopeReachMore())
        {
            return;
        }

        HashSet<ReachedSchema> covered = [];
        foreach (ReachedSchema start in FindStartsToWalkAlone(starts))
        {
            if (!covered.Contains(start))
            {
                WalkAlone(start, covered);
            }
        }
    }

    /// <summary>
    /// Whether there is a schema not met yet that a dynamic scope could lead to if every start had one dynamic scope together. No
    /// start alone has more in its dynamic scope than that. The schemas are only looked up here, and no reference in them is followed.
    /// </summary>
    private bool CanDynamicScopeReachMore()
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        bool recursive = false;
        foreach (ReachedSchema schema in schemas)
        {
            if (schema.DynamicAnchorName is string name)
            {
                names.Add(name);
            }

            recursive |= schema.ResolvesThroughRecursiveAnchor;
        }

        if (names.Count == 0 && !recursive)
        {
            return false;
        }

        foreach (SchemaResource resource in resourcesRead.Keys)
        {
            Dictionary<string, SchemaLocation> locations = resource.Document.Locations;
            if (recursive && resource.ContainsRecursiveAnchor && !schemasByLocation.ContainsKey(locations[resource.RootPointer]))
            {
                return true;
            }

            foreach ((string name, string pointer) in resource.DynamicAnchors)
            {
                if (names.Contains(name) && !schemasByLocation.ContainsKey(locations[pointer]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The starts from which a walk alone can find more than the walk from every start together: those that reach a reference that
    /// resolves through the dynamic scope. A walk from one start finds everything that a walk from a start it reaches finds, so the
    /// order is one in which a start comes before the starts it reaches by references that do not use the dynamic scope, or is left
    /// out when one that reaches it that way is there. A start that another reaches only through the dynamic scope is not seen as
    /// reached, so it is walked too. The list is the same, and the work can then grow with the square of the number of such starts.
    /// </summary>
    private List<ReachedSchema> FindStartsToWalkAlone(List<ReachedSchema> starts)
    {
        Dictionary<ReachedSchema, List<ReachedSchema>> schemasThatLeadTo = [];
        foreach (ReachedSchema schema in schemas)
        {
            foreach (ReachedSchema next in schema.Next)
            {
                if (!schemasThatLeadTo.TryGetValue(next, out List<ReachedSchema>? list))
                {
                    list = [];
                    schemasThatLeadTo.Add(next, list);
                }

                list.Add(schema);
            }
        }

        // From the references that resolve through the dynamic scope, back to every schema that reaches one.
        List<ReachedSchema> pending = schemas.Where(schema => schema.UsesDynamicScope).ToList();
        HashSet<ReachedSchema> reachingDynamicScope = [.. pending];
        for (int index = 0; index < pending.Count; index++)
        {
            foreach (ReachedSchema previous in schemasThatLeadTo.GetValueOrDefault(pending[index]) ?? [])
            {
                if (reachingDynamicScope.Add(previous))
                {
                    pending.Add(previous);
                }
            }
        }

        // A start is taken when no start taken before it reaches it. One taken later can still reach it, so the last one taken goes first.
        List<ReachedSchema> taken = [];
        HashSet<ReachedSchema> passed = [];
        foreach (ReachedSchema start in starts)
        {
            if (!reachingDynamicScope.Contains(start) || !passed.Add(start))
            {
                continue;
            }

            taken.Add(start);
            List<ReachedSchema> reached = [start];
            for (int index = 0; index < reached.Count; index++)
            {
                foreach (ReachedSchema next in reached[index].Next)
                {
                    if (reachingDynamicScope.Contains(next) && passed.Add(next))
                    {
                        reached.Add(next);
                    }
                }
            }
        }

        taken.Reverse();
        return taken;
    }

    /// <summary>
    /// The walk from one start with its dynamic scope: for each <c>$dynamicRef</c> that resolves through it, every schema with the
    /// same <c>$dynamicAnchor</c> in a resource the walk reaches, and for a <c>$recursiveRef</c> that does, the root of every resource
    /// reached that has <c>"$recursiveAnchor": true</c>. Section 8.2.3.2 of the 2020-12 Core standard and section 8.2.4.2 of the 2019-09 one.
    /// </summary>
    /// <param name="start">The schema to start from.</param>
    /// <param name="covered">Every schema the walk reaches is added to it.</param>
    private void WalkAlone(ReachedSchema start, HashSet<ReachedSchema> covered)
    {
        List<ReachedSchema> reached = [];
        HashSet<ReachedSchema> visited = [];
        HashSet<SchemaResource> resources = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        bool recursive = false;

        // The schemas in the resources reached that a dynamic scope leads to once a reference asks for them, by the name of their
        // $dynamicAnchor. So each name of each resource is looked at once in a walk.
        Dictionary<string, List<SchemaLocation>> waitingByName = new(StringComparer.Ordinal);
        List<SchemaLocation> waitingRoots = [];

        void Visit(ReachedSchema schema)
        {
            if (visited.Add(schema))
            {
                covered.Add(schema);
                reached.Add(schema);
            }
        }

        void VisitAll(List<SchemaLocation> locations)
        {
            foreach (SchemaLocation location in locations)
            {
                Visit(GetSchema(location));
            }

            locations.Clear();
        }

        Visit(start);
        for (int index = 0; index < reached.Count; index++)
        {
            ReachedSchema schema = reached[index];
            Follow(schema);
            foreach (ReachedSchema next in schema.Next)
            {
                Visit(next);
            }

            if (IsRefused(schema.Location.Document))
            {
                continue;
            }

            for (SchemaResource? resource = schema.Location.Resource; resource is not null && resources.Add(resource); resource = resource.Parent)
            {
                foreach ((string name, string pointer) in resource.DynamicAnchors)
                {
                    if (!waitingByName.TryGetValue(name, out List<SchemaLocation>? waiting))
                    {
                        waiting = [];
                        waitingByName.Add(name, waiting);
                    }

                    waiting.Add(resource.Document.Locations[pointer]);
                    if (names.Contains(name))
                    {
                        VisitAll(waiting);
                    }
                }

                if (resource.ContainsRecursiveAnchor)
                {
                    waitingRoots.Add(resource.Document.Locations[resource.RootPointer]);
                }
            }

            if (schema.DynamicAnchorName is string askedName && names.Add(askedName) && waitingByName.TryGetValue(askedName, out List<SchemaLocation>? named))
            {
                VisitAll(named);
            }

            recursive |= schema.ResolvesThroughRecursiveAnchor;
            if (recursive)
            {
                VisitAll(waitingRoots);
            }
        }
    }

    /// <summary>
    /// Finds the schemas a schema leads to without the dynamic scope: the subschemas it applies and the schemas its reference keywords
    /// name. A reference that names none is unresolvable. A load follows no reference in a document it refuses, or in a resource when the
    /// <c>$schema</c> of that resource or of one around it does not name a meta-schema, so a schema there leads nowhere.
    /// </summary>
    private void Follow(ReachedSchema schema)
    {
        SchemaLocation location = schema.Location;
        if (schema.IsFollowed)
        {
            return;
        }

        schema.IsFollowed = true;
        if (IsRefused(location.Document) || !HasMetaSchema(location.Resource))
        {
            return;
        }

        foreach (SchemaLocation subschema in location.AppliedSubschemas)
        {
            schema.Next.Add(GetSchema(subschema));
        }

        foreach (string keyword in location.Resource.Dialect.ReferenceKeywords)
        {
            if (location.Document.ReferencesBySchema.TryGetValue((location.Pointer, keyword), out SchemaReference? reference)
                && FindTarget(reference) is SchemaLocation target)
            {
                schema.Next.Add(GetSchema(target));

                // A dialect has at most one keyword of each of these two kinds.
                schema.DynamicAnchorName ??= reference.DynamicAnchorName;
                schema.ResolvesThroughRecursiveAnchor |= reference.ResolvesThroughRecursiveAnchor;
            }
        }
    }

    /// <summary>Whether a load refuses a document because of one of its resources, before it follows a reference in it.</summary>
    private bool IsRefused(SchemaDocument document)
    {
        if (!documentsRefused.TryGetValue(document, out bool refused))
        {
            refused = document.Resources.Any(resource => (resource.VocabulariesProblem ?? resource.MetaSchemaUriProblem) is not null);
            documentsRefused.Add(document, refused);
        }

        return refused;
    }

    /// <summary>
    /// Whether the <c>$schema</c> of a resource, and that of each resource around it, names the root of a schema resource. One that is
    /// not there counts as one that does. A <c>$schema</c> that names no schema is unresolvable.
    /// </summary>
    private bool HasMetaSchema(SchemaResource resource)
    {
        if (resourcesRead.TryGetValue(resource, out bool hasMetaSchema))
        {
            return hasMetaSchema;
        }

        // The innermost first, as a load does.
        List<(SchemaResource Resource, bool HasMetaSchema)> read = [];
        bool aroundHasMetaSchema = true;
        for (SchemaResource? current = resource; current is not null; current = current.Parent)
        {
            if (resourcesRead.TryGetValue(current, out bool known))
            {
                aroundHasMetaSchema = known;
                break;
            }

            read.Add((current, current.MetaSchemaReference is not SchemaReference reference
                || (FindTarget(reference) is SchemaLocation metaSchema && metaSchema.Pointer == metaSchema.Resource.RootPointer)));
        }

        for (int index = read.Count - 1; index >= 0; index--)
        {
            aroundHasMetaSchema &= read[index].HasMetaSchema;
            resourcesRead.Add(read[index].Resource, aroundHasMetaSchema);
        }

        return aroundHasMetaSchema;
    }

    /// <summary>
    /// The schema a reached reference names, or <see langword="null"/>. A reference that names none is unresolvable. One whose value is
    /// not a URI the keyword allows is not, because no schema can be added for it.
    /// </summary>
    private SchemaLocation? FindTarget(SchemaReference reference)
    {
        if (reference.SyntaxProblem is not null)
        {
            return null;
        }

        SchemaLocation? target = registry.ResolveReachedReference(reference, out _);
        if (target is null)
        {
            unresolvable.Add(reference);
        }

        return target;
    }

    private ReachedSchema GetSchema(SchemaLocation location)
    {
        if (!schemasByLocation.TryGetValue(location, out ReachedSchema? schema))
        {
            schema = new ReachedSchema(location);
            schemasByLocation.Add(location, schema);
            schemas.Add(schema);
        }

        return schema;
    }

    /// <summary>A schema that a walk met, with what it leads to once it is followed.</summary>
    private sealed class ReachedSchema(SchemaLocation location)
    {
        public SchemaLocation Location { get; } = location;

        public bool IsFollowed { get; set; }

        /// <summary>The schemas it leads to without the dynamic scope.</summary>
        public List<ReachedSchema> Next { get; } = [];

        /// <summary>The <see cref="SchemaReference.DynamicAnchorName"/> of its <c>$dynamicRef</c>.</summary>
        public string? DynamicAnchorName { get; set; }

        /// <summary>The <see cref="SchemaReference.ResolvesThroughRecursiveAnchor"/> of its <c>$recursiveRef</c>.</summary>
        public bool ResolvesThroughRecursiveAnchor { get; set; }

        public bool UsesDynamicScope => DynamicAnchorName is not null || ResolvesThroughRecursiveAnchor;
    }
}
