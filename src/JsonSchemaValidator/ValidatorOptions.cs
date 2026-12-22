namespace JsonSchemaValidator;

/// <summary>
/// The options of a <see cref="Validator"/>. Every property is optional.
/// </summary>
public sealed class ValidatorOptions
{
    /// <summary>
    /// The dialect of a schema document whose root has no <c>$schema</c>. A document whose root has
    /// <c>$schema</c> uses the dialect it names. A schema inside a document that has an <c>$id</c>
    /// and no <c>$schema</c> of its own uses the dialect of the schema around it.
    /// The default is <see cref="Dialect.Draft202012"/>.
    /// </summary>
    public Dialect DefaultDialect { get; init; } = Dialect.Draft202012;

    /// <summary>
    /// When <see langword="true"/>, a <c>format</c> value the instance does not match makes the
    /// instance not valid. When <see langword="false"/>, <c>format</c> is an annotation only.
    /// When <see langword="null"/>, the option is not set. That is the same as <see langword="false"/>, except for a 2019-09
    /// schema whose meta-schema lists the Format vocabulary with <see langword="true"/>, where <c>format</c> is checked.
    /// The default is <see langword="null"/>.
    /// <para>
    /// A schema whose meta-schema lists the Format-Assertion vocabulary in <c>$vocabulary</c> is
    /// always checked, whatever this option says, and there an unknown <c>format</c> value makes the
    /// instance not valid. Under this option alone an unknown <c>format</c> value does not make the instance not valid. It is
    /// still collected as an annotation when annotations are collected.
    /// </para>
    /// <para>
    /// In the 2019-09 dialect <see langword="true"/> and <see langword="false"/> decide whether <c>format</c> asserts, whether
    /// the meta-schema lists the Format vocabulary with <c>true</c> or <c>false</c>. The standard 2019-09 meta-schema lists it with
    /// <c>false</c>. An unknown <c>format</c> value never makes the instance not valid there.
    /// </para>
    /// <para>
    /// In the draft-07 and draft-06 dialects this option alone decides whether <c>format</c> asserts. Each dialect checks only the
    /// format names its own Validation standard defines. Any other name, also one a later dialect defines, is ignored.
    /// </para>
    /// <para>
    /// This option has no effect on a schema whose meta-schema has <c>$vocabulary</c> and lists in
    /// it no vocabulary that defines <c>format</c>, and no effect when a schema is checked against
    /// its meta-schema. In that check the option counts as not set.
    /// </para>
    /// </summary>
    public bool? AssertFormat { get; init; }

    /// <summary>
    /// The checks of the library's own that are switched off when it reads the schemas a program added. The default is
    /// <see cref="JsonSchemaValidator.SchemaRuleBypassOptions.None"/>, which switches off none. No value changes a result for a schema that loads with
    /// the default. A value with a bit that is no member makes every call to Evaluate that passes its argument checks throw
    /// <see cref="ArgumentOutOfRangeException"/>, as a <see cref="DefaultDialect"/> that is no member does.
    /// </summary>
    public SchemaRuleBypassOptions SchemaRuleBypassOptions { get; init; } = SchemaRuleBypassOptions.None;
}
