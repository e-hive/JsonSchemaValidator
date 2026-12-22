using System.Reflection;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// The official meta-schemas of each dialect, built into the assembly. The files in MetaSchemas/Draft202012,
/// MetaSchemas/Draft201909, MetaSchemas/Draft07, MetaSchemas/Draft06, MetaSchemas/Draft04 and MetaSchemas/Draft03 are copies of the files published by the JSON Schema
/// project, under the licence in LICENSE.txt next to them. The retrieval URI of each is its identifier, with no fragment.
/// </summary>
internal static class MetaSchemas
{
    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft202012Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft202012.", DialectDescription.Draft202012, 9), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft201909Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft201909.", DialectDescription.Draft201909, 7), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft07Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft07.", DialectDescription.Draft07, 1), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft06Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft06.", DialectDescription.Draft06, 1), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft04Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft04.", DialectDescription.Draft04, 1), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)>> Draft03Documents =
        new(() => Load("JsonSchemaValidator.MetaSchemas.Draft03.", DialectDescription.Draft03, 1), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The nine meta-schema documents of 2020-12, in a fixed order: the dialect's meta-schema first, then the vocabulary meta-schemas by name.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft202012 => Draft202012Documents.Value;

    /// <summary>The seven meta-schema documents of 2019-09, in the same order as <see cref="Draft202012"/>.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft201909 => Draft201909Documents.Value;

    /// <summary>The one meta-schema document of draft-07. The dialect has no vocabularies, so it has no vocabulary meta-schemas.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft07 => Draft07Documents.Value;

    /// <summary>The one meta-schema document of draft-06.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft06 => Draft06Documents.Value;

    /// <summary>The one meta-schema document of draft-04. Its identifier is the keyword <c>id</c>.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft04 => Draft04Documents.Value;

    /// <summary>The one meta-schema document of draft-03.</summary>
    public static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Draft03 => Draft03Documents.Value;

    /// <summary>The meta-schema documents of every dialect the library has, 2020-12 first.</summary>
    public static IEnumerable<(Uri RetrievalUri, JsonElement Schema)> All =>
        Draft202012.Concat(Draft201909).Concat(Draft07).Concat(Draft06).Concat(Draft04).Concat(Draft03);

    private static IReadOnlyList<(Uri RetrievalUri, JsonElement Schema)> Load(string resourcePrefix, DialectDescription dialect, int expectedCount)
    {
        Assembly assembly = typeof(MetaSchemas).Assembly;
        List<(Uri RetrievalUri, JsonElement Schema)> documents = [];
        foreach (string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith(resourcePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using Stream stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"The built-in meta-schema '{name}' cannot be read from the assembly. This is a fault in the library.");
            using JsonDocument document = JsonDocument.Parse(stream);
            JsonElement schema = document.RootElement.Clone();
            string id = schema.GetProperty(dialect.IdentifierKeyword).GetString()
                ?? throw new InvalidOperationException($"The built-in meta-schema '{name}' has no '{dialect.IdentifierKeyword}'. This is a fault in the library.");

            // The draft-07, draft-06, draft-04 and draft-03 files end their identifier with an empty fragment, which names the same schema as no fragment.
            // A retrieval URI has no fragment.
            documents.Add((new Uri(id.EndsWith('#') ? id[..^1] : id, UriKind.Absolute), schema));
        }

        // The dialect's meta-schema goes first, so that it is the first claim on its URI.
        documents = documents.OrderByDescending(document => document.RetrievalUri.OriginalString == dialect.MetaSchemaUri).ToList();
        if (documents.Count != expectedCount || documents[0].RetrievalUri.OriginalString != dialect.MetaSchemaUri)
        {
            throw new InvalidOperationException(
                $"The assembly holds {documents.Count} built-in meta-schemas for {dialect.Name}. It must hold {expectedCount}, one of them '{dialect.MetaSchemaUri}'. This is a fault in the library.");
        }

        return documents;
    }
}
