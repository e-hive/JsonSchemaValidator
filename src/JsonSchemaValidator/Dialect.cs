namespace JsonSchemaValidator;

/// <summary>
/// A dialect of JSON Schema. Each dialect is one version of the standard.
/// </summary>
public enum Dialect
{
    /// <summary>
    /// The dialect whose meta-schema is <c>https://json-schema.org/draft/2020-12/schema</c>.
    /// </summary>
    Draft202012,

    /// <summary>
    /// The dialect whose meta-schema is <c>https://json-schema.org/draft/2019-09/schema</c>.
    /// </summary>
    Draft201909,

    /// <summary>
    /// The dialect whose meta-schema is <c>http://json-schema.org/draft-07/schema#</c>.
    /// </summary>
    Draft07,

    /// <summary>
    /// The dialect whose meta-schema is <c>http://json-schema.org/draft-06/schema#</c>.
    /// </summary>
    Draft06,

    /// <summary>
    /// The dialect whose meta-schema is <c>http://json-schema.org/draft-04/schema#</c>.
    /// </summary>
    Draft04,

    /// <summary>
    /// The dialect whose meta-schema is <c>http://json-schema.org/draft-03/schema#</c>.
    /// </summary>
    Draft03,
}
