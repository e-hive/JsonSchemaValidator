using System.Runtime.CompilerServices;
using System.Text.Json;

namespace JsonSchemaValidator;

/// <summary>
/// Reads the keywords of the schemas of one schema document into <see cref="CompiledSchema"/> objects. Each schema is read with
/// the dialect of its schema resource, as <see cref="DialectDescription"/> describes it.
/// It checks the shape of the value of every keyword it reads. The check against the meta-schema runs before it, so these checks
/// are the last line of defence. They also catch what a meta-schema cannot, such as a regular expression the .NET engine refuses.
/// </summary>
internal sealed class SchemaCompiler
{
    private static readonly Dictionary<string, InstanceTypes> TypesByName = new(StringComparer.Ordinal)
    {
        ["null"] = InstanceTypes.Null,
        ["boolean"] = InstanceTypes.Boolean,
        ["object"] = InstanceTypes.Object,
        ["array"] = InstanceTypes.Array,
        ["number"] = InstanceTypes.Number,
        ["string"] = InstanceTypes.String,
        ["integer"] = InstanceTypes.Integer,
    };

    private readonly SchemaDocument document;
    private readonly Uri retrievalUri;
    private readonly bool? assertFormat;
    private readonly SchemaRuleBypassOptions schemaRuleBypassOptions;
    private readonly Func<SchemaLocation, CompiledSchema> getCompiledSchema;

    /// <param name="document">The document whose schemas are compiled.</param>
    /// <param name="assertFormat">The value of <see cref="ValidatorOptions.AssertFormat"/>. It is <see langword="null"/>, not set, when schemas are checked against their meta-schema.</param>
    /// <param name="schemaRuleBypassOptions">The checks that are switched off.</param>
    /// <param name="getCompiledSchema">Finds the <see cref="CompiledSchema"/> of a schema location, made before its keywords are read.</param>
    public SchemaCompiler(SchemaDocument document, bool? assertFormat, SchemaRuleBypassOptions schemaRuleBypassOptions, Func<SchemaLocation, CompiledSchema> getCompiledSchema)
    {
        this.document = document;
        retrievalUri = document.RetrievalUri;
        this.assertFormat = assertFormat;
        this.schemaRuleBypassOptions = schemaRuleBypassOptions;
        this.getCompiledSchema = getCompiledSchema;
    }

    /// <summary>Reads the keywords of one schema location of the document into its compiled schema.</summary>
    /// <exception cref="InvalidSchemaException">The schema is broken.</exception>
    public void Compile(SchemaLocation location, CompiledSchema schema)
    {
        if (location.Element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        SchemaResource resource = location.Resource;
        Vocabularies vocabularies = resource.Vocabularies;

        // When a keyword appears twice in one schema object, the last one wins, as System.Text.Json does. Only the keywords of the
        // resource's dialect are read. The registry reads the object through the same method.
        Dictionary<string, JsonElement> allKeywords = SchemaRegistry.ReadKeywords(location.Element);
        Dictionary<string, JsonElement> keywords = resource.Dialect.SelectKeywords(allKeywords, isResourceRoot: location.Pointer == resource.RootPointer);

        CheckMetaSchemaKeywordPlace(allKeywords, location);
        CheckSchemaKeyword(keywords, location);
        CheckIdentifierKeywords(keywords, location.Pointer, resource.Dialect);
        CheckBooleanSchemas(keywords, location.Pointer, resource);

        List<Keyword> built = [];
        AddReferenceKeywords(schema, keywords, built, resource.Dialect);
        if ((vocabularies & Vocabularies.Validation) != 0)
        {
            AddAnyTypeKeywords(schema, keywords, built, resource);
            AddNumberAndStringKeywords(schema, keywords, built, resource.Dialect);
        }

        AddArrayKeywords(schema, keywords, built, resource);
        AddObjectKeywords(schema, keywords, built, resource);
        AddInPlaceApplicatorKeywords(schema, keywords, built, resource);
        AddFormatKeyword(schema, keywords, built, resource);

        // Last, so that they run after every other keyword of the schema object. Sections 11.2 and 11.3 of the Core standard.
        if (TryGetSubschema(keywords, location.Pointer, "unevaluatedItems", resource, out CompiledSchema? unevaluatedItemsSchema))
        {
            built.Add(new UnevaluatedItemsKeyword(schema, unevaluatedItemsSchema));
        }

        if (TryGetSubschema(keywords, location.Pointer, "unevaluatedProperties", resource, out CompiledSchema? unevaluatedPropertiesSchema))
        {
            built.Add(new UnevaluatedPropertiesKeyword(schema, unevaluatedPropertiesSchema));
        }

        CheckSchemasNotApplied(keywords, location.Pointer, resource);

        schema.Keywords = built.ToArray();
        CompileMembersWithoutKeyword(schema, allKeywords, keywords, built, resource);
    }

    /// <summary>
    /// Sorts the members of an object schema that no built keyword evaluates, for the output formats. A member that only produces
    /// an annotation goes into <see cref="CompiledSchema.AnnotationKeywords"/>, with its value as RFC 8259 JSON, made once here. A
    /// member that a vocabulary in effect defines and that has no effect goes into <see cref="CompiledSchema.KeywordsWithNoEffect"/>.
    /// The rest have no unit in any format: <c>$schema</c>, <c>$vocabulary</c>, the identifiers, <c>$comment</c>, the keywords
    /// whose schemas are not applied such as <c>$defs</c>, and <c>then</c>, <c>else</c> and <c>additionalItems</c> when the
    /// keyword they need is absent. A member that no vocabulary in effect defines is an annotation where
    /// <see cref="DialectDescription.UnknownKeywordsAreAnnotations"/> says so, and otherwise is ignored.
    /// </summary>
    /// <param name="allKeywords">Every member, the last one winning when a name appears twice.</param>
    /// <param name="keywords">The members the dialect reads, as <see cref="DialectDescription.SelectKeywords"/> gives them.</param>
    private static void CompileMembersWithoutKeyword(CompiledSchema schema, Dictionary<string, JsonElement> allKeywords, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        DialectDescription dialect = resource.Dialect;
        HashSet<string> evaluatedByKeyword = new(built.Select(keyword => keyword.Name), StringComparer.Ordinal);

        // if and contains give then, else, minContains and maxContains their own units.
        if (built.Exists(keyword => keyword is IfKeyword))
        {
            evaluatedByKeyword.UnionWith(["then", "else"]);
        }

        if (built.Exists(keyword => keyword is ContainsKeyword))
        {
            evaluatedByKeyword.UnionWith(["minContains", "maxContains"]);
        }

        List<AnnotationKeyword> annotationKeywords = [];
        List<string> keywordsWithNoEffect = [];
        foreach ((string name, JsonElement value) in dialect.UnknownKeywordsAreAnnotations ? allKeywords : keywords)
        {
            if (!dialect.IsKeywordInEffect(name, resource))
            {
                if (dialect.UnknownKeywordsAreAnnotations)
                {
                    annotationKeywords.Add(new AnnotationKeyword(name, AnnotationValues.ToRfc8259Json(value), appliesOnlyToStrings: false, isMetaDataExamples: false));
                }

                continue;
            }

            if (HasNoOutput(name, dialect, keywords) || evaluatedByKeyword.Contains(name))
            {
                continue;
            }

            if (AnnotationKeyword.Names.Contains(name))
            {
                // Section 8.5 of the Validation standard: contentSchema "SHOULD be ignored if "contentMediaType" is not present".
                if (name == "contentSchema" && !keywords.ContainsKey("contentMediaType"))
                {
                    keywordsWithNoEffect.Add(name);
                    continue;
                }

                annotationKeywords.Add(new AnnotationKeyword(
                    name,
                    AnnotationValues.ToRfc8259Json(value),
                    appliesOnlyToStrings: AnnotationKeyword.StringOnlyNames.Contains(name),
                    isMetaDataExamples: name == "examples"));
                continue;
            }

            keywordsWithNoEffect.Add(name);
        }

        schema.AnnotationKeywords = annotationKeywords.ToArray();
        schema.KeywordsWithNoEffect = keywordsWithNoEffect.ToArray();
    }

    /// <summary>
    /// Whether a member that a vocabulary in effect defines has no unit in any output format. In the Core standard,
    /// <c>$schema</c> and <c>$vocabulary</c> name the meta-schema and the vocabularies (8.1.1 and 8.1.2), "Identifiers define URIs
    /// for a schema" (7.4), <c>$defs</c> "does not directly affect the validation result" (8.2.4), <c>$comment</c> "reserves a
    /// location for comments" (8.3), and without <c>if</c> "both "then" and "else" MUST be entirely ignored" (10.2.2).
    /// </summary>
    private static bool HasNoOutput(string name, DialectDescription dialect, Dictionary<string, JsonElement> keywords)
    {
        if (name is DialectDescription.MetaSchemaKeyword or "$comment"
            || name == dialect.VocabularyKeyword
            || name == dialect.IdentifierKeyword
            || name == dialect.DynamicAnchorKeyword
            || name == dialect.RecursiveAnchorKeyword
            || dialect.AnchorKeywords.Contains(name))
        {
            return true;
        }

        if (dialect.FindSubschemaKeyword(name) is not SubschemaKeyword subschemaKeyword || AnnotationKeyword.Names.Contains(name))
        {
            return false;
        }

        // A keyword whose schemas are never applied, such as $defs, or one that is applied only beside another that is absent.
        return !DialectDescription.IsApplied(subschemaKeyword, keywords);
    }

    /// <summary>
    /// Reads the one schema of a keyword when the keyword is there and holds schemas in the resource, as <see cref="DialectDescription"/> says.
    /// </summary>
    private bool TryGetSubschema(Dictionary<string, JsonElement> keywords, string pointer, string name, SchemaResource resource, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CompiledSchema? subschema)
    {
        subschema = null;
        if (!resource.Dialect.HoldsSchemas(name, resource) || !keywords.TryGetValue(name, out JsonElement value))
        {
            return false;
        }

        subschema = GetSubschema(value, JsonPointer.Append(pointer, name));
        return true;
    }

    /// <summary>The same as <see cref="TryGetSubschema"/>, for a keyword whose value is an array of schemas.</summary>
    private bool TryGetSubschemaArray(Dictionary<string, JsonElement> keywords, string pointer, string name, SchemaResource resource, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out CompiledSchema[]? subschemas)
    {
        subschemas = null;
        if (!resource.Dialect.HoldsSchemas(name, resource) || !keywords.TryGetValue(name, out JsonElement value))
        {
            return false;
        }

        subschemas = GetSubschemaArray(value, JsonPointer.Append(pointer, name));
        return true;
    }

    /// <summary>
    /// Reads the members of a keyword whose value is an object of schemas, when the keyword is there and holds schemas in the resource.
    /// </summary>
    private bool TryReadSubschemaObject(Dictionary<string, JsonElement> keywords, string pointer, string name, SchemaResource resource, string expectation, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<(string Name, JsonElement Value)>? members, out string keywordPointer)
    {
        members = null;
        keywordPointer = JsonPointer.Append(pointer, name);
        if (!resource.Dialect.HoldsSchemas(name, resource) || !keywords.TryGetValue(name, out JsonElement value))
        {
            return false;
        }

        members = ReadObject(value, keywordPointer, expectation);
        return true;
    }

    // Section 7.2 of the Validation standard: format asserts under the Format-Assertion vocabulary, and under the
    // Format-Annotation vocabulary when the program sets ValidatorOptions.AssertFormat to true.
    // 2019-09 has one Format vocabulary. Section 7.2.2 of the 2019-09 Validation standard: when the program does not set the option,
    // format asserts there when the meta-schema lists the vocabulary with true. Section 7.2.3: an unknown format never fails there.
    // When format does not assert, no keyword is built for it. It is an annotation, which CompileMembersWithoutKeyword builds.
    // Section 7.2 of the Validation standard: "The value of this keyword is called a format attribute. It MUST be a string." So where
    // format is a keyword in effect, another value is refused whether it asserts or not. Elsewhere format is an unknown keyword.
    private void AddFormatKeyword(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        DialectDescription dialect = resource.Dialect;
        if (!dialect.IsKeywordInEffect("format", resource) || !keywords.TryGetValue("format", out JsonElement value))
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Invalid(JsonPointer.Append(schema.DocumentPointer, "format"), $"is a JSON {DescribeKind(value)}. It must be a string that names a format");
        }

        Vocabularies vocabularies = resource.Vocabularies;
        bool underAssertionVocabulary = (vocabularies & dialect.FormatAssertionVocabulary) != 0;
        bool assertsWhenAnnotationVocabulary = assertFormat ?? (vocabularies & Vocabularies.FormatDeclaredTrue) != 0;
        bool formatAsserts = underAssertionVocabulary
            || (assertsWhenAnnotationVocabulary && (vocabularies & dialect.FormatAnnotationVocabulary) != 0);
        if (!formatAsserts)
        {
            return;
        }

        FormatKeyword? keyword = FormatKeyword.Create(schema, JsonText.GetString(value), underAssertionVocabulary, dialect.FormatCheckers, AnnotationValues.ToRfc8259Json(value));
        if (keyword is not null)
        {
            built.Add(keyword);
        }
    }

    /// <summary>
    /// Refuses a <c>$schema</c> that is not at the root of the document, in a schema resource of a dialect that allows it only there,
    /// such as draft-07. Section 7 of the draft-07 Core standard: "It MUST NOT appear in subschemas." It is refused also beside
    /// <c>$ref</c>, where section 8.3 says "All other properties in a "$ref" object MUST be ignored": section 7 is a rule on where the
    /// keyword may be written, and section 8.3 on how the object is evaluated. A resource embedded in a resource of a dialect that
    /// allows <c>$schema</c> at the root of an embedded resource, such as 2020-12, may have <c>$schema</c> at its own root.
    /// <see cref="IsIgnoredSchemaKeyword"/> says which one a program can let through.
    /// </summary>
    private void CheckMetaSchemaKeywordPlace(Dictionary<string, JsonElement> allKeywords, SchemaLocation location)
    {
        SchemaResource resource = location.Resource;
        if (!allKeywords.TryGetValue(DialectDescription.MetaSchemaKeyword, out JsonElement value) || location.Pointer.Length == 0 || !resource.Dialect.MetaSchemaKeywordOnlyAtDocumentRoot)
        {
            return;
        }

        if (location.Pointer == resource.RootPointer && resource.Parent is { Dialect.MetaSchemaKeywordOnlyAtDocumentRoot: false })
        {
            return;
        }

        if (IsIgnoredSchemaKeyword(value, resource, out string advice))
        {
            return;
        }

        string keywordPointer = JsonPointer.Append(location.Pointer, DialectDescription.MetaSchemaKeyword);
        throw new InvalidSchemaException(
            retrievalUri,
            $"The schema with the retrieval URI '{retrievalUri.OriginalString}' has '$schema' at '{keywordPointer}', in a schema resource of the "
            + $"{resource.Dialect.Name} dialect. That dialect allows '$schema' only at the root of a schema document, and this schema is a subschema.{advice}",
            [],
            null);
    }

    /// <summary>
    /// Whether a <c>$schema</c> at a place its dialect does not allow is ignored: when it names the dialect of the schema resource
    /// around it and <see cref="SchemaRuleBypassOptions.SchemaKeywordInSubschema"/> is set. The registry reads no <c>$schema</c> at such a
    /// place, so nothing else has to know. The value names a dialect the way the <c>$schema</c> of a document root does.
    /// </summary>
    /// <param name="value">The value of the <c>$schema</c>.</param>
    /// <param name="resource">The schema resource the <c>$schema</c> is in.</param>
    /// <param name="advice">When the member is not set and would let the value through, a sentence that says so, with a space before it. Otherwise empty.</param>
    private bool IsIgnoredSchemaKeyword(JsonElement value, SchemaResource resource, out string advice)
    {
        advice = string.Empty;
        if (!SchemaRegistry.TryReadMetaSchemaUri(value, document, out UriReference metaSchemaUri)
            || !ReferenceEquals(SchemaRegistry.FindDialectByMetaSchema(metaSchemaUri), resource.Dialect))
        {
            return false;
        }

        if ((schemaRuleBypassOptions & SchemaRuleBypassOptions.SchemaKeywordInSubschema) != 0)
        {
            return true;
        }

        advice = $" {SchemaRegistry.BypassAdvice(SchemaRuleBypassOptions.SchemaKeywordInSubschema)}.";
        return false;
    }

    private void CheckSchemaKeyword(Dictionary<string, JsonElement> keywords, SchemaLocation location)
    {
        if (!keywords.TryGetValue("$schema", out JsonElement value))
        {
            return;
        }

        string keywordPointer = JsonPointer.Append(location.Pointer, "$schema");
        if (location.Resource.RootPointer != location.Pointer)
        {
            if (IsIgnoredSchemaKeyword(value, location.Resource, out string advice))
            {
                return;
            }

            // Section 8.1.1 of the Core standard allows $schema only in a schema that is the root of a schema resource.
            throw new InvalidSchemaException(
                retrievalUri,
                $"The schema with the retrieval URI '{retrievalUri.OriginalString}' has '$schema' at '{keywordPointer}'. "
                + "Section 8.1.1 of the JSON Schema Core standard allows '$schema' only in the root of a schema resource, and this schema is not one." + advice,
                [],
                null);
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Invalid(keywordPointer, $"is a JSON {DescribeKind(value)}. It must be a string that holds a URI");
        }

        // Section 8.1.1 of the Core standard: the value is a URI with a scheme.
        if (!UriReference.IsUri(JsonText.GetString(value)))
        {
            throw Invalid(keywordPointer, $"is '{JsonText.GetString(value)}', which is not a URI with a scheme. It must be an absolute URI");
        }
    }

    private void CheckIdentifierKeywords(Dictionary<string, JsonElement> keywords, string pointer, DialectDescription dialect)
    {
        if (keywords.TryGetValue(dialect.IdentifierKeyword, out JsonElement idValue))
        {
            string keywordPointer = JsonPointer.Append(pointer, dialect.IdentifierKeyword);
            if (idValue.ValueKind != JsonValueKind.String)
            {
                throw Invalid(keywordPointer, $"is a JSON {DescribeKind(idValue)}. It must be a string that holds a URI reference");
            }

            // Section 8.2.1 of the Core standard: $id must be a valid URI-reference, and must not have a fragment that is not empty.
            string text = JsonText.GetString(idValue);
            if (!UriReference.IsUriReference(text))
            {
                throw Invalid(keywordPointer, $"is '{text}', which is not a URI-reference by RFC 3986");
            }

            // Section 8.2.3 of the draft-07 Core standard allows one more form, a plain-name fragment alone. It says "The effect of using
            // a fragment in "$id" that isn't blank or doesn't follow the plain name syntax is undefined", and this library refuses it.
            // Under SchemaRuleBypassOptions.IdentifierWithPointerFragment a JSON Pointer fragment alone is ignored. The registry never
            // reads it as an identifier.
            bool isPointerFragment = SchemaRegistry.IsPointerFragmentIdentifier(text);
            if (!string.IsNullOrEmpty(UriReference.Parse(text).Fragment)
                && !SchemaRegistry.TryReadPlainNameIdentifier(text, dialect, out _)
                && !(isPointerFragment && (schemaRuleBypassOptions & SchemaRuleBypassOptions.IdentifierWithPointerFragment) != 0))
            {
                string problem = dialect.PlainNameFragmentAfterPathInIdentifier
                    ? $"is '{text}', which has a fragment. In the {dialect.Name} dialect the fragment of an {dialect.IdentifierKeyword} must be empty "
                        + $"or be {dialect.AnchorRule}"
                    : dialect.PlainNameFragmentInIdentifier
                        ? $"is '{text}', which has a fragment. In the {dialect.Name} dialect an {dialect.IdentifierKeyword} must have no fragment, an empty one, "
                            + $"or be only '#' and {dialect.AnchorRule}"
                        : $"is '{text}', which has a fragment. An {dialect.IdentifierKeyword} must have no fragment, or an empty one";
                throw Invalid(
                    keywordPointer,
                    isPointerFragment ? $"{problem}. {SchemaRegistry.BypassAdvice(SchemaRuleBypassOptions.IdentifierWithPointerFragment)}" : problem);
            }
        }

        foreach (string name in dialect.AnchorKeywords)
        {
            if (keywords.TryGetValue(name, out JsonElement anchorValue)
                && (anchorValue.ValueKind != JsonValueKind.String || !dialect.AnchorPattern.IsMatch(JsonText.GetString(anchorValue))))
            {
                throw Invalid(JsonPointer.Append(pointer, name), $"is not {dialect.AnchorRule}");
            }
        }

        // Section 8.2.4.2.2 of the 2019-09 Core standard: "The value of "$recursiveAnchor" property MUST be a boolean."
        if (dialect.RecursiveAnchorKeyword is string recursiveAnchor
            && keywords.TryGetValue(recursiveAnchor, out JsonElement recursiveAnchorValue)
            && recursiveAnchorValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw Invalid(JsonPointer.Append(pointer, recursiveAnchor), $"is a JSON {DescribeKind(recursiveAnchorValue)}. It must be a boolean");
        }

        foreach (string name in dialect.ReferenceKeywords)
        {
            if (!keywords.TryGetValue(name, out JsonElement referenceValue))
            {
                continue;
            }

            if (referenceValue.ValueKind != JsonValueKind.String)
            {
                throw Invalid(JsonPointer.Append(pointer, name), $"is a JSON {DescribeKind(referenceValue)}. It must be a string");
            }

            if (SchemaRegistry.ReferenceProblem(JsonText.GetString(referenceValue), name, dialect, schemaRuleBypassOptions, out _) is string problem)
            {
                throw Invalid(JsonPointer.Append(pointer, name), problem);
            }
        }

        if (keywords.TryGetValue("$comment", out JsonElement commentValue) && commentValue.ValueKind != JsonValueKind.String)
        {
            throw Invalid(JsonPointer.Append(pointer, "$comment"), $"is a JSON {DescribeKind(commentValue)}. It must be a string");
        }
    }

    private void AddReferenceKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, DialectDescription dialect)
    {
        foreach (string name in dialect.ReferenceKeywords)
        {
            if (!keywords.ContainsKey(name))
            {
                continue;
            }

            SchemaReference reference = document.ReferencesBySchema[(schema.DocumentPointer, name)];
            CompiledSchema? target = reference.Target is null ? null : getCompiledSchema(reference.Target);
            built.Add(new ReferenceKeyword(schema, reference, target));
        }
    }

    private void AddAnyTypeKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        string pointer = schema.DocumentPointer;
        DialectDescription dialect = resource.Dialect;

        if (keywords.TryGetValue("type", out JsonElement typeValue))
        {
            TypeNames type = CompileTypeNames(typeValue, JsonPointer.Append(pointer, "type"), "type", resource);
            built.Add(new TypeKeyword(schema, type.Allowed, type.Text, type.MatchesAnyValue, dialect.IntegerIsWrittenWithoutFractionOrExponent, type.Schemas));
        }

        // Section 5.25 of the draft-03 standard: disallow "takes the same values as the "type" attribute".
        if (keywords.TryGetValue("disallow", out JsonElement disallowValue))
        {
            TypeNames disallowed = CompileTypeNames(disallowValue, JsonPointer.Append(pointer, "disallow"), "disallow", resource);
            built.Add(new DisallowKeyword(schema, disallowed.Allowed, disallowed.Text, disallowed.MatchesAnyValue, dialect.IntegerIsWrittenWithoutFractionOrExponent, disallowed.Schemas));
        }

        if (keywords.TryGetValue("enum", out JsonElement enumValue))
        {
            if (enumValue.ValueKind != JsonValueKind.Array)
            {
                throw Invalid(JsonPointer.Append(pointer, "enum"), $"is a JSON {DescribeKind(enumValue)}. It must be an array");
            }

            built.Add(new EnumKeyword(schema, enumValue.EnumerateArray().ToArray()));
        }

        if (keywords.TryGetValue("const", out JsonElement constValue))
        {
            built.Add(new ConstKeyword(schema, constValue));
        }
    }

    /// <summary>The type names and schemas of a <c>type</c> or <c>disallow</c> value.</summary>
    /// <param name="Allowed">The types the names name.</param>
    /// <param name="Text">The names, for messages.</param>
    /// <param name="MatchesAnyValue">True when a name matches every value: draft-03 <c>any</c>, or a name draft-03 does not list.</param>
    /// <param name="Schemas">The schemas in the array, in draft-03. Empty otherwise.</param>
    private readonly record struct TypeNames(InstanceTypes Allowed, string Text, bool MatchesAnyValue, CompiledSchema[] Schemas);

    private TypeNames CompileTypeNames(JsonElement value, string pointer, string keywordName, SchemaResource resource)
    {
        DialectDescription dialect = resource.Dialect;

        // Section 5.1 of the draft-03 standard: "Each item in the array MUST be a simple type definition or a schema."
        bool holdsSchemas = dialect.HoldsSchemas(keywordName, resource);
        string expectation = holdsSchemas
            ? "a type name or an array of unique type names and schemas"
            : "a type name or a non-empty array of unique type names";
        List<string> names = [];
        List<CompiledSchema> schemas = [];
        if (value.ValueKind == JsonValueKind.String)
        {
            names.Add(JsonText.GetString(value));
        }
        else if (value.ValueKind == JsonValueKind.Array && (value.GetArrayLength() > 0 || dialect.SchemaArraysMayBeEmpty))
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    names.Add(JsonText.GetString(item));
                }
                else if (holdsSchemas && item.ValueKind == JsonValueKind.Object)
                {
                    schemas.Add(GetSubschema(item, JsonPointer.Append(pointer, index)));
                }
                else
                {
                    throw Invalid(pointer, $"holds a JSON {DescribeKind(item)}. It must be {expectation}");
                }

                index++;
            }
        }
        else
        {
            throw Invalid(pointer, $"is a JSON {DescribeKind(value)}. It must be {expectation}");
        }

        InstanceTypes allowed = InstanceTypes.None;
        bool matchesAnyValue = false;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!seen.Add(name))
            {
                throw Invalid(pointer, $"holds '{name}' more than once. The type names in an array must be unique");
            }

            if (TypesByName.TryGetValue(name, out InstanceTypes type))
            {
                allowed |= type;
            }
            else if (name == dialect.AnyTypeName || dialect.UnknownTypeNameAllowsAnyValue)
            {
                matchesAnyValue = true;
            }
            else
            {
                throw Invalid(pointer, $"holds '{name}', which is not a type. The types are {string.Join(", ", TypesByName.Keys)}");
            }
        }

        return new TypeNames(allowed, string.Join(" or ", names), matchesAnyValue, schemas.ToArray());
    }

    private void AddNumberAndStringKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, DialectDescription dialect)
    {
        string pointer = schema.DocumentPointer;

        // Section 5.24 of the draft-03 standard names the keyword divisibleBy. Each dialect knows only one of the two names.
        foreach (string multipleOfName in (ReadOnlySpan<string>)["multipleOf", "divisibleBy"])
        {
            if (!keywords.TryGetValue(multipleOfName, out JsonElement multipleOfValue))
            {
                continue;
            }

            string keywordPointer = JsonPointer.Append(pointer, multipleOfName);
            if (multipleOfValue.ValueKind != JsonValueKind.Number)
            {
                throw Invalid(keywordPointer, $"is a JSON {DescribeKind(multipleOfValue)}. It must be a number above zero");
            }

            JsonNumber divisor = JsonNumber.From(multipleOfValue);
            if (divisor.IsZero || divisor.IsNegative)
            {
                throw Invalid(keywordPointer, $"is {multipleOfValue.GetRawText()}. It must be a number above zero");
            }

            built.Add(new MultipleOfKeyword(schema, multipleOfName, divisor, multipleOfValue.GetRawText()));
        }

        if (dialect.ExclusiveLimitsAreBooleans)
        {
            // Section 5.1.2 of the draft-04 Validation standard: "if "exclusiveMaximum" has boolean value true, the instance is valid
            // if it is strictly lower than the value of "maximum"." Section 5.1.3 says the same of minimum.
            AddNumberLimitWithBooleanExclusive(schema, keywords, built, "maximum", "exclusiveMaximum", NumberLimit.Maximum, NumberLimit.ExclusiveMaximum);
            AddNumberLimitWithBooleanExclusive(schema, keywords, built, "minimum", "exclusiveMinimum", NumberLimit.Minimum, NumberLimit.ExclusiveMinimum);
        }
        else
        {
            AddNumberLimit(schema, keywords, built, "maximum", NumberLimit.Maximum);
            AddNumberLimit(schema, keywords, built, "exclusiveMaximum", NumberLimit.ExclusiveMaximum);
            AddNumberLimit(schema, keywords, built, "minimum", NumberLimit.Minimum);
            AddNumberLimit(schema, keywords, built, "exclusiveMinimum", NumberLimit.ExclusiveMinimum);
        }

        if (TryReadCount(keywords, pointer, "maxLength", out long maxLength))
        {
            built.Add(new StringLengthKeyword(schema, "maxLength", isMaximum: true, maxLength));
        }

        if (TryReadCount(keywords, pointer, "minLength", out long minLength))
        {
            built.Add(new StringLengthKeyword(schema, "minLength", isMaximum: false, minLength));
        }

        if (keywords.TryGetValue("pattern", out JsonElement patternValue))
        {
            string keywordPointer = JsonPointer.Append(pointer, "pattern");
            if (patternValue.ValueKind != JsonValueKind.String)
            {
                throw Invalid(keywordPointer, $"is a JSON {DescribeKind(patternValue)}. It must be a string that holds a regular expression");
            }

            string pattern = JsonText.GetString(patternValue);
            built.Add(new PatternKeyword(schema, CreateRegularExpression(pattern, keywordPointer), pattern));
        }
    }

    /// <summary>
    /// Reads a limit and the boolean that makes it strict. Section 5.1.2.1 of the draft-04 Validation standard: "The value of
    /// "exclusiveMaximum" MUST be a boolean. If "exclusiveMaximum" is present, "maximum" MUST also be present." The keyword that fails
    /// is the limit.
    /// </summary>
    private void AddNumberLimitWithBooleanExclusive(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, string limitName, string exclusiveName, NumberLimit inclusive, NumberLimit exclusive)
    {
        bool isExclusive = false;
        if (keywords.TryGetValue(exclusiveName, out JsonElement exclusiveValue))
        {
            string exclusivePointer = JsonPointer.Append(schema.DocumentPointer, exclusiveName);
            if (exclusiveValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw Invalid(exclusivePointer, $"is a JSON {DescribeKind(exclusiveValue)}. It must be a boolean");
            }

            if (!keywords.ContainsKey(limitName))
            {
                throw Invalid(exclusivePointer, $"has no '{limitName}' beside it. It must have one");
            }

            isExclusive = exclusiveValue.ValueKind == JsonValueKind.True;
        }

        AddNumberLimit(schema, keywords, built, limitName, isExclusive ? exclusive : inclusive);
    }

    private void AddNumberLimit(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, string name, NumberLimit kind)
    {
        if (!keywords.TryGetValue(name, out JsonElement value))
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.Number)
        {
            throw Invalid(JsonPointer.Append(schema.DocumentPointer, name), $"is a JSON {DescribeKind(value)}. It must be a number");
        }

        built.Add(new NumberLimitKeyword(schema, name, kind, JsonNumber.From(value), value.GetRawText()));
    }

    private void AddArrayKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        string pointer = schema.DocumentPointer;
        bool validation = (resource.Vocabularies & Vocabularies.Validation) != 0;

        if (validation)
        {
            if (TryReadCount(keywords, pointer, "maxItems", out long maxItems))
            {
                built.Add(new ItemCountKeyword(schema, "maxItems", isMaximum: true, maxItems));
            }

            if (TryReadCount(keywords, pointer, "minItems", out long minItems))
            {
                built.Add(new ItemCountKeyword(schema, "minItems", isMaximum: false, minItems));
            }

            if (keywords.TryGetValue("uniqueItems", out JsonElement uniqueItemsValue))
            {
                if (uniqueItemsValue.ValueKind == JsonValueKind.True)
                {
                    built.Add(new UniqueItemsKeyword(schema));
                }
                else if (uniqueItemsValue.ValueKind != JsonValueKind.False)
                {
                    throw Invalid(JsonPointer.Append(pointer, "uniqueItems"), $"is a JSON {DescribeKind(uniqueItemsValue)}. It must be a boolean");
                }
            }
        }

        // minContains and maxContains are in the Validation vocabulary. They are read whether or not contains is there. Without contains they check nothing.
        long? minContains = validation && TryReadCount(keywords, pointer, "minContains", out long minContainsValue) ? minContainsValue : null;
        long? maxContains = validation && TryReadCount(keywords, pointer, "maxContains", out long maxContainsValue) ? maxContainsValue : null;

        // 2020-12: prefixItems applies by position and items to the rest. 2019-09: items applies by position when it is an array,
        // or to every item when it is one schema, and additionalItems to the rest only when items is an array.
        DialectDescription dialect = resource.Dialect;
        string positionalName = dialect.PositionalItemsKeyword;
        int prefixItemCount = 0;
        if (dialect.FindSubschemaKeyword(positionalName) is SubschemaKeyword positional
            && DialectDescription.HoldsSchemas(positional, resource)
            && keywords.TryGetValue(positionalName, out JsonElement positionalValue))
        {
            string positionalPointer = JsonPointer.Append(pointer, positionalName);
            if (positional.Shape == SubschemaShape.SchemaOrArrayOfSchemas && positionalValue.ValueKind != JsonValueKind.Array)
            {
                built.Add(new ItemsKeyword(schema, positionalName, GetSubschema(positionalValue, positionalPointer), prefixItemCount: 0));
            }
            else
            {
                CompiledSchema[] itemSchemas = GetSubschemaArray(positionalValue, positionalPointer, dialect.SchemaArraysMayBeEmpty);
                prefixItemCount = itemSchemas.Length;
                built.Add(new PrefixItemsKeyword(schema, positionalName, itemSchemas));
            }
        }

        // The value is read, so that it is checked, also when it is not applied.
        string additionalName = dialect.AdditionalItemsKeyword;
        if (TryGetSubschema(keywords, pointer, additionalName, resource, out CompiledSchema? additionalItemsSchema)
            && IsApplied(keywords, additionalName, resource))
        {
            built.Add(new ItemsKeyword(schema, additionalName, additionalItemsSchema, prefixItemCount));
        }

        if (TryGetSubschema(keywords, pointer, "contains", resource, out CompiledSchema? containsSchema))
        {
            built.Add(new ContainsKeyword(schema, containsSchema, minContains, maxContains, dialect.ContainsEvaluatesItems));
        }
    }

    private void AddObjectKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        string pointer = schema.DocumentPointer;

        if ((resource.Vocabularies & Vocabularies.Validation) != 0)
        {
            if (TryReadCount(keywords, pointer, "maxProperties", out long maxProperties))
            {
                built.Add(new PropertyCountKeyword(schema, "maxProperties", isMaximum: true, maxProperties));
            }

            if (TryReadCount(keywords, pointer, "minProperties", out long minProperties))
            {
                built.Add(new PropertyCountKeyword(schema, "minProperties", isMaximum: false, minProperties));
            }

            if (keywords.TryGetValue("required", out JsonElement requiredValue))
            {
                if (resource.Dialect.RequiredIsBooleanInPropertySchema)
                {
                    // Section 5.7 of the draft-03 standard. The properties keyword of the schema around this one reads it.
                    if (requiredValue.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        throw Invalid(JsonPointer.Append(pointer, "required"), $"is a JSON {DescribeKind(requiredValue)}. It must be a boolean");
                    }

                    schema.IsRequired = requiredValue.ValueKind == JsonValueKind.True;
                }
                else
                {
                    built.Add(new RequiredKeyword(schema, ReadUniqueStrings(requiredValue, JsonPointer.Append(pointer, "required"))));
                }
            }

            if (keywords.TryGetValue("dependentRequired", out JsonElement dependentRequiredValue))
            {
                string keywordPointer = JsonPointer.Append(pointer, "dependentRequired");
                List<(PropertyName Name, PropertyName[] Required)> dependencies = [];
                foreach ((string name, JsonElement value) in ReadObject(dependentRequiredValue, keywordPointer, "an object whose values are arrays of unique strings"))
                {
                    dependencies.Add((new PropertyName(name), ReadUniqueStrings(value, JsonPointer.Append(keywordPointer, name))));
                }

                built.Add(new DependentRequiredKeyword(schema, "dependentRequired", dependencies.ToArray()));
            }
        }

        HashSet<string> namedProperties = new(StringComparer.Ordinal);
        if (TryReadSubschemaObject(keywords, pointer, "properties", resource, "an object whose values are schemas", out List<(string Name, JsonElement Value)>? propertyMembers, out string propertiesPointer))
        {
            Dictionary<string, CompiledSchema> propertySchemas = new(StringComparer.Ordinal);
            foreach ((string name, JsonElement value) in propertyMembers)
            {
                propertySchemas[name] = GetSubschema(value, JsonPointer.Append(propertiesPointer, name));
                namedProperties.Add(name);
            }

            built.Add(new PropertiesKeyword(schema, propertySchemas));

            // Section 5.7 of the draft-03 standard: a property whose schema says "required": true must be in the object.
            if (resource.Dialect.RequiredIsBooleanInPropertySchema && (resource.Vocabularies & Vocabularies.Validation) != 0)
            {
                built.Add(new BooleanRequiredKeyword(schema, propertySchemas.Select(member => (new PropertyName(member.Key), member.Value)).ToArray()));
            }
        }

        List<EcmaScriptRegularExpression> namePatterns = [];
        if (TryReadSubschemaObject(keywords, pointer, "patternProperties", resource, "an object whose names are regular expressions and whose values are schemas", out List<(string Name, JsonElement Value)>? patternMembers, out string patternPropertiesPointer))
        {
            List<(EcmaScriptRegularExpression RegularExpression, CompiledSchema PropertySchema)> patterns = [];
            foreach ((string name, JsonElement value) in patternMembers)
            {
                string patternPointer = JsonPointer.Append(patternPropertiesPointer, name);
                EcmaScriptRegularExpression regularExpression = CreateRegularExpression(name, patternPointer);
                patterns.Add((regularExpression, GetSubschema(value, patternPointer)));
                namePatterns.Add(regularExpression);
            }

            built.Add(new PatternPropertiesKeyword(schema, patterns.ToArray()));
        }

        if (TryGetSubschema(keywords, pointer, "additionalProperties", resource, out CompiledSchema? additionalPropertiesSchema))
        {
            built.Add(new AdditionalPropertiesKeyword(schema, additionalPropertiesSchema, namedProperties, namePatterns.ToArray()));
        }

        if (TryGetSubschema(keywords, pointer, "propertyNames", resource, out CompiledSchema? propertyNamesSchema))
        {
            built.Add(new PropertyNamesKeyword(schema, propertyNamesSchema));
        }

        if (TryReadSubschemaObject(keywords, pointer, "dependentSchemas", resource, "an object whose values are schemas", out List<(string Name, JsonElement Value)>? dependentMembers, out string dependentSchemasPointer))
        {
            List<(PropertyName Name, CompiledSchema DependentSchema)> dependencies = [];
            foreach ((string name, JsonElement value) in dependentMembers)
            {
                dependencies.Add((new PropertyName(name), GetSubschema(value, JsonPointer.Append(dependentSchemasPointer, name))));
            }

            built.Add(new DependentSchemasKeyword(schema, "dependentSchemas", dependencies.ToArray()));
        }

        // Section 6.5.7 of the draft-07 Validation standard: "If the dependency value is a subschema, and the dependency key is a property
        // in the instance, the entire instance must validate against the dependency value. If the dependency value is an array, ...
        // each of the items in the dependency value must be a property that exists in the instance." The two forms are the two
        // keywords 2019-09 split it into, under the keyword's own name. 2020-12 and 2019-09 read it the same way, but only under the
        // dialect's own meta-schema, which TryReadSubschemaObject asks HoldsSchemas about.
        // Section 5.8 of the draft-03 standard adds a third form: "If the dependency value is a string, then the instance object MUST
        // have a property with the same name as the dependency value."
        foreach (SubschemaKeyword keyword in resource.Dialect.SubschemaKeywords)
        {
            bool stringsAllowed = keyword.Shape == SubschemaShape.ObjectOfSchemasArraysOrStrings;
            string expectation = stringsAllowed
                ? "an object whose values are strings, arrays of unique strings or schemas"
                : "an object whose values are arrays of unique strings or schemas";
            if ((keyword.Shape != SubschemaShape.ObjectOfSchemasOrArrays && !stringsAllowed)
                || !TryReadSubschemaObject(keywords, pointer, keyword.Name, resource, expectation, out List<(string Name, JsonElement Value)>? members, out string keywordPointer))
            {
                continue;
            }

            List<(PropertyName Name, PropertyName[] Required)> requiredNames = [];
            List<(PropertyName Name, CompiledSchema DependentSchema)> dependentSchemas = [];
            foreach ((string name, JsonElement value) in members)
            {
                string memberPointer = JsonPointer.Append(keywordPointer, name);
                if (value.ValueKind == JsonValueKind.Array)
                {
                    requiredNames.Add((new PropertyName(name), ReadUniqueStrings(value, memberPointer)));
                }
                else if (stringsAllowed && value.ValueKind == JsonValueKind.String)
                {
                    requiredNames.Add((new PropertyName(name), [new PropertyName(JsonText.GetString(value))]));
                }
                else
                {
                    dependentSchemas.Add((new PropertyName(name), GetSubschema(value, memberPointer)));
                }
            }

            if (requiredNames.Count > 0)
            {
                built.Add(new DependentRequiredKeyword(schema, keyword.Name, requiredNames.ToArray()));
            }

            if (dependentSchemas.Count > 0)
            {
                built.Add(new DependentSchemasKeyword(schema, keyword.Name, dependentSchemas.ToArray()));
            }
        }
    }

    private void AddInPlaceApplicatorKeywords(CompiledSchema schema, Dictionary<string, JsonElement> keywords, List<Keyword> built, SchemaResource resource)
    {
        string pointer = schema.DocumentPointer;

        if (TryGetSubschemaArray(keywords, pointer, "allOf", resource, out CompiledSchema[]? allOfSchemas))
        {
            built.Add(new AllOfKeyword(schema, "allOf", allOfSchemas));
        }

        // Section 5.26 of the draft-03 standard: extends is one schema, or an array whose schemas the instance must all be valid against.
        if (resource.Dialect.HoldsSchemas("extends", resource) && keywords.TryGetValue("extends", out JsonElement extendsValue))
        {
            string extendsPointer = JsonPointer.Append(pointer, "extends");
            CompiledSchema[] extended = extendsValue.ValueKind == JsonValueKind.Array
                ? GetSubschemaArray(extendsValue, extendsPointer, resource.Dialect.SchemaArraysMayBeEmpty)
                : [GetSubschema(extendsValue, extendsPointer)];
            built.Add(new AllOfKeyword(schema, "extends", extended));
        }

        if (TryGetSubschemaArray(keywords, pointer, "anyOf", resource, out CompiledSchema[]? anyOfSchemas))
        {
            built.Add(new AnyOfKeyword(schema, anyOfSchemas));
        }

        if (TryGetSubschemaArray(keywords, pointer, "oneOf", resource, out CompiledSchema[]? oneOfSchemas))
        {
            built.Add(new OneOfKeyword(schema, oneOfSchemas));
        }

        if (TryGetSubschema(keywords, pointer, "not", resource, out CompiledSchema? notSchema))
        {
            built.Add(new NotKeyword(schema, notSchema));
        }

        // then and else are read, so that they are checked, also when there is no if. DialectDescription says when they are applied:
        // only with if, section 10.2.2 of the Core standard. The registry reads the same rule to decide what evaluation reaches.
        TryGetSubschema(keywords, pointer, "if", resource, out CompiledSchema? condition);
        TryGetSubschema(keywords, pointer, "then", resource, out CompiledSchema? thenSchema);
        TryGetSubschema(keywords, pointer, "else", resource, out CompiledSchema? elseSchema);
        if (condition is not null)
        {
            built.Add(new IfKeyword(
                schema,
                condition,
                IsApplied(keywords, "then", resource) ? thenSchema : null,
                IsApplied(keywords, "else", resource) ? elseSchema : null));
        }
    }

    private static bool IsApplied(Dictionary<string, JsonElement> keywords, string name, SchemaResource resource)
    {
        return resource.Dialect.FindSubschemaKeyword(name) is SubschemaKeyword keyword && DialectDescription.IsApplied(keyword, keywords);
    }

    /// <summary>
    /// Checks the shape of the keywords whose schemas are not applied, such as <c>$defs</c> and <c>contentSchema</c>, as
    /// <see cref="DialectDescription"/> lists them. Their schemas are compiled as locations of their own.
    /// </summary>
    private void CheckSchemasNotApplied(Dictionary<string, JsonElement> keywords, string pointer, SchemaResource resource)
    {
        foreach (SubschemaKeyword keyword in resource.Dialect.SubschemaKeywords)
        {
            if (keyword.IsApplied || !DialectDescription.HoldsSchemas(keyword, resource) || !keywords.TryGetValue(keyword.Name, out JsonElement value))
            {
                continue;
            }

            string keywordPointer = JsonPointer.Append(pointer, keyword.Name);
            switch (keyword.Shape)
            {
                case SubschemaShape.Schema:
                    GetSubschema(value, keywordPointer);
                    break;
                case SubschemaShape.ArrayOfSchemas:
                    GetSubschemaArray(value, keywordPointer, resource.Dialect.SchemaArraysMayBeEmpty);
                    break;
                case SubschemaShape.ObjectOfSchemas:
                    foreach ((string name, JsonElement member) in ReadObject(value, keywordPointer, "an object whose values are schemas"))
                    {
                        GetSubschema(member, JsonPointer.Append(keywordPointer, name));
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// Refuses a JSON boolean where a schema must be, in a dialect that has no boolean schemas. Section 3.2 of the draft-04 Core
    /// standard: "A JSON Schema is a JSON document, and that document MUST be an object." A keyword whose
    /// <see cref="SubschemaKeyword.AcceptsBoolean"/> is true, such as <c>additionalProperties</c>, may hold a boolean.
    /// </summary>
    private void CheckBooleanSchemas(Dictionary<string, JsonElement> keywords, string pointer, SchemaResource resource)
    {
        DialectDescription dialect = resource.Dialect;
        if (dialect.BooleanSchemas)
        {
            return;
        }

        foreach (SubschemaKeyword keyword in dialect.SubschemaKeywords)
        {
            if (keyword.AcceptsBoolean || !DialectDescription.HoldsSchemas(keyword, resource) || !keywords.TryGetValue(keyword.Name, out JsonElement value))
            {
                continue;
            }

            string keywordPointer = JsonPointer.Append(pointer, keyword.Name);
            IEnumerable<(string Pointer, JsonElement Value)> places = value.ValueKind switch
            {
                JsonValueKind.Array when keyword.Shape is not SubschemaShape.Schema =>
                    value.EnumerateArray().Select((item, index) => (JsonPointer.Append(keywordPointer, index), item)),
                JsonValueKind.Object when keyword.Shape is SubschemaShape.ObjectOfSchemas or SubschemaShape.ObjectOfSchemasOrArrays or SubschemaShape.ObjectOfSchemasArraysOrStrings =>
                    value.EnumerateObject().Select(member => (JsonPointer.Append(keywordPointer, JsonText.GetName(member)), member.Value)),
                _ => [(keywordPointer, value)],
            };

            foreach ((string placePointer, JsonElement placeValue) in places)
            {
                if (placeValue.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    throw Invalid(placePointer, $"is a JSON boolean. In the {dialect.Name} dialect a schema is a JSON object");
                }
            }
        }
    }

    /// <summary>The compiled schema of a subschema. The registry found every subschema location, so a JSON object or boolean here is one.</summary>
    private CompiledSchema GetSubschema(JsonElement value, string pointer)
    {
        if (value.ValueKind is not (JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False))
        {
            throw Invalid(pointer, $"is a JSON {DescribeKind(value)}. A schema is a JSON object or a JSON boolean");
        }

        if (!document.Locations.TryGetValue(pointer, out SchemaLocation? location))
        {
            throw new InvalidOperationException($"The registry has no schema location at '{pointer}' in '{retrievalUri.OriginalString}'. This is a fault in the library.");
        }

        return getCompiledSchema(location);
    }

    /// <param name="mayBeEmpty">Whether an empty array is allowed. See <see cref="DialectDescription.SchemaArraysMayBeEmpty"/>.</param>
    private CompiledSchema[] GetSubschemaArray(JsonElement value, string pointer, bool mayBeEmpty = false)
    {
        if (value.ValueKind != JsonValueKind.Array || (value.GetArrayLength() == 0 && !mayBeEmpty))
        {
            throw Invalid(pointer, $"is {DescribeValue(value)}. It must be {(mayBeEmpty ? "an array of schemas" : "a non-empty array of schemas")}");
        }

        CompiledSchema[] schemas = new CompiledSchema[value.GetArrayLength()];
        int index = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            schemas[index] = GetSubschema(item, JsonPointer.Append(pointer, index));
            index++;
        }

        return schemas;
    }

    /// <summary>
    /// Reads the members of a keyword value that must be an object. When a name appears twice, the last one wins.
    /// </summary>
    private List<(string Name, JsonElement Value)> ReadObject(JsonElement value, string pointer, string expectation)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Invalid(pointer, $"is a JSON {DescribeKind(value)}. It must be {expectation}");
        }

        Dictionary<string, JsonElement> members = new(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            members[JsonText.GetName(property)] = property.Value;
        }

        // In the ordinal order of the names, as the registry reads them, and not in the order of the document. So the order in which
        // the schemas of patternProperties, dependentSchemas and dependencies are applied, and with it which of two exceptions an
        // evaluation meets first, does not depend on the order of the members.
        return members.OrderBy(member => member.Key, StringComparer.Ordinal).Select(member => (member.Key, member.Value)).ToList();
    }

    private PropertyName[] ReadUniqueStrings(JsonElement value, string pointer)
    {
        const string expectation = "an array of unique strings";
        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Invalid(pointer, $"is a JSON {DescribeKind(value)}. It must be {expectation}");
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        List<PropertyName> names = [];
        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw Invalid(pointer, $"holds a JSON {DescribeKind(item)}. It must be {expectation}");
            }

            string name = JsonText.GetString(item);
            if (!seen.Add(name))
            {
                throw Invalid(pointer, $"holds '{name}' more than once. It must be {expectation}");
            }

            names.Add(new PropertyName(name));
        }

        return names.ToArray();
    }

    /// <summary>
    /// Reads a keyword whose value must be a non-negative integer, such as <c>maxLength</c>.
    /// A number with a zero fraction, such as 2.0, is allowed.
    /// </summary>
    private bool TryReadCount(Dictionary<string, JsonElement> keywords, string pointer, string name, out long count)
    {
        count = 0;
        if (!keywords.TryGetValue(name, out JsonElement value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Number && JsonNumber.From(value).TryGetCount(out count))
        {
            return true;
        }

        throw Invalid(JsonPointer.Append(pointer, name), $"is {DescribeValue(value)}. It must be a non-negative integer");
    }

    private EcmaScriptRegularExpression CreateRegularExpression(string pattern, string pointer)
    {
        try
        {
            return EcmaScriptRegularExpression.Create(pattern);
        }
        catch (ArgumentException exception)
        {
            // InnerException is set only when the schema text is not JSON. The engine's reason goes into Message.
            throw new InvalidSchemaException(
                retrievalUri,
                $"The schema with the retrieval URI '{retrievalUri.OriginalString}' has a regular expression at '{pointer}' that cannot be used. "
                + $"The pattern is '{pattern}'. {exception.Message}",
                [],
                null);
        }
    }

    private InvalidSchemaException Invalid(string pointer, string problem)
    {
        string place = pointer.Length == 0 ? "the root" : $"'{pointer}'";
        return new InvalidSchemaException(
            retrievalUri,
            $"The schema with the retrieval URI '{retrievalUri.OriginalString}' is not valid. The value at {place} {problem}.",
            [],
            null);
    }

    private static string DescribeKind(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Object => "object",
            JsonValueKind.Array => "array",
            JsonValueKind.String => "string",
            JsonValueKind.Number => "number",
            JsonValueKind.True or JsonValueKind.False => "boolean",
            _ => "null",
        };
    }

    private static string DescribeValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Array => value.GetArrayLength() == 0 ? "an empty array" : "a JSON array",
            _ => $"a JSON {DescribeKind(value)}",
        };
    }
}
