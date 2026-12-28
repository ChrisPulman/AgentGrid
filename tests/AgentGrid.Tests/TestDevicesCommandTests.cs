// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Node;

namespace AgentGrid.Tests;

/// <summary>Checks device command validation and wire requests.</summary>
internal sealed class TestDevicesCommandTests
{
    /// <summary>Read only status operation.</summary>
    private const string Status = "status";

    /// <summary>A dispatch that should not be called.</summary>
    private const string Unexpected = "OK unexpected";

    /// <summary>Malformed command exit status.</summary>
    private const int InvalidArguments = 2;

    /// <summary>Valid operations send the exact request and session capability.</summary>
    /// <param name="command">Command words.</param>
    /// <param name="expected">Expected wire request.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Status, "device.status")]
    [Arguments("tap 0 42", "device.tap 0 42")]
    [Arguments("swipe 0 1 2 3", "device.swipe 0 1 2 3")]
    [Arguments("frame", "device.frame")]
    [Arguments("back", "device.back")]
    [Arguments("home", "device.home")]
    [Arguments("recents", "device.recents")]
    [Arguments("hold 30 75", "device.hold 30 75")]
    [Arguments("portrait", "device.portrait")]
    [Arguments("landscape", "device.landscape")]
    internal async Task ValidCommandsReachTestDevice(string command, string expected)
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        string? actualPipe = null;
        string? actualSecret = null;
        string? request = null;
        await using var output = new StringWriter();
        var code = await TestDevicesCommand.RunAsync(
            command.Split(' '),
            output,
            $"{pipe}.{secret}",
            (p, s, text, _) =>
            {
                actualPipe = p;
                actualSecret = s;
                request = text;
                return Task.FromResult("OK ready");
                },
            CancellationToken.None);
        await Assert.That(code).IsEqualTo(0);
        await Assert.That(actualPipe).IsEqualTo(pipe);
        await Assert.That(actualSecret).IsEqualTo(secret);
        await Assert.That(request).IsEqualTo(expected);
        await Assert.That(output.ToString().Trim()).IsEqualTo("ready");
    }

    /// <summary>Malformed commands never contact the device.</summary>
    /// <param name="command">Invalid command words.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("status extra")]
    [Arguments("invoke")]
    [Arguments("invoke 0")]
    [Arguments("invoke -1")]
    [Arguments("invoke +1")]
    [Arguments("invoke 2147483648")]
    [Arguments("tap 1 extra")]
    [Arguments("tap -1 0")]
    [Arguments("tap 2147483648 0")]
    [Arguments("allow")]
    [Arguments("revoke Alice")]
    [Arguments("inspect")]
    internal async Task InvalidArgumentsStayLocal(string command)
    {
        await using var output = new StringWriter();
        var called = false;
        var code = await TestDevicesCommand.RunAsync(
            command.Split(' '),
            output,
            $"{Guid.NewGuid():N}.{Secrets.CreateToken()}",
            (_, _, _, _) =>
            {
                called = true;
                return Task.FromResult(Unexpected);
                },
            CancellationToken.None);
        await Assert.That(code).IsEqualTo(InvalidArguments);
        await Assert.That(called).IsFalse();
    }

    /// <summary>Missing and malformed capabilities never reach the transport.</summary>
    /// <param name="credential">Invalid capability.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(null)]
    [Arguments("owner-secret")]
    [Arguments("00000000000000000000000000000000.invalid")]
    internal async Task RejectsInvalidCapability(string? credential)
    {
        await using var output = new StringWriter();
        var called = false;
        var code = await TestDevicesCommand.RunAsync(
            [Status],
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
        await Assert.That(output.ToString().Trim()).IsEqualTo("Test device access is unavailable for this session.");
    }

    /// <summary>Server errors strip framing and redact the capability secret.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ErrorResponseIsRedacted()
    {
        var credential = $"{Guid.NewGuid():N}.{Secrets.CreateToken()}";
        await using var output = new StringWriter();
        var code = await TestDevicesCommand.RunAsync([Status], output, credential, static (_, secret, _, _) => Task.FromResult($"ERROR denied {secret}"), CancellationToken.None);
        await Assert.That(code).IsEqualTo(1);
        await Assert.That(output.ToString().Trim()).IsEqualTo("denied [redacted]");
    }

    /// <summary>Cancellation stops before contacting the pipe.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationStopsCommand()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var output = new StringWriter();
        var called = false;
        var code = await TestDevicesCommand.RunAsync(
            [Status],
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
