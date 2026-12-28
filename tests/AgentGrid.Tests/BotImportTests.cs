// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.Tests;

/// <summary>Ensures bot imports yield editable text while privileges remain disabled.</summary>
internal sealed class BotImportTests
{
    /// <summary>Reads common aliases without executing imported settings or revealing secret values.</summary>
    /// <returns>The preview assertions.</returns>
    [Test]
    internal async Task PreviewsTextAndDisablesRequestedActions()
    {
        const string json = """
            {"display_name":"Release helper","system_prompt":"Review release changes.","initial_prompt":"Prepare notes.",
             "privileges":"full","schedules":["every minute"],"workspace":"C:/private-project",
             "memory":{"scope":"all"},"accounts":{"token":"private-token"},"tools":[{"command":"execute-this"}],
             "unknown":{"value":"ignored"}}
            """;
        var preview = BotImport.Read(json);
        await Assert.That(preview.Name).IsEqualTo("Release helper");
        await Assert.That(preview.Persona).IsEqualTo("Review release changes.");
        await Assert.That(preview.Prompt).IsEqualTo("Prepare notes.");
        await Assert.That(preview.Warning).Contains("disabled").And.Contains("schedules").And.Contains("memory");
        await Assert.That(preview.Warning).DoesNotContain("private-token").And.DoesNotContain("private-project").And.DoesNotContain("execute-this");
    }

    /// <summary>Refuses ambiguous definitions before they can enter editable fields.</summary>
    /// <param name="json">The invalid definition.</param>
    /// <returns>The rejection assertion.</returns>
    [Test]
    [Arguments("[]")]
    [Arguments("{}")]
    [Arguments("{broken")]
    [Arguments("{\"name\":\"one\",\"Name\":\"two\"}")]
    [Arguments("{\"name\":\"one\",\"displayName\":\"two\"}")]
    [Arguments("{\"name\":\"one\",\"persona\":\"a\",\"instructions\":\"b\"}")]
    [Arguments("{\"name\":\"one\",\"prompt\":\"a\",\"task\":\"b\"}")]
    [Arguments("{\"name\":\"one\",\"settings\":{\"secret\":\"a\",\"SECRET\":\"b\"}}")]
    [Arguments("{\"name\":\"one\",\"prompt\":{\"command\":\"run\"}}")]
    [Arguments("{\"name\":\"one\",\"persona\":null}")]
    [Arguments("{\"name\":\"one\",\"prompt\":\"\\u0000\"}")]
    internal async Task RejectsAmbiguousOrExecutableFields(string json) =>
        await Assert.That(() => BotImport.Read(json)).Throws<InvalidOperationException>();

    /// <summary>UTF-8 and field limits prevent oversized previews even when character counts are small.</summary>
    /// <returns>The bounded input checks.</returns>
    [Test]
    internal async Task BoundsImportedText()
    {
        const int nameOverflow = 121;
        const int textOverflow = 16_385;
        const int utf8Overflow = 50_000;
        var oversizedName = new string('a', nameOverflow);
        var oversizedPrompt = new string('a', textOverflow);
        var oversizedUnknown = new string('\u4e2d', utf8Overflow);
        await Assert.That(() => BotImport.Read($"{{\"name\":\"{oversizedName}\"}}")).Throws<InvalidOperationException>();
        await Assert.That(() => BotImport.Read($"{{\"name\":\"bot\",\"prompt\":\"{oversizedPrompt}\"}}")).Throws<InvalidOperationException>();
        await Assert.That(() => BotImport.Read($"{{\"name\":\"bot\",\"unknown\":\"{oversizedUnknown}\"}}")).Throws<InvalidOperationException>();
    }
}
