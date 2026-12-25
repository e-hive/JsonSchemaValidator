namespace JsonSchemaValidator;

/// <summary>
/// Finds the exceptions a load throws for broken schemas, for <see cref="Validator.GetInvalidSchemas"/>. It checks nothing itself: it
/// loads each start schema with one <see cref="SchemaLoader"/> and keeps what the loader throws.
/// <para>
/// The start schemas are the roots of every schema resource in the added documents: each document root and each schema with a URI
/// of its own. A load stops at the first problem it meets, so each start gives at most one exception.
/// </para>
/// One search serves one call, on a registry that nothing else uses.
/// </summary>
internal static class InvalidSchemaSearch
{
    /// <summary>Loads the start schemas of a registry.</summary>
    /// <returns>
    /// What the loads threw, in no order that means anything: the first exception for each pair of retrieval URI and message. Many
    /// loads can throw for the same problem, and each exception holds its own list of errors, so the later ones are not kept.
    /// </returns>
    /// <exception cref="SharedMetaSchemaChangeException">The search needs a registry with its own index of the built-in meta-schemas.</exception>
    public static List<InvalidSchemaException> Find(SchemaRegistry registry, bool? assertFormat, SchemaRuleBypassOptions schemaRuleBypassOptions)
    {
        SchemaLoader loader = new(registry, assertFormat, schemaRuleBypassOptions);
        Dictionary<(string RetrievalUri, string Message), InvalidSchemaException> exceptions = [];
        HashSet<SchemaLocation> passed = [];
        foreach (SchemaLocation start in FindStarts(registry))
        {
            if (passed.Contains(start))
            {
                continue;
            }

            try
            {
                loader.Load(start.Resource.CanonicalUri);
            }
            catch (InvalidSchemaException exception)
            {
                exceptions.TryAdd((exception.RetrievalUri.AbsoluteUri, exception.Message), exception);
                continue;
            }
            catch (UnresolvableReferenceException)
            {
                // A schema is missing, and none that is there was found broken. Validator.GetUnresolvableReferences lists the reference.
                continue;
            }

            AddReached(start, passed);
        }

        return [.. exceptions.Values];
    }

    /// <summary>
    /// The start schemas, with one that leads to another before it, except in a loop of references. Then one load that passes covers
    /// as many of the later ones as it can. The order rests on the URIs of the documents and on what they hold.
    /// </summary>
    private static List<SchemaLocation> FindStarts(SchemaRegistry registry)
    {
        List<SchemaLocation> starts = registry.Documents
            .Where(document => !document.IsBuiltIn)
            .SelectMany(document => document.Resources)
            .Select(resource => resource.Document.Locations[resource.RootPointer])
            .ToList();

        // A depth-first walk from the last start to the first. A schema is finished when everything it leads to is, and the order in
        // which they are finished, turned round, is the one asked for.
        List<SchemaLocation> finished = [];
        HashSet<SchemaLocation> visited = [];
        Stack<(SchemaLocation Location, bool IsFinished)> pending = new(starts.Select(start => (start, false)));
        while (pending.TryPop(out (SchemaLocation Location, bool IsFinished) next))
        {
            if (next.IsFinished)
            {
                finished.Add(next.Location);
            }
            else if (visited.Add(next.Location))
            {
                pending.Push((next.Location, true));
                foreach (SchemaLocation location in FindNext(next.Location))
                {
                    pending.Push((location, false));
                }
            }
        }

        finished.Reverse();
        HashSet<SchemaLocation> startSet = [.. starts];
        return finished.Where(startSet.Contains).ToList();
    }

    /// <summary>
    /// Adds every schema that a start leads to, after its load passed. A load of one of them reaches nothing that the load of the
    /// start did not reach and check, so it passes too. What is reached only through the dynamic scope is left out, and is loaded.
    /// </summary>
    private static void AddReached(SchemaLocation start, HashSet<SchemaLocation> passed)
    {
        Stack<SchemaLocation> pending = new([start]);
        while (pending.TryPop(out SchemaLocation? location))
        {
            if (passed.Add(location))
            {
                foreach (SchemaLocation next in FindNext(location))
                {
                    pending.Push(next);
                }
            }
        }
    }

    /// <summary>
    /// The schemas in added documents that a schema leads to without the dynamic scope, as a load follows them: the subschemas it
    /// applies, and the schemas its reference keywords are known to name.
    /// </summary>
    private static IEnumerable<SchemaLocation> FindNext(SchemaLocation location)
    {
        foreach (SchemaLocation subschema in location.AppliedSubschemas)
        {
            yield return subschema;
        }

        foreach (string keyword in location.Resource.Dialect.ReferenceKeywords)
        {
            // Nothing in a built-in meta-schema leads to an added document.
            if (location.Document.ReferencesBySchema.TryGetValue((location.Pointer, keyword), out SchemaReference? reference)
                && reference.Target is { Document.IsBuiltIn: false } target)
            {
                yield return target;
            }
        }
    }
}
