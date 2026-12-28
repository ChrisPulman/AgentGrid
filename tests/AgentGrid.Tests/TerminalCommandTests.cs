// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Wire;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks explicit terminal authority, bounded CLI operations and raw input delivery.</summary>
internal sealed class TerminalCommandTests
{
    /// <summary>The client-generated session option.</summary>
    private const string IdOption = "--id";

    /// <summary>The exact project option.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>The ordered input option.</summary>
    private const string SequenceOption = "--sequence";

    /// <summary>The explicit input option.</summary>
    private const string TextOption = "--text";

    /// <summary>The standard input option.</summary>
    private const string StdinOption = "--stdin";

    /// <summary>The terminal width option.</summary>
    private const string ColumnsOption = "--columns";

    /// <summary>The terminal height option.</summary>
    private const string RowsOption = "--rows";

    /// <summary>The raw input includes Enter and a control-key interrupt.</summary>
    private const string RawInput = "echo synthetic\r\u0003";

    /// <summary>A user-generated session id is stable and does not alter the supplied folder.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CreateRequiresAnExactProjectAndExplicitSession()
    {
        using var folder = new TestFolder();
        var id = Guid.NewGuid();
        var options = TerminalOptions.Parse([TerminalOptions.Create, IdOption, id.ToString(), DirectoryOption, folder.Path, "--local", "true"]);
        await Assert.That(options.Request.SessionId).IsEqualTo(id);
        await Assert.That(options.Request.Folder).IsEqualTo(folder.Path);
        await Assert.That(options.Request.Shell).IsEqualTo("default");
        await Assert.That(options.UsesLocal).IsTrue();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Create, IdOption, id.ToString(), DirectoryOption, "relative"])).Throws<ArgumentException>();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Create, DirectoryOption, folder.Path])).Throws<ArgumentException>();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Create, IdOption, Guid.Empty.ToString(), DirectoryOption, folder.Path])).Throws<ArgumentException>();
    }

    /// <summary>Unrelated, ambiguous and incomplete terminal options are rejected before connecting.</summary>
    /// <param name="option">The invalid option.</param>
    /// <param name="value">Its supplied value.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("--cursor", "-1")]
    [Arguments("--cursor", "9223372036854775808")]
    [Arguments("--timeout", "0")]
    [Arguments("--timeout", "301")]
    [Arguments("--text", "unexpected")]
    [Arguments("--wait", "maybe")]
    [Arguments("--unknown", "value")]
    internal async Task ReadRejectsInvalidOptions(string option, string value) =>
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Read, IdOption, Guid.NewGuid().ToString(), option, value])).Throws<ArgumentException>();

    /// <summary>Raw carriage returns remain input and sends require a positive sequence.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SendPreservesInputAndRequiresOneSource()
    {
        var id = Guid.NewGuid().ToString();
        var options = TerminalOptions.Parse([TerminalOptions.Send, IdOption, id, SequenceOption, "1", TextOption, RawInput]);
        await Assert.That(options.Request.Input).IsEqualTo(RawInput);
        await Assert.That(options.Request.Sequence).IsEqualTo(1);
        await Assert.That(options.UsesStdin).IsFalse();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Send, IdOption, id, TextOption, RawInput])).Throws<ArgumentException>();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Send, IdOption, id, SequenceOption, "0", TextOption, RawInput])).Throws<ArgumentException>();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Send, IdOption, id, SequenceOption, "1", TextOption, RawInput, StdinOption, "true"])).Throws<ArgumentException>();
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Send, IdOption, id, SequenceOption, "1", StdinOption, "false"])).Throws<ArgumentException>();
    }

    /// <summary>Resizing requires both dimensions within host limits.</summary>
    /// <param name="columns">The supplied width.</param>
    /// <param name="rows">The supplied height.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("19", "30")]
    [Arguments("301", "30")]
    [Arguments("100", "4")]
    [Arguments("100", "101")]
    internal async Task ResizeRejectsInvalidDimensions(string columns, string rows) =>
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Resize, IdOption, Guid.NewGuid().ToString(), ColumnsOption, columns, RowsOption, rows])).Throws<ArgumentException>();

    /// <summary>The wait verb polls read without mutating the input sequence.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WaitPollsReadUntilOutputArrives()
    {
        const int Calls = 2;
        const long Cursor = 7;
        var id = Guid.NewGuid();
        var options = TerminalOptions.Parse([TerminalOptions.Wait, IdOption, id.ToString(), "--cursor", Cursor.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        var calls = new List<TerminalRequest>();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var reply = await TerminalExchange.RunAsync(
            options,
            TextReader.Null,
            (request, _) =>
            {
                calls.Add(request);
                return Task.FromResult(new TerminalReply { SessionId = id, Cursor = Cursor, Output = calls.Count == Calls ? "ready" : string.Empty, NextSequence = 1 });
            },
            deadline.Token);
        await Assert.That(calls.Count).IsEqualTo(Calls);
        await Assert.That(Array.TrueForAll(calls.ToArray(), static request => request.Operation == TerminalOptions.Read && request.Sequence == 0)).IsTrue();
        await Assert.That(calls[0].Cursor).IsEqualTo(Cursor);
        await Assert.That(reply.Output).IsEqualTo("ready");
    }

    /// <summary>Stdin input is read without trimming and sent exactly once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StdinPreservesRawInputAndSendSequence()
    {
        var id = Guid.NewGuid();
        var options = TerminalOptions.Parse([TerminalOptions.Send, IdOption, id.ToString(), SequenceOption, "1", StdinOption, "true"]);
        var calls = new List<TerminalRequest>();
        using var input = new StringReader(RawInput);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        _ = await TerminalExchange.RunAsync(
            options,
            input,
            (request, _) =>
            {
                calls.Add(request);
                return Task.FromResult(new TerminalReply { SessionId = id, NextSequence = request.Sequence + 1 });
            },
            deadline.Token);
        await Assert.That(calls.Count).IsEqualTo(1);
        await Assert.That(calls[0].Input).IsEqualTo(RawInput);
        await Assert.That(calls[0].Sequence).IsEqualTo(1);
    }

    /// <summary>Bounded stdin is rejected before an authenticated write is attempted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OversizedStdinNeverReachesTheNode()
    {
        const int OverLimit = (16 * 1024) + 1;
        var options = TerminalOptions.Parse([TerminalOptions.Send, IdOption, Guid.NewGuid().ToString(), SequenceOption, "1", StdinOption, "true"]);
        var calls = 0;
        using var input = new StringReader(new('x', OverLimit));
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await Assert.That(async () => await TerminalExchange.RunAsync(
            options,
            input,
            (_, _) =>
            {
                calls++;
                return Task.FromResult(new TerminalReply());
            },
            deadline.Token)).Throws<ArgumentException>();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Host denial and terminal closure stop polling immediately.</summary>
    /// <param name="error">The host denial text.</param>
    /// <param name="closed">Whether the terminal has ended.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("not authorized", false)]
    [Arguments("", true)]
    internal async Task WaitStopsOnDenialOrClosure(string error, bool closed)
    {
        var options = TerminalOptions.Parse([TerminalOptions.Wait, IdOption, Guid.NewGuid().ToString()]);
        var calls = 0;
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var reply = await TerminalExchange.RunAsync(
            options,
            TextReader.Null,
            (_, _) =>
            {
                calls++;
                return Task.FromResult(new TerminalReply { Error = error, Closed = closed });
            },
            deadline.Token);
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(reply.Error).IsEqualTo(error);
        await Assert.That(reply.Closed).IsEqualTo(closed);
    }

    /// <summary>Terminal JSON retains incremental cursor and truncation metadata.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TerminalRepliesHaveStableJsonFields()
    {
        const long Cursor = 12;
        const long NextSequence = 3;
        var id = Guid.NewGuid();
        await using var output = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        await TerminalCommand.WriteAsync(output, new() { SessionId = id, Output = RawInput, Cursor = Cursor, NextSequence = NextSequence, Truncated = true }, CancellationToken.None);
        using var json = JsonDocument.Parse(output.ToString());
        await Assert.That(json.RootElement.GetProperty("sessionId").GetGuid()).IsEqualTo(id);
        await Assert.That(json.RootElement.GetProperty(nameof(output)).GetString()).IsEqualTo(RawInput);
        await Assert.That(json.RootElement.GetProperty("cursor").GetInt64()).IsEqualTo(Cursor);
        await Assert.That(json.RootElement.GetProperty("nextSequence").GetInt64()).IsEqualTo(NextSequence);
        await Assert.That(json.RootElement.GetProperty("truncated").GetBoolean()).IsTrue();
    }

    /// <summary>Local consent commands do not read task credentials or stdin.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConsentCommandsAreLocalAndRejectRemoteOptions()
    {
        using var folder = new TestFolder();
        var allow = TerminalOptions.Parse([TerminalOptions.Allow, DirectoryOption, folder.Path]);
        var revoke = TerminalOptions.Parse([TerminalOptions.Revoke, DirectoryOption, folder.Path, "--master", "Paired Master"]);
        await Assert.That(allow.MasterName).IsEmpty();
        await Assert.That(revoke.MasterName).IsEqualTo("Paired Master");
        await Assert.That(TerminalConnection.ProfileVariable).IsEqualTo("AGENTGRID_TERMINAL_CONFIG");
        await Assert.That(() => TerminalOptions.Parse([TerminalOptions.Allow, DirectoryOption, folder.Path, "--config", "provider.json"])).Throws<ArgumentException>();
        await Assert.That(static () => TerminalOptions.Parse([TerminalOptions.Read, IdOption, Guid.NewGuid().ToString(), "--local", "true", "--config", "master.json"])).Throws<ArgumentException>();
    }

    /// <summary>The CLI uses the real paired gateway and loses terminal access after local revocation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CliRequiresProjectGrantAndRevocationEndsAccess()
    {
        await using var node = new TestNode("Terminal CLI host");
        using var workspace = new TestFolder();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var sink = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var id = Guid.NewGuid();
        var create = TerminalOptions.Parse([TerminalOptions.Create, IdOption, id.ToString(), DirectoryOption, workspace.Path]);
        await Assert.That(await TerminalCommand.RunAsync(node.Endpoint, create, TextReader.Null, sink, deadline.Token)).IsEqualTo(1);
        _ = sink.GetStringBuilder().Clear();
        await Assert.That(await TerminalCommand.RunAsync([TerminalOptions.Allow, DirectoryOption, workspace.Path], TextReader.Null, sink, node.Folder)).IsEqualTo(0);
        _ = sink.GetStringBuilder().Clear();
        try
        {
            await Assert.That(await TerminalCommand.RunAsync(node.Endpoint, create, TextReader.Null, sink, deadline.Token)).IsEqualTo(0);
            using var created = JsonDocument.Parse(sink.ToString());
            await Assert.That(created.RootElement.GetProperty("sessionId").GetGuid()).IsEqualTo(id);
            _ = sink.GetStringBuilder().Clear();
            await Assert.That(await TerminalCommand.RunAsync([TerminalOptions.Revoke, DirectoryOption, workspace.Path], TextReader.Null, sink, node.Folder)).IsEqualTo(0);
            _ = sink.GetStringBuilder().Clear();
            var read = TerminalOptions.Parse([TerminalOptions.Read, IdOption, id.ToString()]);
            await Assert.That(await TerminalCommand.RunAsync(node.Endpoint, read, TextReader.Null, sink, deadline.Token)).IsEqualTo(1);
            using var denied = JsonDocument.Parse(sink.ToString());
            await Assert.That(denied.RootElement.GetProperty("closed").GetBoolean()).IsTrue();
        }
        finally
        {
            _ = await TerminalCommand.RunAsync([TerminalOptions.Revoke, DirectoryOption, workspace.Path], TextReader.Null, sink, node.Folder);
        }
    }
}
