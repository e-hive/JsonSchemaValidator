# JsonSchemaValidator

A .NET library that checks a JSON value against a [JSON Schema](https://json-schema.org) and says whether the value is valid, and where and why it is not. It supports six versions of the standard, which the standard calls dialects: 2020-12, 2019-09, draft-07, draft-06, draft-04 and draft-03. It uses nothing but .NET 10, with no third-party package, and it never opens a network connection.

It is measured against the official [JSON Schema Test Suite](https://github.com/json-schema-org/JSON-Schema-Test-Suite). Measured on 2026-12-22:

| Dialect | Required tests passed | Optional tests passed |
|---|---|---|
| 2020-12 | 2,172 of 2,172 | 211 of 211 |
| 2019-09 | 2,129 of 2,129 | 192 of 192 |
| draft-07 | 1,732 of 1,732 | 153 of 157 |
| draft-06 | 1,265 of 1,265 | 117 of 117 |
| draft-04 | 942 of 942 | 112 of 112 |
| draft-03 | 974 of 974 | 115 of 115 |

The official annotation tests for 2020-12 pass too, 55 of 55. "Known limits" below says which 4 tests do not pass and why.

## Quick start

The library is the NuGet package [JsonSchemaValidator](https://www.nuget.org/packages/JsonSchemaValidator). It needs .NET 10. Add it to your project:

```powershell
dotnet add package JsonSchemaValidator
```

Then give a `Validator` a schema and evaluate a JSON value against it.

```csharp
using System.Text.Json;
using JsonSchemaValidator;

Uri schemaUri = new("https://example.com/point.json");
Validator validator = new();
validator.AddSchema(schemaUri, """
    {
      "$schema": "https://json-schema.org/draft/2020-12/schema",
      "type": "object",
      "properties": {
        "x": { "type": "number" },
        "y": { "type": "number" }
      },
      "required": [ "x", "y" ],
      "additionalProperties": false
    }
    """);

using JsonDocument instance = JsonDocument.Parse("""{ "x": 1, "z": 6.7 }""");
EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement);

Console.WriteLine(result.Valid);
foreach (OutputUnit unit in result.Errors)
{
    Console.WriteLine($"'{unit.InstanceLocation}' {unit.KeywordLocation}: {unit.Error}");
}
```

It prints this. The order of the errors is not fixed, and the wording of a message can change, so do not write code that depends on either.

```text
False
'' /required: The object does not have the required property(ies) 'y'.
'/z' /additionalProperties: The schema is false, so no value is valid here.
```

Every example below needs the same two `using` lines.

## Giving the value as text, bytes or a stream

The value does not have to be parsed first. With the validator and the URI above, this gives the same result:

```csharp
EvaluationResult result = validator.Evaluate(schemaUri, """{ "x": 1, "z": 6.7 }""");
```

| Form | What you give |
|---|---|
| `Evaluate(schemaUri, string)` | JSON text. |
| `Evaluate(schemaUri, ReadOnlyMemory<byte>)` | JSON in UTF-8, such as a `byte[]`. |
| `Evaluate(schemaUri, Stream)` | A stream with JSON in UTF-8. It is read from its current position to its end and stays open. |
| `EvaluateAsync(schemaUri, Stream)` | The same, without blocking a thread while it reads. A `CancellationToken` can cancel the reading, but not the evaluation. |

Each form also takes an `OutputFormat`, which "Reading the result" explains. The JSON is strict, with no comments and no trailing commas. A byte order mark at the start is allowed only in a stream.

Text that is not JSON gives `System.Text.Json.JsonException`, not a result with `Valid` `false`. Such a call loads no schema, and `AddSchema` can still be called after it.

## Adding schemas

`AddSchema` takes the URI of the schema document and the schema, as text or as a `JsonElement`. The URI must be absolute and have no fragment. It is a name. The library does not fetch it, so it does not have to exist.

When a schema refers to another one, add both. The order does not matter.

```csharp
Validator validator = new();
validator.AddSchema(new Uri("https://example.com/order.json"), """
    { "properties": { "shipTo": { "$ref": "address.json" } } }
    """);
validator.AddSchema(new Uri("https://example.com/address.json"), """
    { "type": "object", "required": [ "city" ] }
    """);

using JsonDocument order = JsonDocument.Parse("""{ "shipTo": {} }""");
bool valid = validator.Evaluate(new Uri("https://example.com/order.json"), order.RootElement).Valid; // false
```

- Add every schema before the first `Evaluate`. After it, `AddSchema` throws `InvalidOperationException`.
- Make one `Validator` and keep it. The first `Evaluate` loads and checks the schemas, and later calls use the result. After the first call has returned, any number of threads may call `Evaluate` on it.
- The URI you give to `Evaluate` can also be an `$id` inside a schema you added, or have a fragment that names a place in one, such as `https://example.com/order.json#/properties/shipTo`.
- The meta-schemas of the six dialects are built in. A custom meta-schema that a `$schema` names is added with `AddSchema` like any other schema.

## Finding the schemas that are missing

`GetUnresolvableReferences` lists every reference in the added schemas that names no schema, all at once. The library does not fetch them. Your program gets one, adds it and asks again, because each schema that is added can change what is missing. It calls `Evaluate` when nothing is left to add.

```csharp
// Stands for the place your program gets schemas from, such as a folder or a web server.
Dictionary<string, string> source = new()
{
    ["https://example.com/address.json"] = """{ "properties": { "country": { "$ref": "country.json" } } }""",
    ["https://example.com/country.json"] = """{ "enum": [ "NL", "BE" ] }""",
};

Uri orderUri = new("https://example.com/order.json");
Validator validator = new();
validator.AddSchema(orderUri, """{ "properties": { "shipTo": { "$ref": "address.json" } } }""");

HashSet<string> added = [orderUri.AbsoluteUri];
while (true)
{
    IReadOnlyList<UnresolvableReference> missing = validator.GetUnresolvableReferences();
    string? next = missing.Select(reference => reference.ReferenceWithoutFragment)
        .FirstOrDefault(uri => source.ContainsKey(uri) && !added.Contains(uri));
    if (next is null)
    {
        foreach (UnresolvableReference reference in missing)
        {
            Console.WriteLine($"Not found: {reference.Reference}, named at {reference.AbsoluteKeywordLocation}");
        }

        break;
    }

    validator.AddSchema(new Uri(next), source[next]);
    added.Add(next);
}

using JsonDocument order = JsonDocument.Parse("""{ "shipTo": { "country": "FR" } }""");
bool valid = validator.Evaluate(orderUri, order.RootElement).Valid; // false
```

| Member of `UnresolvableReference` | What it holds |
|---|---|
| `Reference` | The URI that names no schema. |
| `ReferenceWithoutFragment` | The same URI without its fragment. It is the one to fetch. |
| `AbsoluteKeywordLocation` | The place of the `$ref`, `$schema` or other keyword that names it, as a full URI. |

- It can be called at any time and any number of times. Unlike `Evaluate`, it does not stop you from adding schemas.
- A reference to a place that does not exist in a schema you did add, such as `#/$defs/adress`, is in the list too. `added` in the example keeps the program from adding that schema again. Correct the reference, unless the schema it points into still misses its own meta-schema. Then the place can exist once the meta-schema is added.
- A reference that evaluation never reaches is not in the list, such as one in a schema under `$defs` that has no `$id` and that nothing refers to.
- While a custom meta-schema is missing, the list has the `$schema` that names it, and not yet the references beside it. The list can then also have the `$id` of a schema inside that document, which is no longer missing once the meta-schema is added. So the example passes over what it cannot find and goes on.
- Two URIs can give a program the same schema with the same `$id`. When both are added, two documents claim one URI, and the next call throws `InvalidSchemaException`, as `Evaluate` does.
- It does not check the schemas. `Evaluate` does.

## Checking the schemas when your program starts

`GetInvalidSchemas` checks every schema you added, without a JSON value, and lists the broken ones with the reason. `Evaluate` throws `InvalidSchemaException` for a broken schema only when it reaches that schema, and for one at a time.

```csharp
Validator validator = new();
validator.AddSchema(new Uri("https://example.com/order.json"), """{ "properties": { "amount": { "type": "float" } } }""");
validator.AddSchema(new Uri("https://example.com/address.json"), """{ "properties": { "postcode": { "pattern": "[0-9" } } }""");

foreach (InvalidSchema schema in validator.GetInvalidSchemas())
{
    Console.WriteLine($"{schema.RetrievalUri}: {schema.Message}");
}
```

`RetrievalUri`, `Message` and `Errors` hold what they hold in `InvalidSchemaException`. Like `GetUnresolvableReferences`, it can be called at any time and does not stop you from adding schemas.

- One problem can hide another, in the same schema or in one that refers to it. Correct what is listed and check again with a new `Validator`, until the list is empty. A schema that needs a missing schema is checked only once that one is added, so call `GetUnresolvableReferences` first.
- It does not find a loop of references that depends on the value, which `Evaluate` still reports with `InvalidSchemaException`. It can be slow when thousands of schemas lead to a broken one: with 4,000 schemas that refer to each other in a ring and one of them broken, a call took up to 70 seconds. With 400 it took up to 1.5 seconds, and with 4,000 and none broken 0.4 seconds.

## Reading the result

| Member of `EvaluationResult` | What it holds |
|---|---|
| `Valid` | `true` when the value is valid against the schema. |
| `Errors` | The failures, as a list of `OutputUnit`. Empty when `Valid` is `true`. |
| `Annotations` | The annotations, such as `title` and `default`, when they were asked for and `Valid` is `true`. |
| `GetExamples(instanceLocation)` | The values of `examples` that apply at one place in the value. |

| Member of `OutputUnit` | What it holds |
|---|---|
| `InstanceLocation` | The place in the JSON value, as a JSON Pointer. The empty string is the whole value. |
| `KeywordLocation` | The keyword that failed, as a JSON Pointer that follows the path through each `$ref`. |
| `AbsoluteKeywordLocation` | The keyword's own place, as a full URI. |
| `Error` | The message, in English. |
| `Annotation` | The value of an annotation. |
| `Valid`, `Errors`, `Annotations` | The unit's own result and the units nested in it, for the tree formats. |

`Evaluate` with two arguments gives a flat list of every failure. A third argument asks for one of the four output formats of the standard.

| `OutputFormat` | What you get |
|---|---|
| `Flag` | `Valid` only. It may stop as soon as the result is known. |
| `Basic` | A flat list of errors, or of annotations when the value is valid. |
| `Detailed` | A condensed tree. |
| `Verbose` | A full tree, with the units that passed as well. |

```csharp
Uri schemaUri = new("https://example.com/name.json");
Validator validator = new();
validator.AddSchema(schemaUri, """{ "title": "Name", "type": "string" }""");
using JsonDocument instance = JsonDocument.Parse("\"Ada\"");

bool valid = validator.Evaluate(schemaUri, instance.RootElement, OutputFormat.Flag).Valid; // true
EvaluationResult result = validator.Evaluate(schemaUri, instance.RootElement, OutputFormat.Basic);
OutputUnit title = result.Annotations.Single();
Console.WriteLine($"{title.KeywordLocation} {title.Annotation}"); // /title Name
```

In `Detailed` and `Verbose`, read `Valid` on each unit. In `Verbose`, the `Errors` of a unit that failed can hold units that passed.

## Options

Options are set on a `ValidatorOptions` when the `Validator` is made. Each one is optional.

`DefaultDialect` is the dialect of a schema that has no `$schema`. The default is `Dialect.Draft202012`. The others are `Draft201909`, `Draft07`, `Draft06`, `Draft04` and `Draft03`. A schema with `$schema` uses the dialect it names.

```csharp
Validator validator = new(new ValidatorOptions { DefaultDialect = Dialect.Draft07 });
validator.AddSchema(new Uri("https://example.com/pair.json"), """{ "items": [ { "type": "string" }, { "type": "integer" } ] }""");
```

`AssertFormat` decides whether `format` is checked. The default is `null`, not set, and then `format` is not checked, apart from the two cases under "Things people ask about".

```csharp
Validator validator = new(new ValidatorOptions { AssertFormat = true });
validator.AddSchema(new Uri("https://example.com/email.json"), """{ "type": "string", "format": "email" }""");
```

`SchemaRuleBypassOptions` lets through schemas that break one of four named rules. The default is `None`. The members can be combined with `|`. "Schemas the library refuses, and how to correct them" has the list.

```csharp
Validator validator = new(new ValidatorOptions { SchemaRuleBypassOptions = SchemaRuleBypassOptions.ReferenceWithUnencodedCharacters });
validator.AddSchema(new Uri("https://example.com/path.json"), """{ "$ref": "#/$defs/Option<Path>", "$defs": { "Option<Path>": { "type": "string" } } }""");
```

## Exceptions

A JSON value that is not valid never causes an exception. It gives `Valid` `false`. A schema that is broken or missing does cause one.

```csharp
Uri schemaUri = new("https://example.com/broken.json");
Validator validator = new();
validator.AddSchema(schemaUri, """{ "properties": { "age": { "type": "int" } } }""");
using JsonDocument instance = JsonDocument.Parse("{}");
try
{
    validator.Evaluate(schemaUri, instance.RootElement);
}
catch (InvalidSchemaException exception)
{
    Console.WriteLine($"{exception.RetrievalUri}: {exception.Message}");
}
catch (UnresolvableReferenceException exception)
{
    Console.WriteLine($"No schema was added for {exception.Reference}, named at {exception.AbsoluteKeywordLocation}");
}
```

| Exception | When |
|---|---|
| `InvalidSchemaException` | A schema is broken. `AddSchema` throws it for text that is not JSON and for a schema that is not an object or a boolean. `Evaluate` throws it for every other cause, such as a wrong keyword value or a pattern the library cannot use. `RetrievalUri` names the document. `Errors` has the failures when the schema is not valid against its meta-schema. `GetInvalidSchemas` lists what `Evaluate` would throw for the added schemas, all at once. |
| `UnresolvableReferenceException` | `Evaluate` needs a schema that was not added. `Reference` is its URI. `AbsoluteKeywordLocation` is the keyword that names it, or `null` when it is the URI you gave to `Evaluate`. |
| `RegexMatchTimeoutException` | One match of a pattern took longer than 2 seconds. |
| `InsufficientExecutionStackException` | A schema or a value is nested too deep for the stack of the thread, or a chain of references is too long. |
| `ArgumentException` and the types that inherit it | An argument is wrong, such as a relative URI or a URI that was added twice. |
| `InvalidOperationException` | `AddSchema` was called after `Evaluate`. Or an annotation would be larger than the largest array .NET allows. |

`Evaluate` checks the schema you name, and every schema it can reach from there, before it looks at the value. To find every broken schema when your program starts, call `GetInvalidSchemas`, described above.

## Things people ask about

- **Why does a wrong email address pass `"format": "email"`?** `format` is not checked unless `AssertFormat` is `true`. There are two exceptions, both for a custom meta-schema: a 2020-12 meta-schema that lists the Format-Assertion vocabulary always checks it, and a 2019-09 meta-schema that lists the Format vocabulary with `true` checks it unless `AssertFormat` is `false`.
- **Why does my own format name never fail?** An unknown `format` name is ignored, also when `AssertFormat` is `true`. Only under the Format-Assertion vocabulary of 2020-12 does an unknown name make the value not valid.
- **Does it download the schema a `$ref` names?** No. Every schema that a `$ref` or a `$schema` names must be added with `AddSchema`, except the built-in meta-schemas. `GetUnresolvableReferences` lists the ones that are missing.
- **Why is the keyword beside my `$ref` ignored?** In draft-07 and older the standard says that a schema with `$ref` is only a reference. In 2019-09 and 2020-12 the keywords beside it apply.
- **Why does a misspelt keyword give no error?** The standard allows unknown keywords, so they are ignored. `nullable` from OpenAPI 3.0 is one of them and does nothing. Use `"type": [ "string", "null" ]`.
- **Why is my pattern refused?** Patterns are ECMA-262 regular expressions in Unicode mode, the mode of `new RegExp(pattern, "u")`. It refuses escapes that do nothing. `\-` outside a character class and `[\w-.]` are refused. Write `-` and `[\w.\-]`.
- **Is a pattern matched against the whole string?** No. It can match anywhere in it. Write `^` and `$` to match the whole string.
- **Which .NET version does it need?** It targets .NET 10.

## Schemas the library refuses, and how to correct them

The library is strict by default. It refuses a schema that breaks a rule of the standard, with a message that says what is wrong. The better way is to correct the schema, because then it follows the standard. When you cannot change it, four rules can be switched off, each with a member of `SchemaRuleBypassOptions`. For these the message names the member.

| What the schema has | How to correct the schema | The member that lets it through |
|---|---|---|
| An `$id`, or an `id` in draft-04 and draft-03, that is only a JSON Pointer fragment, such as `"$id": "#/properties/name"` | Remove it. A `$ref` to that place works without it. | `IdentifierWithPointerFragment`. The library then ignores the identifier. Under the standard 2020-12 and 2019-09 meta-schemas the schema is still refused, because the meta-schema does not allow it either. |
| A `$schema` in a subschema where the dialect does not allow one | Remove it, and keep the one at the root. | `SchemaKeywordInSubschema`. The library then ignores it, but only when it names the dialect of the schema around it. |
| A `$ref` or `$dynamicRef` with characters a URI fragment cannot have, such as `"#/definitions/Option<Path>"` | Percent-encode them: `"#/definitions/Option%3CPath%3E"`. | `ReferenceWithUnencodedCharacters` |
| A `$schema` or a vocabulary URI that is not normalized, such as `"HTTP://json-schema.org/draft-07/schema#"` | Write the normalized URI, which the message shows: `"http://json-schema.org/draft-07/schema#"`. | `SchemaUriNotNormalized` |

`All` is every member together. No member switches off the check of a schema against its meta-schema, and no member changes the result of a schema that loads without it.

## Known limits

- **`contentMediaType` and `contentEncoding` in draft-07 are not checked.** They are annotations, as they are in later dialects. The 4 optional tests that do not pass want them checked.
- **`idn-hostname`, and the host part of `idn-email`, use the language data of the machine.** The library maps and normalizes names with .NET, which on Windows uses the data of the operating system. When that data is older than Unicode 16, a few names with characters new in Unicode 16 are refused. With `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` that data is missing: 9 of the 9,214 required tests failed on 2026-12-22, three `idn-hostname` tests in each of three dialects.
- **The time limit of one pattern match is fixed at 2 seconds.** A pattern that backtracks for longer, such as `(a+)+$` against some texts, makes `Evaluate` throw `RegexMatchTimeoutException`.
- **There is no limit on the work of one evaluation.** A small schema can take time and memory that grow exponentially. A program that takes schemas from a source it does not trust must set its own limit around `Evaluate`.
- **A few unusual patterns give a wrong answer or another exception.** They repeat a group that can match nothing, or refer back to a repeated group, such as `^(a?)*\1$`, and for a few of them .NET throws an exception that is not in the table above, such as `IndexOutOfRangeException`. The cause is in how the .NET 10 regular expression engine treats a repetition that matches nothing.
- **`GetUnresolvableReferences` can be slow for thousands of schemas that use `$dynamicRef` or `$recursiveRef`.** The list is still right. A few hundred schemas are not affected, and schemas without those keywords are not affected at any number: 8,000 take well under a second. With 4,000 schemas chained through `$dynamicRef`, one call took about 2 seconds and 1.7 GB of memory.
- **It was run with .NET 10 only.** Every change is built and tested on Windows, on Linux and on macOS. It was not run on .NET 11.

## Standards

The [specification page of json-schema.org](https://json-schema.org/specification-links) lists every version. These are the texts the library follows.

| Dialect | URI of its meta-schema | Texts |
|---|---|---|
| 2020-12 | [`https://json-schema.org/draft/2020-12/schema`](https://json-schema.org/draft/2020-12/schema) | [Core](https://json-schema.org/draft/2020-12/json-schema-core), [Validation](https://json-schema.org/draft/2020-12/json-schema-validation) |
| 2019-09 | [`https://json-schema.org/draft/2019-09/schema`](https://json-schema.org/draft/2019-09/schema) | [Core](https://json-schema.org/draft/2019-09/draft-handrews-json-schema-02.html), [Validation](https://json-schema.org/draft/2019-09/draft-handrews-json-schema-validation-02.html) |
| draft-07 | [`http://json-schema.org/draft-07/schema#`](http://json-schema.org/draft-07/schema) | [Core](https://json-schema.org/draft-07/draft-handrews-json-schema-01.html), [Validation](https://json-schema.org/draft-07/draft-handrews-json-schema-validation-01.html) |
| draft-06 | [`http://json-schema.org/draft-06/schema#`](http://json-schema.org/draft-06/schema) | [Core](https://json-schema.org/draft-06/draft-wright-json-schema-01.html), [Validation](https://json-schema.org/draft-06/draft-wright-json-schema-validation-01.html) |
| draft-04 | [`http://json-schema.org/draft-04/schema#`](http://json-schema.org/draft-04/schema) | [Core](https://json-schema.org/draft-04/draft-zyp-json-schema-04.html), [Validation](https://json-schema.org/draft-04/draft-fge-json-schema-validation-00.html), [JSON Reference](https://datatracker.ietf.org/doc/html/draft-pbryan-zyp-json-ref-03) |
| draft-03 | [`http://json-schema.org/draft-03/schema#`](http://json-schema.org/draft-03/schema) | [One document](https://json-schema.org/draft-03/draft-zyp-json-schema-03.pdf), also [as HTML](https://datatracker.ietf.org/doc/html/draft-zyp-json-schema-03) |

The other standards the code follows:

| Standard | What it is used for |
|---|---|
| [RFC 8259](https://www.rfc-editor.org/rfc/rfc8259) | JSON |
| [RFC 3986](https://www.rfc-editor.org/rfc/rfc3986) | Every URI in a schema, how a relative reference is resolved and how a URI is normalized. Formats `uri` and `uri-reference` |
| [RFC 6901](https://www.rfc-editor.org/rfc/rfc6901) | JSON Pointer, in references and in the results. Format `json-pointer` |
| [ECMA-262, 2025 edition](https://262.ecma-international.org/16.0/) | `pattern`, `patternProperties` and the format `regex` |
| [RFC 3339](https://www.rfc-editor.org/rfc/rfc3339) | Formats `date-time`, `date`, `time` and `duration` |
| [RFC 5234](https://www.rfc-editor.org/rfc/rfc5234) | How to read the grammars in the other RFCs, such as whether a letter may be in lower case |
| [RFC 5321](https://www.rfc-editor.org/rfc/rfc5321), [RFC 5322](https://www.rfc-editor.org/rfc/rfc5322) | Format `email` |
| [RFC 6531](https://www.rfc-editor.org/rfc/rfc6531), [RFC 6532](https://www.rfc-editor.org/rfc/rfc6532) | Format `idn-email`, with the two above |
| [RFC 1123](https://www.rfc-editor.org/rfc/rfc1123), [RFC 952](https://www.rfc-editor.org/rfc/rfc952), [RFC 1034](https://www.rfc-editor.org/rfc/rfc1034) | Format `hostname` |
| [RFC 5890](https://www.rfc-editor.org/rfc/rfc5890), [RFC 5891](https://www.rfc-editor.org/rfc/rfc5891), [RFC 5892](https://www.rfc-editor.org/rfc/rfc5892), [RFC 5893](https://www.rfc-editor.org/rfc/rfc5893), [RFC 3492](https://www.rfc-editor.org/rfc/rfc3492), [RFC 3490](https://www.rfc-editor.org/rfc/rfc3490) | Format `idn-hostname`, and the labels of a `hostname` that start with `xn--` |
| [Unicode Technical Standard 46](https://www.unicode.org/reports/tr46/) | The mapping step of `idn-hostname` |
| [RFC 2673](https://www.rfc-editor.org/rfc/rfc2673) | Format `ipv4` |
| [RFC 4291](https://www.rfc-editor.org/rfc/rfc4291) | Format `ipv6` |
| [RFC 3987](https://www.rfc-editor.org/rfc/rfc3987) | Formats `iri` and `iri-reference` |
| [RFC 6570](https://www.rfc-editor.org/rfc/rfc6570) | Format `uri-template` |
| [RFC 4122](https://www.rfc-editor.org/rfc/rfc4122) | Format `uuid` |
| [Relative JSON Pointer, draft 01](https://datatracker.ietf.org/doc/html/draft-handrews-relative-json-pointer-01) | Format `relative-json-pointer` |
| [CSS 2.1, Candidate Recommendation of 2007-07-19](https://www.w3.org/TR/2007/CR-CSS21-20070719/) | Format `color` of draft-03 |
| [Unicode 16.0.0](https://www.unicode.org/versions/Unicode16.0.0/) | The generated tables, made from the [Unicode Character Database](https://www.unicode.org/Public/16.0.0/ucd/) and the [IDNA mapping table](https://www.unicode.org/Public/idna/16.0.0/) |

The tests are those of the [JSON Schema Test Suite](https://github.com/json-schema-org/JSON-Schema-Test-Suite) at commit [`b529d5fbf5e200f4723c3a7f895ca1e8aeb07572`](https://github.com/json-schema-org/JSON-Schema-Test-Suite/tree/b529d5fbf5e200f4723c3a7f895ca1e8aeb07572).

## Building and testing

To use the library from source and not from the package, add a reference from your project to the library's project, with your own paths:

```powershell
dotnet add .\MyProgram\MyProgram.csproj reference .\JsonSchemaValidator\src\JsonSchemaValidator\JsonSchemaValidator.csproj
```

The official tests are a git submodule. Get it once, then build and run the tests in PowerShell from the root of the repository.

```powershell
git submodule update --init
dotnet build --no-incremental
dotnet test --no-build --filter "OfficialTests=Required"
dotnet test --no-build --filter "OfficialTests=Optional"
dotnet test --no-build --filter "OfficialTests=Annotations"
dotnet test --no-build --filter "OfficialTests!=Required&OfficialTests!=Optional&OfficialTests!=Annotations"
```

The second test command reports 4 failures, the 4 draft-07 tests under "Known limits". They are left as failures and are not skipped. The last command runs the project's own 4,344 tests. For one dialect, add its name to a filter, such as `"OfficialTests=Required&Dialect=draft-07"`. To use fewer processors, add `-m:2` to the build and `-- xUnit.MaxParallelThreads=2` to the end of a test command.

## Licence

The library's own code is under the MIT licence. See [LICENSE](https://github.com/e-hive/JsonSchemaValidator/blob/main/LICENSE).

The library has files of others built in, and each comes with its notice:

- The meta-schema files of the JSON Schema project, under the BSD 3-Clause licence or the Academic Free License 3.0. The notice is `LICENSE.txt` in each folder of `src/JsonSchemaValidator/MetaSchemas`.
- The tables made from Unicode data, under the Unicode License V3. The notice is `src/JsonSchemaValidator/Formats/UNICODE-LICENSE.txt`.
