// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;
using AgentGrid.Core.Security;
using AgentGrid.Node;

namespace AgentGrid.Tests;

/// <summary>Checks browser command validation and wire requests.</summary>
internal sealed class BrowserCommandTests
{
    /// <summary>The response returned by a transport that must not be called.</summary>
    private const string Unexpected = "OK unexpected";

    /// <summary>The exit code for malformed commands.</summary>
    private const int UsageError = 2;

    /// <summary>Browser operations preserve their arguments and return only response payloads.</summary>
    /// <param name="command">Valid command words.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("status")]
    [Arguments("inspect")]
    [Arguments("navigate https://example.com/path?q=value")]
    [Arguments("click 10 20")]
    [Arguments("screenshot")]
    internal async Task ValidCommandsReachBrowser(string command)
    {
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter();
        var args = command.Split(' ');
        string? request = null;
        var code = await BrowserCommand.RunAsync(
            args,
            input,
            output,
            $"{Guid.NewGuid():N}.{Secrets.CreateToken()}",
            (_, _, text, _) =>
            {
                request = text;
                return Task.FromResult("OK aGVsbG8=");
            },
            CancellationToken.None);
        var expected = new JsonArray();
        foreach (var argument in args)
        {
            expected.Add(argument);
        }

        await Assert.That(code).IsEqualTo(0);
        await Assert.That(request).IsEqualTo(expected.ToJsonString());
        await Assert.That(output.ToString().Trim()).IsEqualTo("aGVsbG8=");
    }

    /// <summary>Typing preserves arbitrary text in a JSON array and uses only the session capability.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TypeReadsStandardInput()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        const string Text = "hello \"browser\"\nnext line";
        string? actualPipe = null;
        string? actualSecret = null;
        string? actualRequest = null;
        using var input = new StringReader(Text);
        await using var output = new StringWriter();
        var code = await BrowserCommand.RunAsync(
            ["type"],
            input,
            output,
            $"{pipe}.{secret}",
            (p, s, request, _) =>
            {
                actualPipe = p;
                actualSecret = s;
                actualRequest = request;
                return Task.FromResult("OK typed");
            },
            CancellationToken.None);
        await Assert.That(code).IsEqualTo(0);
        await Assert.That(actualPipe).IsEqualTo(pipe);
        await Assert.That(actualSecret).IsEqualTo(secret);
        await Assert.That(JsonNode.Parse(actualRequest!)![1]!.GetValue<string>()).IsEqualTo(Text);
        await Assert.That(output.ToString().Trim()).IsEqualTo("typed");
    }

    /// <summary>Malformed commands never contact the browser.</summary>
    /// <param name="command">Invalid command.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("navigate file:///secret")]
    [Arguments("click -1 20")]
    [Arguments("click 1 nope")]
    [Arguments("type secret")]
    [Arguments("status extra")]
    [Arguments("unknown")]
    internal async Task InvalidArgumentsStayLocal(string command)
    {
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter();
        var called = false;
        var code = await BrowserCommand.RunAsync(
            command.Split(' '),
            input,
            output,
            $"{Guid.NewGuid():N}.{Secrets.CreateToken()}",
            (_, _, _, _) =>
            {
                called = true;
                return Task.FromResult(Unexpected);
            },
            CancellationToken.None);
        await Assert.That(code).IsEqualTo(UsageError);
        await Assert.That(called).IsFalse();
    }

    /// <summary>Only a generated session capability is accepted.</summary>
    /// <param name="credential">Missing or malformed capability.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(null)]
    [Arguments("owner-secret")]
    [Arguments("00000000000000000000000000000000.invalid")]
    internal async Task RejectsInvalidCapability(string? credential)
    {
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter();
        var called = false;
        var code = await BrowserCommand.RunAsync(
            ["status"],
            input,
            output,
            credential,
            (_, _, _, _) =>
            {
                called = true;
                return Task.FromResult(Unexpected);
            },
            CancellationToken.None);
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(called).IsFalse();
        await Assert.That(output.ToString().Trim()).IsEqualTo("Browser access is unavailable for this session.");
    }

    /// <summary>Server errors strip framing and redact capabilities.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ErrorResponseIsRedacted()
    {
        var credential = $"{Guid.NewGuid():N}.{Secrets.CreateToken()}";
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter();
        var code = await BrowserCommand.RunAsync(["inspect"], input, output, credential, static (_, secret, _, _) => Task.FromResult($"ERROR denied {secret}"), CancellationToken.None);
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(output.ToString().Trim()).IsEqualTo("denied [redacted]");
    }

    /// <summary>Cancellation stops before reading input or contacting the pipe.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationStopsCommand()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter();
        var called = false;
        var code = await BrowserCommand.RunAsync(
            ["screenshot"],
            input,
            output,
            $"{Guid.NewGuid():N}.{Secrets.CreateToken()}",
            (_, _, _, _) =>
            {
                called = true;
                return Task.FromResult(Unexpected);
            },
            cancellation.Token);
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(called).IsFalse();
    }
}
