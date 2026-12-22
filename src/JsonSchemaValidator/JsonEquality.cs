using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// Equality of two JSON values, as the standard defines it for <c>enum</c>, <c>const</c> and <c>uniqueItems</c>.
/// Numbers are equal when their mathematical values are equal, so 1 and 1.0 are equal.
/// Objects are equal when they have the same names with equal values, in any order. When a name appears twice in one object,
/// the last one wins, as System.Text.Json lookup does and as the rest of the library reads it.
/// Arrays are equal when they have equal items in the same order.
/// </summary>
internal sealed class JsonEquality : IEqualityComparer<JsonElement>
{
    public static readonly JsonEquality Instance = new();

    private JsonEquality()
    {
    }

    /// <exception cref="InsufficientExecutionStackException">The values are nested too deep for the stack.</exception>
    public bool Equals(JsonElement left, JsonElement right)
    {
        // Both methods go down into nested arrays and objects. Without this check a deep value ends the process.
        RuntimeHelpers.EnsureSufficientExecutionStack();

        JsonValueKind kind = left.ValueKind;
        if (kind != right.ValueKind)
        {
            return false;
        }

        switch (kind)
        {
            case JsonValueKind.Number:
                return JsonNumber.From(left).Equals(JsonNumber.From(right));

            case JsonValueKind.String:
                return string.Equals(JsonText.GetString(left), JsonText.GetString(right), StringComparison.Ordinal);

            case JsonValueKind.Array:
                if (left.GetArrayLength() != right.GetArrayLength())
                {
                    return false;
                }

                JsonElement.ArrayEnumerator rightItems = right.EnumerateArray();
                foreach (JsonElement leftItem in left.EnumerateArray())
                {
                    rightItems.MoveNext();
                    if (!Equals(leftItem, rightItems.Current))
                    {
                        return false;
                    }
                }

                return true;

            case JsonValueKind.Object:
                // A name that appears twice counts once, with its last value, as everywhere else in the library.
                // Both sides are read the same way, so the answer is the same in both directions.
                Dictionary<string, JsonElement> leftMembers = SchemaRegistry.ReadKeywords(left);
                Dictionary<string, JsonElement> rightMembers = SchemaRegistry.ReadKeywords(right);
                if (leftMembers.Count != rightMembers.Count)
                {
                    return false;
                }

                foreach ((string name, JsonElement leftValue) in leftMembers)
                {
                    if (!rightMembers.TryGetValue(name, out JsonElement rightValue) || !Equals(leftValue, rightValue))
                    {
                        return false;
                    }
                }

                return true;

            default:
                // true, false and null have no content beyond their kind.
                return true;
        }
    }

    /// <exception cref="InsufficientExecutionStackException">The value is nested too deep for the stack.</exception>
    public int GetHashCode([DisallowNull] JsonElement element)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();

        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                return JsonNumber.From(element).GetHashCode();

            case JsonValueKind.String:
                return JsonText.GetString(element).GetHashCode(StringComparison.Ordinal);

            case JsonValueKind.Array:
                HashCode arrayHash = default;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    arrayHash.Add(GetHashCode(item));
                }

                return arrayHash.ToHashCode();

            case JsonValueKind.Object:
                // A sum, so that the order of the properties does not change the result. A name that appears twice counts once,
                // with its last value, as in Equals.
                int objectHash = 17;
                foreach ((string name, JsonElement value) in SchemaRegistry.ReadKeywords(element))
                {
                    objectHash += HashCode.Combine(name.GetHashCode(StringComparison.Ordinal), GetHashCode(value));
                }

                return objectHash;

            default:
                return (int)element.ValueKind;
        }
    }
}
