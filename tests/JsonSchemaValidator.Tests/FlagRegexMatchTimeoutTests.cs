using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonSchemaValidator.Tests;

/// <summary>
/// One match of a <c>pattern</c> that takes longer than 2 seconds throws <see cref="RegexMatchTimeoutException"/>.
/// <see cref="OutputFormat.Flag"/> may stop before such a match, which another format meets.
/// </summary>
public class FlagRegexMatchTimeoutTests
{
    [Fact]
    public void Flag_may_stop_before_a_match_that_times_out_in_another_format()
    {
        Uri schemaUri = new("https://example.com/schema.json");
        using JsonDocument instance = JsonDocument.Parse($"\"{new string('a', 40)}b\"");
        Validator validator = new();
        validator.AddSchema(schemaUri, """{"anyOf":[true,{"pattern":"^(a+)+$"}]}""");

        Assert.True(validator.Evaluate(schemaUri, instance.RootElement, OutputFormat.Flag).Valid);

        // Each call that throws waits for the whole 2 seconds, so only one of the formats that evaluate every branch is run here.
        Assert.Throws<RegexMatchTimeoutException>(() => validator.Evaluate(schemaUri, instance.RootElement, OutputFormat.Basic));
    }
}
