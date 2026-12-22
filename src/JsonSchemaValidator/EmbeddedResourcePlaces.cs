namespace JsonSchemaValidator;

/// <summary>
/// The places, inside one schema resource, where the resources embedded in it start, as a tree of instance places.
/// Used when the resource is the instance of its meta-schema: section 9.3.3 of the Core standard says each schema resource
/// should be checked on its own, so the check of a resource does not look into the resources embedded in it.
/// </summary>
internal sealed class EmbeddedResourcePlaces
{
    private readonly Dictionary<string, EmbeddedResourcePlaces> children = new(StringComparer.Ordinal);

    private EmbeddedResourcePlaces()
    {
    }

    /// <summary>True when an embedded resource starts at this place.</summary>
    public bool IsEmbeddedResource { get; private set; }

    /// <summary>
    /// The places of the resources embedded directly in a resource: those whose <see cref="SchemaResource.Parent"/> is it.
    /// A resource embedded deeper is inside one of those. <see langword="null"/> when nothing is embedded.
    /// </summary>
    public static EmbeddedResourcePlaces? For(SchemaResource resource)
    {
        EmbeddedResourcePlaces? root = null;
        foreach (SchemaResource embedded in resource.EmbeddedResources)
        {
            if (!JsonPointer.TryParse(embedded.RootPointer[resource.RootPointer.Length..], out List<string> tokens))
            {
                throw new InvalidOperationException($"The pointer '{embedded.RootPointer}' of an embedded resource is not a JSON Pointer. This is a fault in the library.");
            }

            root ??= new EmbeddedResourcePlaces();
            EmbeddedResourcePlaces place = root;
            foreach (string token in tokens)
            {
                if (!place.children.TryGetValue(token, out EmbeddedResourcePlaces? child))
                {
                    child = new EmbeddedResourcePlaces();
                    place.children.Add(token, child);
                }

                place = child;
            }

            place.IsEmbeddedResource = true;
        }

        return root;
    }

    /// <summary>The place one step down, by a property name or an array index as text, or <see langword="null"/> when no resource is below it.</summary>
    public EmbeddedResourcePlaces? Find(string token)
    {
        return children.GetValueOrDefault(token);
    }
}
