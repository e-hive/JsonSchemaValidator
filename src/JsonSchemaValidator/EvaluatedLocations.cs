namespace JsonSchemaValidator;

/// <summary>
/// The properties and items of the instance at one place that one schema object, with its in-place applicators,
/// evaluated successfully. It stands for the annotations of section 10.3.1 and 10.3.2 of the Core standard that
/// <c>unevaluatedItems</c> and <c>unevaluatedProperties</c> read, as section 11 describes.
/// Section 11 counts only successful evaluations, so a keyword adds a property or an item only when its subschema passed there.
/// </summary>
internal sealed class EvaluatedLocations
{
    private HashSet<string>? propertyNames;
    private HashSet<int>? itemIndexes;

    public void AddProperty(string name)
    {
        (propertyNames ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
    }

    public void AddItem(int index)
    {
        (itemIndexes ??= []).Add(index);
    }

    public bool HasProperty(string name)
    {
        return propertyNames is not null && propertyNames.Contains(name);
    }

    public bool HasItem(int index)
    {
        return itemIndexes is not null && itemIndexes.Contains(index);
    }

    /// <summary>Adds everything another record holds. Section 7.7.1.3 of the Core standard: an applicator gathers the annotations of its subschemas.</summary>
    public void AddFrom(EvaluatedLocations other)
    {
        if (other.propertyNames is not null)
        {
            if (propertyNames is null)
            {
                propertyNames = new HashSet<string>(other.propertyNames, StringComparer.Ordinal);
            }
            else
            {
                propertyNames.UnionWith(other.propertyNames);
            }
        }

        if (other.itemIndexes is not null)
        {
            if (itemIndexes is null)
            {
                itemIndexes = new HashSet<int>(other.itemIndexes);
            }
            else
            {
                itemIndexes.UnionWith(other.itemIndexes);
            }
        }
    }
}
