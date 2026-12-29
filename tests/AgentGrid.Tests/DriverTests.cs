// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests the parts that talk to agents.</summary>
internal sealed class DriverTests
{
    /// <summary>Git or provider argument for --settings.</summary>
    private const string SettingsSwitch = "--settings";

    /// <summary>The number in the sample.</summary>
    private const long SampleNumber = 7;

    /// <summary>The length of a line that needs a larger buffer.</summary>
    private const int LongLine = 200_000;

    /// <summary>How long a test waits for an agent that says nothing.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(0.1);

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

    /// <summary>Something else than a list has no elements, and never the ones of what follows.</summary>
    /// <param name="json">The JSON with the value.</param>
    /// <param name="expected">The number of elements.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"list":[],"next":[1]}""", 0)]
    [Arguments("""{"list":[1,[2,3],{"a":4},null,"b"],"next":[1]}""", 5)]
    [Arguments("""{"list":"text"}""", 0)]
    [Arguments("""{"list":"text","next":[1]}""", 0)]
    [Arguments("""{"list":{}}""", 0)]
    [Arguments("""{"list":{"a":1}}""", 0)]
    [Arguments("""{"list":null}""", 0)]
    [Arguments("""{"next":[1]}""", 0)]
    internal async Task OnlyListsHaveElements(string json, int expected) => await Assert.That(CountElements(Encoding.UTF8.GetBytes(json))).IsEqualTo(expected);

    /// <summary>A text that was cut in the middle of an emoji is read, and only that character is lost.</summary>
    /// <param name="length">How much text is before it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(LongLine)]
    internal async Task HalfCharacterDoesNoHarm(int length)
    {
        var before = new string('z', length);
        var sink = new RecordingSink(true);
        var text = Stream(Encoding.UTF8.GetBytes($$"""{"text":"{{before}}a\\\"\/\n\u00e9 \ud83d\ude00 \ud83d"}"""), sink);
        await Assert.That(text).IsEqualTo($"{before}a\\\"/\n\u00e9 \ud83d\ude00 \ufffd");
        await Assert.That(sink.Answer.ToString()).IsEqualTo(text);
    }

    /// <summary>A wait that ends without a line loses nothing of the line that comes later.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EndOfAWaitLosesNothing()
    {
        var output = new Pipe();
        await using var agent = new AgentProcess(System.IO.Stream.Null, output.Reader.AsStream());
        await output.Writer.WriteAsync("fir"u8.ToArray());
        await Assert.That(await agent.ReadLineAsync(_patience, CancellationToken.None)).IsFalse();
        await output.Writer.WriteAsync("st\nsecond\n"u8.ToArray());
        await Assert.That(await agent.ReadLineAsync(null, CancellationToken.None)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(agent.Line.Span)).IsEqualTo("first");
        await Assert.That(await agent.ReadLineAsync(_patience, CancellationToken.None)).IsTrue();
        await Assert.That(Encoding.UTF8.GetString(agent.Line.Span)).IsEqualTo("second");
        await Assert.That(async () => await agent.ReadLineAsync(_patience, new(canceled: true))).Throws<OperationCanceledException>();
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
        await Assert.That(ClaudeDriver.CreateArguments(request)).Contains("acceptEdits").And.DoesNotContain("--model").And.DoesNotContain("--resume").And.Contains(SettingsSwitch);
        var full = ClaudeDriver.CreateArguments(request with { Model = "haiku", SessionId = "s", Effort = "low" });
        await Assert.That(string.Join(' ', full)).Contains("--model haiku --effort low").And.EndsWith("--resume s");
    }

    /// <summary>Claude's attribution overrides compose with workflow settings.</summary>
    /// <param name="ultracode">Whether the workflow is enabled.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ClaudeAttributionIsDisabled(bool ultracode)
    {
        var request = new RunRequest(Guid.Empty, "a", "b", string.Empty, string.Empty, PermissionLevel.Full, ".", string.Empty, "go", string.Empty, Guid.Empty, 0) { IsUltracode = ultracode };
        var arguments = ClaudeDriver.CreateArguments(request);
        await Assert.That(arguments.FindAll(static value => value == SettingsSwitch).Count).IsEqualTo(1);
        using var settings = JsonDocument.Parse(arguments[arguments.IndexOf(SettingsSwitch) + 1]);
        var attribution = settings.RootElement.GetProperty("attribution");
        await Assert.That(attribution.GetProperty("commit").GetString()).IsEqualTo(string.Empty);
        await Assert.That(attribution.GetProperty("pr").GetString()).IsEqualTo(string.Empty);
        await Assert.That(attribution.GetProperty("sessionUrl").GetBoolean()).IsFalse();
        await Assert.That(settings.RootElement.TryGetProperty(nameof(ultracode), out _)).IsEqualTo(ultracode);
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

    /// <summary>A list ends, also when an agent sends something else in its place.</summary>
    /// <param name="json">The value.</param>
    /// <param name="expected">The number of its elements, with those of the lists in it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""["a",["b","c"],{"d":[1]},null,5]""", 7)]
    [Arguments("[]", 0)]
    [Arguments("\"text\"", 0)]
    [Arguments("""{"a":["b"],"c":1}""", 0)]
    [Arguments("null", 0)]
    [Arguments("12", 0)]
    internal async Task ListEnds(string json, int expected)
    {
        var bytes = Encoding.UTF8.GetBytes($$"""{"list":{{json}},"other":["x"]}""");
        await Assert.That(CountAll(new JsonCursor(bytes)["list"u8])).IsEqualTo(expected);
    }

    /// <summary>Counts the elements of a list. A cursor that never ends stops the count.</summary>
    /// <param name="json">The JSON with the list.</param>
    /// <returns>The number.</returns>
    private static int CountElements(ReadOnlySpan<byte> json)
    {
        var list = new JsonCursor(json)["list"u8];
        var count = 0;
        while (count < json.Length && list.MoveNext(out _))
        {
            count++;
        }

        return count;
    }

    /// <summary>Reads a text in both ways.</summary>
    /// <param name="json">The JSON with the text.</param>
    /// <param name="sink">Receives the text.</param>
    /// <returns>The text.</returns>
    private static string Stream(ReadOnlySpan<byte> json, RecordingSink sink)
    {
        var text = new JsonCursor(json)["text"u8];
        text.Stream(sink, OutputChannel.Answer);
        return text.GetString();
    }

    /// <summary>Reads the sample.</summary>
    /// <param name="json">The sample.</param>
    /// <returns>The values.</returns>
    private static (string Text, long Number, bool Missing, string[] Items) Read(ReadOnlySpan<byte> json)
    {
        var outer = new JsonCursor(json)["outer"u8];
        return (outer["text"u8].GetString(), outer["number"u8].GetInt64(), outer["none"u8]["deeper"u8].Exists, JsonLists.ReadStrings(outer["list"u8]));
    }

    /// <summary>Counts the elements of a list and of the lists in it.</summary>
    /// <param name="list">The list.</param>
    /// <returns>The number.</returns>
    private static int CountAll(JsonCursor list)
    {
        var count = 0;
        while (list.MoveNext(out var element))
        {
            count += 1 + CountAll(element);
        }

        return count;
    }
}
