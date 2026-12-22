namespace JsonSchemaValidator;

/// <summary>
/// The output formats of section 12.4 of the JSON Schema Core standard for 2020-12. Section 12.2 names the four.
/// No member has the value 0, so <c>default(OutputFormat)</c> is not a format.
/// </summary>
public enum OutputFormat
{
    /// <summary>
    /// Section 12.4.1: <see cref="EvaluationResult.Valid"/> only. Evaluation may stop as soon as the result is known.
    /// </summary>
    Flag = 1,

    /// <summary>
    /// Section 12.4.2: a flat list of units. The format of <see cref="Validator.Evaluate(Uri, System.Text.Json.JsonElement)"/>.
    /// </summary>
    Basic = 2,

    /// <summary>
    /// Section 12.4.3: a condensed tree of units.
    /// </summary>
    Detailed = 3,

    /// <summary>
    /// Section 12.4.4: a full tree of units, one for each schema applied and for each keyword of an object schema.
    /// </summary>
    Verbose = 4,
}
