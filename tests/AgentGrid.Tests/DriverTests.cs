// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests the parts that talk to agents.</summary>
internal sealed class DriverTests
{
    /// <summary>The number in the sample.</summary>
    private const long SampleNumber = 7;

    /// <summary>The length of a line that needs a larger buffer.</summary>
    private const int LongLine = 200_000;

    /// <summary>Values are found in nested JSON, and missing ones are empty.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CursorFindsValues()
    {
        var (text, number, missing, items) = Read("""{"skip":{"a":[1,{"b":2}]},"outer":{"text":"a\"b","number":7,"list":["x","y"]}}"""u8);
        await Assert.That(text).IsEqualTo("a\"b");
        await Assert.That(number).IsEqualTo(SampleNumber);
        await Assert.That(missing).IsFalse();
        await Assert.That(items).IsEquivalentTo(["x", "y"]);
    }

    /// <summary>Lines are split no matter how the bytes arrive.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReaderSplitsLines()
    {
        var large = new string('z', LongLine);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"one\r\ntwo\n{large}\nlast"));
        using var reader = new LineReader(stream);
        List<string> lines = [];
        while (await reader.ReadAsync(CancellationToken.None))
        {
            lines.Add(Encoding.UTF8.GetString(reader.Line.Span).TrimEnd('\r'));
        }

        await Assert.That(lines).IsEquivalentTo(["one", "two", large, "last"]);
    }

    /// <summary>The request decides Claude's arguments, and the default model stays the node's own.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudeArgumentsFollowTheRequest()
    {
        var request = new RunRequest(Guid.Empty, "a", "b", string.Empty, string.Empty, PermissionLevel.AutoEdit, ".", string.Empty, "go", string.Empty, Guid.Empty, 0);
        await Assert.That(ClaudeDriver.CreateArguments(request)).Contains("acceptEdits").And.DoesNotContain("--model").And.DoesNotContain("--resume");
        var full = ClaudeDriver.CreateArguments(request with { Model = "haiku", SessionId = "s", Effort = "low" });
        await Assert.That(string.Join(' ', full)).EndsWith("--model haiku --effort low --resume s");
    }

    /// <summary>Several agents that answer at once are all published.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuickAnswersAreAllPublished()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        LocalAgent[] agents = [new() { Kind = AgentKind.Claude, Path = "one" }, new() { Kind = AgentKind.Codex, Path = "two" }, new() { Kind = AgentKind.Copilot, Path = "three" }];
        store.SaveSettings(new() { DefaultFolder = folder.Path, Agents = agents });
        IAgentDriver[] drivers = [new GuideDriver(AgentKind.Claude, Task.CompletedTask), new GuideDriver(AgentKind.Codex, Task.CompletedTask), new GuideDriver(AgentKind.Copilot, Task.CompletedTask)];
        using var catalog = new AgentCatalog(store, new(store), drivers, TimeProvider.System);
        AgentInstallation[] found = [];
        using var subscription = catalog.Installations.Subscribe(value => found = value);
        await catalog.RefreshAsync(CancellationToken.None);
        await Assert.That(found.Length).IsEqualTo(agents.Length);
        await Assert.That(Array.TrueForAll(found, static agent => agent.IsUsable)).IsTrue();
    }

    /// <summary>Values that an agent's command line could misread are refused.</summary>
    /// <param name="value">The value.</param>
    /// <param name="isSafe">Whether it is safe.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("claude-opus-4-5[1m]", true)]
    [Arguments("", true)]
    [Arguments("--dangerously-skip-permissions", false)]
    [Arguments("a & calc", false)]
    [Arguments("%PATH%", false)]
    internal async Task UnsafeArgumentsAreRefused(string value, bool isSafe) => await Assert.That(ArgumentGuard.IsSafe(value)).IsEqualTo(isSafe);

    /// <summary>Reads the sample.</summary>
    /// <param name="json">The sample.</param>
    /// <returns>The values.</returns>
    private static (string Text, long Number, bool Missing, string[] Items) Read(ReadOnlySpan<byte> json)
    {
        var outer = new JsonCursor(json)["outer"u8];
        return (outer["text"u8].GetString(), outer["number"u8].GetInt64(), outer["none"u8]["deeper"u8].Exists, JsonLists.ReadStrings(outer["list"u8]));
    }
}
