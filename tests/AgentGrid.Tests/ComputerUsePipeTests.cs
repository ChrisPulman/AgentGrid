// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Desktop;

namespace AgentGrid.Tests;

/// <summary>Checks the private MCP connection and owner-selected actions.</summary>
internal sealed class ComputerUsePipeTests
{
    /// <summary>Only the restricted mode runs and credential variables cannot propagate.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PrivateChild()
    {
        var path = Path.Combine(Path.GetTempPath(), "sample");
        var start = ComputerUsePipe.Prepare(path);
        await Assert.That(start.ArgumentList.Count).IsEqualTo(1);
        await Assert.That(start.ArgumentList[0]).IsEqualTo("--agentgrid-testing");
        await Assert.That(start.Environment.ContainsKey("GH_TOKEN")).IsFalse();
        await Assert.That(start.Environment.ContainsKey("DOTNET_STARTUP_HOOKS")).IsFalse();
        await Assert.That(start.UseShellExecute).IsFalse();
        await Assert.That(start.CreateNoWindow).IsTrue();
    }

    /// <summary>An unrelated response cannot satisfy a request.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsOtherReplies()
    {
        await using var stream = new MemoryStream("{\"jsonrpc\":\"2.0\",\"id\":42,\"result\":{}}\n"u8.ToArray());
        await Assert.That(() => ComputerUsePipe.ResponseAsync(stream, 1, CancellationToken.None)).Throws<InvalidDataException>();
        using var failure = JsonDocument.Parse("""{"isError":true,"content":[{"text":"private error"}]}""");
        await Assert.That(() => ComputerUsePipe.Content(failure.RootElement)).Throws<InvalidOperationException>();
    }

    /// <summary>A constructed capture does not give callers a grant.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsUnreviewedTargets()
    {
        var service = new ComputerUseService();
        var window = new DesktopTarget(1, 1, 1, "Fixture", "Review");
        var capture = new DesktopCapture(window, [], string.Empty, [new(1, "Sample", "id")]);
        await Assert.That(() => service.CaptureAsync(window, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => service.InvokeAsync(capture, 1, CancellationToken.None)).Throws<InvalidOperationException>();
    }
}
