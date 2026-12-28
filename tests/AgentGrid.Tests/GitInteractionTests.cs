// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests;

/// <summary>Verifies unattended Git processes without sending credentials or contacting a repository.</summary>
internal sealed class GitInteractionTests
{
    /// <summary>The protocol allowlist environment variable.</summary>
    private const string Protocols = "GIT_ALLOW_PROTOCOL";

    /// <summary>The network transport for the test.</summary>
    private const string Https = "https";

    /// <summary>The catalog never launches HTTPS helpers, even if the parent environment allowed them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CatalogRejectsTransport()
    {
        var info = new ProcessStartInfo("git", ["ls-remote", "https://127.0.0.1:1/unreachable"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        info.Environment[Protocols] = Https;
        info.Environment["LC_ALL"] = "C";
        GitInteraction.Configure(info, catalogCheck: true);
        const int timeoutSeconds = 10;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var result = await ToolProcess.RunAsync(info, timeout.Token);
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Problem).Contains("transport 'https' not allowed");
    }

    /// <summary>Task commands retain the configured transport policy without opening a credential window.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RegularTaskKeepsTransport()
    {
        var info = new ProcessStartInfo("git");
        info.Environment[Protocols] = Https;
        info.Environment["GIT_ASKPASS"] = "gui";
        info.Environment["SSH_ASKPASS"] = "gui";
        GitInteraction.Configure(info);
        await Assert.That(info.CreateNoWindow).IsTrue();
        await Assert.That(info.UseShellExecute).IsFalse();
        await Assert.That(info.Environment[Protocols]).IsEqualTo(Https);
        await Assert.That(info.Environment["GIT_ASKPASS"]).IsEqualTo(string.Empty);
        await Assert.That(info.Environment.ContainsKey("SSH_ASKPASS")).IsFalse();
        await Assert.That(info.Environment["GCM_INTERACTIVE"]).IsEqualTo("never");
        await Assert.That(info.Environment["GIT_TERMINAL_PROMPT"]).IsEqualTo("0");
    }

    /// <summary>Startup failure and missing stderr produce useful diagnostics without dumping stdout.</summary>
    /// <param name="code">The failed exit status.</param>
    /// <param name="expected">The actionable status.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(unchecked((int)0xC0000142), "0xC0000142")]
    [Arguments(1, "exit code 1")]
    internal async Task ReportsFailure(int code, string expected)
    {
        var result = new GitResult(code, "private payload", string.Empty);
        var error = await Assert.That(() => result.Require()).Throws<InvalidOperationException>();
        await Assert.That(error!.Message).Contains(expected);
        await Assert.That(error.Message).DoesNotContain("private payload");
    }
}
