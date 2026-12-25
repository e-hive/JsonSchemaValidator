using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// Holds the schemas a program gives it and evaluates instances against them.
/// </summary>
public sealed class Validator
{
    private readonly ValidatorOptions options;
    private readonly HashSet<string> retrievalUris = new(StringComparer.Ordinal);

    // The documents in the order they were added. That order is used only to say which of two schemas that claim the same URI was
    // added later. The registry reads the documents in the order of their retrieval URIs.
    private readonly List<(Uri RetrievalUri, JsonElement Schema)> schemaDocuments = [];
    private readonly Lock stateLock = new();
    private bool evaluateWasCalled;

    // Made at the first call to Evaluate that passes its argument checks, when no schema can be added any more.
    // A build that throws InvalidSchemaException is kept, so two schemas that claim the same URI throw the same way every time.
    // Any other exception is not kept: InsufficientExecutionStackException depends on the stack of the calling thread, and a later
    // call on a thread with more stack must be able to build. GetLoaderWithOwnMetaSchemas replaces the loader at most once.
    private readonly Lock loaderLock = new();
    private SchemaLoader? loader;
    private ExceptionDispatchInfo? loaderFault;

    // The most schema URIs whose compiled schema is kept. Beyond it a call finds its schema through the loader every time.
    private const int MostKeptSchemas = 1024;

    // The compiled schema of each schema URI a call gave, by Uri.AbsoluteUri, which decides alone which schema a call names. Only a
    // load that passed every check is kept, so a load that throws runs again and throws the same way on every call.
    private readonly ConcurrentDictionary<string, CompiledSchema> schemasByUri = new(StringComparer.Ordinal);

    // The text form of AddSchema accepts a schema nested as deep as the JsonElement form does.
    private static readonly JsonDocumentOptions SchemaTextOptions = new() { MaxDepth = int.MaxValue };

    /// <summary>
    /// Makes a validator with every option at its default.
    /// </summary>
    public Validator()
        : this(new ValidatorOptions())
    {
    }

    /// <summary>
    /// Makes a validator with the given options.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public Validator(ValidatorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
    }

    /// <summary>
    /// Gives the validator one schema document.
    /// </summary>
    /// <param name="retrievalUri">The URI the schema document was loaded from. Absolute, with no fragment.</param>
    /// <param name="schema">The schema. A JSON object or a JSON boolean. The validator keeps its own copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="retrievalUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="retrievalUri"/> is relative or has a fragment, or a schema was already added with it, or <paramref name="schema"/> has no value.</exception>
    /// <exception cref="InvalidSchemaException">The schema is not an object or a boolean.</exception>
    /// <exception cref="InvalidOperationException">A form of <c>Evaluate</c> or <c>EvaluateAsync</c> has already started an evaluation on this validator. A call whose arguments failed their checks, or whose instance was not JSON, does not count.</exception>
    public void AddSchema(Uri retrievalUri, JsonElement schema)
    {
        CheckRetrievalUri(retrievalUri);
        if (schema.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The schema is a JsonElement with no value.", nameof(schema));
        }

        AddSchemaDocument(retrievalUri, schema.Clone());
    }

    /// <summary>
    /// Gives the validator one schema document, as JSON text.
    /// </summary>
    /// <param name="retrievalUri">The URI the schema document was loaded from. Absolute, with no fragment.</param>
    /// <param name="schemaText">JSON text for an object or a boolean. Strict JSON, with no comments and no trailing commas.</param>
    /// <exception cref="ArgumentNullException"><paramref name="retrievalUri"/> or <paramref name="schemaText"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="retrievalUri"/> is relative or has a fragment, or a schema was already added with it.</exception>
    /// <exception cref="InvalidSchemaException"><paramref name="schemaText"/> is not JSON, or the schema is not an object or a boolean.</exception>
    /// <exception cref="InvalidOperationException">A form of <c>Evaluate</c> or <c>EvaluateAsync</c> has already started an evaluation on this validator. A call whose arguments failed their checks, or whose instance was not JSON, does not count.</exception>
    public void AddSchema(Uri retrievalUri, string schemaText)
    {
        CheckRetrievalUri(retrievalUri);
        ArgumentNullException.ThrowIfNull(schemaText);

        JsonElement schema;
        try
        {
            using JsonDocument document = JsonDocument.Parse(schemaText, SchemaTextOptions);
            schema = document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new InvalidSchemaException(
                retrievalUri,
                $"The schema added with the retrieval URI '{retrievalUri.AbsoluteUri}' is not JSON. {exception.Message}",
                [],
                exception);
        }

        AddSchemaDocument(retrievalUri, schema);
    }

    /// <summary>
    /// Lists every reference in the added schemas that names no schema, so that a program can add the missing schemas before it
    /// calls <see cref="Evaluate(Uri, JsonElement)"/>. A reference is the value of a <c>$schema</c> or of a reference keyword of the
    /// dialect, such as <c>$ref</c>, <c>$dynamicRef</c> or <c>$recursiveRef</c>. The library fetches nothing itself.
    /// <para>
    /// A schema that is added can refer to schemas that are missing too, so call this again after adding, until the list is empty.
    /// When it is empty, Evaluate does not throw <see cref="UnresolvableReferenceException"/> for a reference in a schema when
    /// <c>schemaUri</c> is the URI a document was added with, or the URI that an identifier such as <c>$id</c> gives a schema inside
    /// a document.
    /// </para>
    /// <para>
    /// The list holds the references that evaluation can reach from the root of each added document, and from each schema inside one
    /// that has a URI of its own from an identifier such as <c>$id</c>. A reference that evaluation from those schemas cannot reach is
    /// not in it, such as one in a schema under <c>$defs</c> that has no identifier and that nothing refers to, or one under a keyword
    /// that is not in effect.
    /// </para>
    /// <para>
    /// The dialect of a schema whose <c>$schema</c> names a meta-schema that is missing is not known. Then that <c>$schema</c> is in
    /// the list, and so is the <c>$schema</c> of a schema inside it when that is missing too, but the reference keywords in it are
    /// not. Call this again after adding the meta-schema, and those that name nothing are in the list. Until then the list can also
    /// hold a reference to an identifier or an anchor inside such a schema, because the dialect decides what is an identifier.
    /// </para>
    /// <para>
    /// A reference whose document is there, and whose fragment names nothing in it, is in the list too.
    /// <see cref="UnresolvableReference.ReferenceWithoutFragment"/> is then the URI of a schema that was added or is built in, so a
    /// program that fetches what is listed should not fetch a URI twice. Adding a schema makes the fragment name something only when
    /// it is a meta-schema that the document was missing. Otherwise the reference or the document has to be corrected.
    /// </para>
    /// <para>
    /// This method does not check the schemas. A reference whose value is not a URI the keyword allows is not in the list, and nor is
    /// a reference that Evaluate does not look at because it refuses the schema document or the <c>$schema</c> first. Evaluate throws
    /// <see cref="InvalidSchemaException"/> for those.
    /// </para>
    /// <para>
    /// It can be called at any time, any number of times and from any number of threads. It changes no result of Evaluate, and
    /// schemas can still be added after it. Each call reads every added schema again.
    /// </para>
    /// </summary>
    /// <returns>
    /// The references, in the ordinal order of <see cref="UnresolvableReference.AbsoluteKeywordLocation"/> and then of
    /// <see cref="UnresolvableReference.Reference"/>, whatever the order the schemas were added in. Two keywords that name the same
    /// missing schema are two entries. Empty when nothing is missing or no schema was added. Never <see langword="null"/>.
    /// </returns>
    /// <exception cref="InvalidSchemaException">
    /// Two schemas claim the same URI, so what a reference to it names cannot be said. Evaluate throws the same exception.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="ValidatorOptions.DefaultDialect"/> or <see cref="ValidatorOptions.SchemaRuleBypassOptions"/> has a value that is not
    /// one the library has. Evaluate throws the same exception.
    /// </exception>
    /// <exception cref="InsufficientExecutionStackException">A schema is nested too deep for the stack of the thread.</exception>
    public IReadOnlyList<UnresolvableReference> GetUnresolvableReferences()
    {
        (Uri RetrievalUri, JsonElement Schema)[] addedDocuments;
        lock (stateLock)
        {
            addedDocuments = [.. schemaDocuments];
        }

        // Each search has a registry of its own, so nothing this validator keeps is made or changed.
        IReadOnlyCollection<SchemaReference> references;
        try
        {
            references = UnresolvableReferenceSearch.Find(SchemaRegistry.Build(addedDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions));
        }
        catch (SharedMetaSchemaChangeException)
        {
            // As in Load: a reached reference names a value inside a built-in meta-schema that is not at a schema location.
            references = UnresolvableReferenceSearch.Find(SchemaRegistry.BuildWithOwnMetaSchemas(addedDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions));
        }

        return references
            .Select(reference => (reference.AbsoluteKeywordLocation, Reference: reference.AbsoluteUriText))
            .Distinct()
            .OrderBy(entry => entry.AbsoluteKeywordLocation, StringComparer.Ordinal)
            .ThenBy(entry => entry.Reference, StringComparer.Ordinal)
            .Select(entry => new UnresolvableReference(entry.Reference, entry.AbsoluteKeywordLocation))
            .ToArray();
    }

    /// <summary>
    /// Checks every added schema without an instance and lists each one the library refuses, with the reason, so that a program can
    /// find its broken schemas when it starts. <see cref="Evaluate(Uri, JsonElement)"/> throws <see cref="InvalidSchemaException"/>
    /// for a broken schema only when an evaluation reaches it, and only for the first one it meets.
    /// <para>
    /// The list holds what Evaluate throws while it loads and checks the schemas, when <c>schemaUri</c> is the URI a document was
    /// added with, or the URI that an identifier such as <c>$id</c> gives a schema inside a document. When it is empty, Evaluate with
    /// such a URI throws no <see cref="InvalidSchemaException"/> before it looks at the instance, whatever the instance is.
    /// </para>
    /// <para>
    /// One broken schema can hide another problem, because the check from one schema stops at the first problem it meets. What can be
    /// hidden is a second problem in the same document, and a problem in a document that refers to a broken document or has a broken
    /// meta-schema. So correct what is listed and call this again on a new validator, until the list is empty.
    /// </para>
    /// <para>
    /// A missing schema is not a broken one. <see cref="GetUnresolvableReferences"/> lists the references that name no schema. A
    /// schema from which such a reference is reached is checked only once the missing schema is added, so call this again then.
    /// </para>
    /// <para>
    /// When two schemas claim the same URI, the schemas cannot be read at all. The list then has that one entry, and nothing else is
    /// checked until it is corrected.
    /// </para>
    /// <para>
    /// The list does not have a loop of references that Evaluate finds only during the evaluation of an instance, or a problem that is
    /// met only when <c>schemaUri</c> has a fragment that names a value no schema reaches.
    /// </para>
    /// <para>
    /// It can be called at any time, any number of times and from any number of threads. It changes no result of Evaluate, and
    /// schemas can still be added after it. Each call reads and checks every added schema again. The options of the validator have
    /// the effect they have for Evaluate.
    /// </para>
    /// </summary>
    /// <returns>
    /// The broken schemas, in the ordinal order of the <see cref="Uri.AbsoluteUri"/> of <see cref="InvalidSchema.RetrievalUri"/> and
    /// then of <see cref="InvalidSchema.Message"/>, with one entry for each pair of the two, whatever the order the schemas were added
    /// in. Only which of two schemas that claim one URI is named depends on that order: the one added later. A loop of references that
    /// never ends has one entry for each schema in it, because the message names the loop from the schema where evaluation enters it.
    /// Empty when no schema is broken or none was added. Never <see langword="null"/>.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="ValidatorOptions.DefaultDialect"/> or <see cref="ValidatorOptions.SchemaRuleBypassOptions"/> has a value that is not
    /// one the library has. Evaluate throws the same exception.
    /// </exception>
    /// <exception cref="InsufficientExecutionStackException">
    /// A schema is nested too deep for the stack of the thread, or a chain of references is too long for it.
    /// </exception>
    /// <exception cref="System.Text.RegularExpressions.RegexMatchTimeoutException">
    /// A <c>pattern</c> in a meta-schema took longer than the limit of one pattern match on a value in a schema. Evaluate throws the
    /// same exception for that schema. No list is returned then.
    /// </exception>
    public IReadOnlyList<InvalidSchema> GetInvalidSchemas()
    {
        (Uri RetrievalUri, JsonElement Schema)[] addedDocuments;
        lock (stateLock)
        {
            addedDocuments = [.. schemaDocuments];
        }

        // Each search has a registry and a loader of its own, so nothing this validator keeps is made or changed.
        SchemaRegistry registry;
        try
        {
            registry = SchemaRegistry.Build(addedDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions);
        }
        catch (InvalidSchemaException exception)
        {
            // Two schemas claim the same URI. Evaluate throws this for every URI.
            return [new InvalidSchema(exception)];
        }

        List<InvalidSchemaException> exceptions;
        try
        {
            exceptions = InvalidSchemaSearch.Find(registry, options.AssertFormat, options.SchemaRuleBypassOptions);
        }
        catch (SharedMetaSchemaChangeException)
        {
            // As in Load: a reached reference names a value inside a built-in meta-schema that is not at a schema location. The documents
            // were indexed once without a fault, so this build throws no InvalidSchemaException.
            registry = SchemaRegistry.BuildWithOwnMetaSchemas(addedDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions);
            exceptions = InvalidSchemaSearch.Find(registry, options.AssertFormat, options.SchemaRuleBypassOptions);
        }

        return exceptions
            .DistinctBy(exception => (exception.RetrievalUri.AbsoluteUri, exception.Message))
            .OrderBy(exception => exception.RetrievalUri.AbsoluteUri, StringComparer.Ordinal)
            .ThenBy(exception => exception.Message, StringComparer.Ordinal)
            .Select(exception => new InvalidSchema(exception))
            .ToArray();
    }

    /// <summary>
    /// Evaluates an instance against a schema and gives Basic output, without collecting annotations. It does not throw because
    /// an instance is not valid. The two schema exceptions do not depend on the instance, except a loop of references found
    /// during evaluation.
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instance">The instance. Any JSON value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative, or <paramref name="instance"/> has no value.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    public EvaluationResult Evaluate(Uri schemaUri, JsonElement instance)
    {
        CheckEvaluateArguments(schemaUri, instance);
        return EvaluateChecked(schemaUri, instance, outputFormat: null);
    }

    /// <summary>
    /// Evaluates an instance against a schema and gives the output in <paramref name="outputFormat"/>. It does not throw because
    /// an instance is not valid. With <see cref="OutputFormat.Basic"/>, <see cref="OutputFormat.Detailed"/> and
    /// <see cref="OutputFormat.Verbose"/> it collects annotations. With <see cref="OutputFormat.Basic"/>,
    /// <see cref="EvaluationResult.Errors"/> holds exactly the units <see cref="Evaluate(Uri, JsonElement)"/> gives. With
    /// <see cref="OutputFormat.Flag"/> it may stop as soon as the result is known, and where it stops is not specified.
    /// <para>
    /// The exceptions from loading and checking schemas are the same in every format. Whether an exception during evaluation is
    /// met, a loop of references found during evaluation or <see cref="InsufficientExecutionStackException"/>, can differ between
    /// formats.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instance">The instance. Any JSON value.</param>
    /// <param name="outputFormat">The output format. It must be a member of <see cref="OutputFormat"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative, or <paramref name="instance"/> has no value.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="outputFormat"/> is not a member of <see cref="OutputFormat"/>. Such a call does not count as the first call to Evaluate.
    /// </exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    /// <exception cref="InvalidOperationException">
    /// With <see cref="OutputFormat.Basic"/>, <see cref="OutputFormat.Detailed"/> or <see cref="OutputFormat.Verbose"/>, an
    /// annotation the library builds, such as the indexes of <c>contains</c> for a very long array, would be larger than a
    /// <see cref="JsonElement"/> can hold.
    /// </exception>
    public EvaluationResult Evaluate(Uri schemaUri, JsonElement instance, OutputFormat outputFormat)
    {
        CheckEvaluateArguments(schemaUri, instance);
        if (outputFormat is < OutputFormat.Flag or > OutputFormat.Verbose)
        {
            throw new ArgumentOutOfRangeException(nameof(outputFormat), outputFormat, "The output format is not a member of OutputFormat.");
        }

        return EvaluateChecked(schemaUri, instance, outputFormat);
    }

    /// <summary>
    /// Evaluates an instance given as JSON text against a schema. It gives exactly the result, and throws for the schemas exactly
    /// the exceptions, that <see cref="Evaluate(Uri, JsonElement)"/> gives and throws for the same JSON.
    /// <para>
    /// The text is strict JSON, with no comments and no trailing commas. It has no limit on depth of its own, so an instance
    /// nested deeper than the 64 levels <see cref="JsonDocument"/> reads by default is accepted. Text that starts with a byte
    /// order mark, U+FEFF, is not JSON.
    /// </para>
    /// <para>
    /// A call whose arguments fail their checks, or whose text is not JSON, loads no schema and does not count as the first call
    /// to Evaluate, so schemas can still be added after it.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceText">The instance as JSON text. Any JSON value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceText"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative, or <paramref name="instanceText"/> has half of a surrogate pair, which has no UTF-8 form.</exception>
    /// <exception cref="JsonException"><paramref name="instanceText"/> is not JSON.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, string instanceText)
    {
        CheckInstanceSourceArguments(schemaUri, instanceText, nameof(instanceText));
        using JsonDocument document = JsonDocument.Parse(instanceText, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat: null);
    }

    /// <summary>
    /// Evaluates an instance given as JSON text against a schema and gives the output in <paramref name="outputFormat"/>. It gives
    /// exactly the result, and throws for the schemas exactly the exceptions, that
    /// <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/> gives and throws for the same JSON. The rules for the text, and for
    /// which call counts as the first call to Evaluate, are those of <see cref="Evaluate(Uri, string)"/>.
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceText">The instance as JSON text. Any JSON value.</param>
    /// <param name="outputFormat">The output format. It must be a member of <see cref="OutputFormat"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceText"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative, or <paramref name="instanceText"/> has half of a surrogate pair, which has no UTF-8 form.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputFormat"/> is not a member of <see cref="OutputFormat"/>.</exception>
    /// <exception cref="JsonException"><paramref name="instanceText"/> is not JSON.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    /// <exception cref="InvalidOperationException">An annotation is too large, as for <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/>.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, string instanceText, OutputFormat outputFormat)
    {
        CheckInstanceSourceArguments(schemaUri, instanceText, nameof(instanceText));
        CheckOutputFormat(outputFormat);
        using JsonDocument document = JsonDocument.Parse(instanceText, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat);
    }

    /// <summary>
    /// Evaluates an instance given as JSON in UTF-8 bytes against a schema. It gives exactly the result, and throws for the schemas
    /// exactly the exceptions, that <see cref="Evaluate(Uri, JsonElement)"/> gives and throws for the same JSON.
    /// <para>
    /// The bytes are strict JSON, with no comments and no trailing commas. There is no limit on depth, as for
    /// <see cref="Evaluate(Uri, string)"/>. Bytes that start with a UTF-8 byte order mark are not JSON. The stream forms skip one.
    /// The bytes are read in place, so they must not change while the call runs. The result does not depend on them after it.
    /// </para>
    /// <para>
    /// A call whose arguments fail their checks, or whose bytes are not JSON, loads no schema and does not count as the first call
    /// to Evaluate, so schemas can still be added after it.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The instance as JSON in UTF-8. Any JSON value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="JsonException"><paramref name="instanceUtf8"/> is not JSON, or is empty.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, ReadOnlyMemory<byte> instanceUtf8)
    {
        CheckSchemaUri(schemaUri);
        using JsonDocument document = JsonDocument.Parse(instanceUtf8, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat: null);
    }

    /// <summary>
    /// Evaluates an instance given as JSON in UTF-8 bytes against a schema and gives the output in <paramref name="outputFormat"/>.
    /// It gives exactly the result, and throws for the schemas exactly the exceptions, that
    /// <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/> gives and throws for the same JSON. The rules for the bytes, and for
    /// which call counts as the first call to Evaluate, are those of <see cref="Evaluate(Uri, ReadOnlyMemory{byte})"/>.
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The instance as JSON in UTF-8. Any JSON value.</param>
    /// <param name="outputFormat">The output format. It must be a member of <see cref="OutputFormat"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputFormat"/> is not a member of <see cref="OutputFormat"/>.</exception>
    /// <exception cref="JsonException"><paramref name="instanceUtf8"/> is not JSON, or is empty.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    /// <exception cref="InvalidOperationException">An annotation is too large, as for <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/>.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, ReadOnlyMemory<byte> instanceUtf8, OutputFormat outputFormat)
    {
        CheckSchemaUri(schemaUri);
        CheckOutputFormat(outputFormat);
        using JsonDocument document = JsonDocument.Parse(instanceUtf8, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat);
    }

    /// <summary>
    /// Evaluates an instance read as JSON in UTF-8 from a stream against a schema. It gives exactly the result, and throws for the
    /// schemas exactly the exceptions, that <see cref="Evaluate(Uri, JsonElement)"/> gives and throws for the same JSON.
    /// <para>
    /// It reads the stream from its current position to its end, does not seek, and leaves the stream open. The whole instance is
    /// in memory before it is evaluated. The stream holds one JSON value, as strict JSON, with no comments and no trailing commas.
    /// There is no limit on depth, as for <see cref="Evaluate(Uri, string)"/>. A UTF-8 byte order mark where the reading starts is
    /// skipped.
    /// </para>
    /// <para>
    /// A call whose arguments fail their checks, whose stream cannot be read, or whose stream does not hold JSON, loads no schema
    /// and does not count as the first call to Evaluate, so schemas can still be added after it. An exception the stream throws
    /// comes out unchanged.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The stream to read the instance from, as JSON in UTF-8. Any JSON value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceUtf8"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="JsonException">What the stream holds is not JSON, or it holds nothing.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, Stream instanceUtf8)
    {
        CheckInstanceSourceArguments(schemaUri, instanceUtf8, nameof(instanceUtf8));
        using JsonDocument document = JsonDocument.Parse(instanceUtf8, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat: null);
    }

    /// <summary>
    /// Evaluates an instance read as JSON in UTF-8 from a stream against a schema and gives the output in
    /// <paramref name="outputFormat"/>. It gives exactly the result, and throws for the schemas exactly the exceptions, that
    /// <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/> gives and throws for the same JSON. The rules for the stream, and for
    /// which call counts as the first call to Evaluate, are those of <see cref="Evaluate(Uri, Stream)"/>.
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The stream to read the instance from, as JSON in UTF-8. Any JSON value.</param>
    /// <param name="outputFormat">The output format. It must be a member of <see cref="OutputFormat"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceUtf8"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputFormat"/> is not a member of <see cref="OutputFormat"/>.</exception>
    /// <exception cref="JsonException">What the stream holds is not JSON, or it holds nothing.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    /// <exception cref="InvalidOperationException">An annotation is too large, as for <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/>.</exception>
    // A call that gives default or new() as the instance chooses the JsonElement form. Without the lower priority of this form it
    // would be ambiguous and would not compile.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public EvaluationResult Evaluate(Uri schemaUri, Stream instanceUtf8, OutputFormat outputFormat)
    {
        CheckInstanceSourceArguments(schemaUri, instanceUtf8, nameof(instanceUtf8));
        CheckOutputFormat(outputFormat);
        using JsonDocument document = JsonDocument.Parse(instanceUtf8, SchemaTextOptions);
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat);
    }

    /// <summary>
    /// Evaluates an instance read as JSON in UTF-8 from a stream against a schema, and does not block a thread while it reads. The
    /// result, the exceptions for the schemas and the rules for the stream are those of <see cref="Evaluate(Uri, Stream)"/>.
    /// <para>
    /// The cancellation token is for the reading only. The evaluation starts when the stream has been read to its end, runs
    /// without a pause on the thread that ends the reading, and cannot be cancelled. The call counts as the first call to Evaluate
    /// from the moment the evaluation starts, so a call that is cancelled does not count.
    /// </para>
    /// <para>
    /// The exceptions for <paramref name="schemaUri"/> and <paramref name="instanceUtf8"/> are thrown by the call itself. Every
    /// other exception comes from the task.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The stream to read the instance from, as JSON in UTF-8. Any JSON value.</param>
    /// <param name="cancellationToken">Cancels the reading of the stream. It does not cancel the evaluation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceUtf8"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="OperationCanceledException">The reading was cancelled.</exception>
    /// <exception cref="JsonException">What the stream holds is not JSON, or it holds nothing.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    public Task<EvaluationResult> EvaluateAsync(Uri schemaUri, Stream instanceUtf8, CancellationToken cancellationToken = default)
    {
        CheckInstanceSourceArguments(schemaUri, instanceUtf8, nameof(instanceUtf8));
        return ReadAndEvaluateAsync(schemaUri, instanceUtf8, outputFormat: null, cancellationToken);
    }

    /// <summary>
    /// Evaluates an instance read as JSON in UTF-8 from a stream against a schema, gives the output in
    /// <paramref name="outputFormat"/>, and does not block a thread while it reads. The result, the exceptions for the schemas and
    /// the rules for the stream are those of <see cref="Evaluate(Uri, Stream, OutputFormat)"/>. The rules for the cancellation token
    /// are those of <see cref="EvaluateAsync(Uri, Stream, CancellationToken)"/>: it cancels the reading, and the evaluation cannot be
    /// cancelled.
    /// <para>
    /// The exceptions for <paramref name="schemaUri"/>, <paramref name="instanceUtf8"/> and <paramref name="outputFormat"/> are
    /// thrown by the call itself. Every other exception comes from the task.
    /// </para>
    /// </summary>
    /// <param name="schemaUri">The absolute URI of the schema to evaluate against.</param>
    /// <param name="instanceUtf8">The stream to read the instance from, as JSON in UTF-8. Any JSON value.</param>
    /// <param name="outputFormat">The output format. It must be a member of <see cref="OutputFormat"/>.</param>
    /// <param name="cancellationToken">Cancels the reading of the stream. It does not cancel the evaluation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="schemaUri"/> or <paramref name="instanceUtf8"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="schemaUri"/> is relative.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="outputFormat"/> is not a member of <see cref="OutputFormat"/>.</exception>
    /// <exception cref="OperationCanceledException">The reading was cancelled.</exception>
    /// <exception cref="JsonException">What the stream holds is not JSON, or it holds nothing.</exception>
    /// <exception cref="UnresolvableReferenceException">A URI names a schema that was not added.</exception>
    /// <exception cref="InvalidSchemaException">A schema that was added is itself broken.</exception>
    /// <exception cref="InvalidOperationException">An annotation is too large, as for <see cref="Evaluate(Uri, JsonElement, OutputFormat)"/>.</exception>
    public Task<EvaluationResult> EvaluateAsync(Uri schemaUri, Stream instanceUtf8, OutputFormat outputFormat, CancellationToken cancellationToken = default)
    {
        CheckInstanceSourceArguments(schemaUri, instanceUtf8, nameof(instanceUtf8));
        CheckOutputFormat(outputFormat);
        return ReadAndEvaluateAsync(schemaUri, instanceUtf8, outputFormat, cancellationToken);
    }

    /// <summary>Reads the stream to its end and then evaluates, after the arguments passed their checks.</summary>
    private async Task<EvaluationResult> ReadAndEvaluateAsync(Uri schemaUri, Stream instanceUtf8, OutputFormat? outputFormat, CancellationToken cancellationToken)
    {
        // A stream may ignore the token, so a token that is already cancelled is looked at here.
        cancellationToken.ThrowIfCancellationRequested();
        using JsonDocument document = await JsonDocument.ParseAsync(instanceUtf8, SchemaTextOptions, cancellationToken).ConfigureAwait(false);

        // The same for a token that was cancelled while such a stream was read.
        cancellationToken.ThrowIfCancellationRequested();
        return EvaluateChecked(schemaUri, document.RootElement, outputFormat);
    }

    /// <summary>Checks the schema URI and then that the text or the stream is there.</summary>
    private static void CheckInstanceSourceArguments(Uri schemaUri, object? instanceSource, string parameterName)
    {
        CheckSchemaUri(schemaUri);
        ArgumentNullException.ThrowIfNull(instanceSource, parameterName);
    }

    private static void CheckSchemaUri(Uri schemaUri)
    {
        ArgumentNullException.ThrowIfNull(schemaUri);
        if (!schemaUri.IsAbsoluteUri)
        {
            throw new ArgumentException($"The schema URI '{schemaUri.OriginalString}' is relative. It must be absolute.", nameof(schemaUri));
        }
    }

    private static void CheckOutputFormat(OutputFormat outputFormat)
    {
        if (outputFormat is < OutputFormat.Flag or > OutputFormat.Verbose)
        {
            throw new ArgumentOutOfRangeException(nameof(outputFormat), outputFormat, "The output format is not a member of OutputFormat.");
        }
    }

    private static void CheckEvaluateArguments(Uri schemaUri, JsonElement instance)
    {
        ArgumentNullException.ThrowIfNull(schemaUri);
        if (!schemaUri.IsAbsoluteUri)
        {
            throw new ArgumentException($"The schema URI '{schemaUri.OriginalString}' is relative. It must be absolute.", nameof(schemaUri));
        }

        if (instance.ValueKind == JsonValueKind.Undefined)
        {
            throw new ArgumentException("The instance is a JsonElement with no value.", nameof(instance));
        }
    }

    /// <summary>Evaluates after the arguments passed their checks. From here on no schema can be added.</summary>
    /// <param name="outputFormat">The format, or <see langword="null"/> for the two-argument call.</param>
    private EvaluationResult EvaluateChecked(Uri schemaUri, JsonElement instance, OutputFormat? outputFormat)
    {
        // A schema that is kept was loaded by an earlier call, and that call set evaluateWasCalled.
        if (!schemasByUri.TryGetValue(schemaUri.AbsoluteUri, out CompiledSchema? schema))
        {
            schema = LoadSchema(schemaUri);
        }

        return EvaluationContext.Create(schema, outputFormat).EvaluateRoot(instance);
    }

    /// <summary>Loads the schema a URI names, and keeps it for the next call while fewer than <see cref="MostKeptSchemas"/> are kept.</summary>
    private CompiledSchema LoadSchema(Uri schemaUri)
    {
        lock (stateLock)
        {
            evaluateWasCalled = true;
        }

        // The same normalisation as every other URI, from the RFC 3986 form .NET gives in Uri.AbsoluteUri.
        CompiledSchema schema = Load(UriReference.FromAbsoluteUri(schemaUri));

        // Under the lock, so that two threads cannot both add the last one.
        lock (stateLock)
        {
            if (schemasByUri.Count < MostKeptSchemas)
            {
                schemasByUri.TryAdd(schemaUri.AbsoluteUri, schema);
            }
        }

        return schema;
    }

    private CompiledSchema Load(UriReference schemaUri)
    {
        try
        {
            return GetLoader().Load(schemaUri);
        }
        catch (SharedMetaSchemaChangeException)
        {
            // schemaUri or a reached reference names a value inside a built-in meta-schema that is not at a schema location, and
            // reading it as a schema would change the index every validator shares. That is rare, so this validator starts again with
            // an index of its own.
            return GetLoaderWithOwnMetaSchemas().Load(schemaUri);
        }
    }

    /// <summary>
    /// Replaces the loader by one with its own index of the built-in meta-schemas, once. A call on another thread that still uses the
    /// loader before it ends with the right result, because the two loaders give the same results.
    /// </summary>
    private SchemaLoader GetLoaderWithOwnMetaSchemas()
    {
        lock (loaderLock)
        {
            if (loader is null || loader.UsesSharedMetaSchemas)
            {
                // The documents were indexed once without a fault, so this throws no InvalidSchemaException that would have to be kept.
                loader = new SchemaLoader(SchemaRegistry.BuildWithOwnMetaSchemas(schemaDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions), options.AssertFormat, options.SchemaRuleBypassOptions);
            }

            return loader;
        }
    }

    private SchemaLoader GetLoader()
    {
        lock (loaderLock)
        {
            if (loader is not null)
            {
                return loader;
            }

            loaderFault?.Throw();
            try
            {
                loader = new SchemaLoader(SchemaRegistry.Build(schemaDocuments, options.DefaultDialect, options.SchemaRuleBypassOptions), options.AssertFormat, options.SchemaRuleBypassOptions);
                return loader;
            }
            catch (InvalidSchemaException exception)
            {
                // A fault in the schemas themselves. It is the same on every call, so it is kept and thrown again.
                loaderFault = ExceptionDispatchInfo.Capture(exception);
                throw;
            }
        }
    }

    private static void CheckRetrievalUri(Uri retrievalUri)
    {
        ArgumentNullException.ThrowIfNull(retrievalUri);
        if (!retrievalUri.IsAbsoluteUri)
        {
            throw new ArgumentException($"The retrieval URI '{retrievalUri.OriginalString}' is relative. It must be absolute.", nameof(retrievalUri));
        }

        if (retrievalUri.Fragment.Length > 0)
        {
            throw new ArgumentException($"The retrieval URI '{retrievalUri.OriginalString}' has a fragment. It must have none.", nameof(retrievalUri));
        }
    }

    private void AddSchemaDocument(Uri retrievalUri, JsonElement schemaCopy)
    {
        lock (stateLock)
        {
            if (evaluateWasCalled)
            {
                throw new InvalidOperationException("Evaluate has already been called on this validator. Add every schema before the first call to Evaluate.");
            }

            // The same normalisation the registry uses, so two URIs that name one document here also name one document there.
            string normalizedRetrievalUri = UriReference.FromAbsoluteUri(retrievalUri).ToString();
            if (retrievalUris.Contains(normalizedRetrievalUri))
            {
                throw new ArgumentException($"A schema was already added with the retrieval URI '{retrievalUri.AbsoluteUri}'.", nameof(retrievalUri));
            }

            if (schemaCopy.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
            {
                throw new InvalidSchemaException(
                    retrievalUri,
                    $"The schema added with the retrieval URI '{retrievalUri.AbsoluteUri}' is a JSON {schemaCopy.ValueKind}. A schema is a JSON object or a JSON boolean.",
                    [],
                    null);
            }

            retrievalUris.Add(normalizedRetrievalUri);
            schemaDocuments.Add((retrievalUri, schemaCopy));
        }
    }
}
