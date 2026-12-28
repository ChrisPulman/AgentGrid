// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Browser;

namespace AgentGrid.Tests;

/// <summary>Checks boundaries of the application-owned Chromium launcher.</summary>
internal sealed class BrowserProcessTests
{
    /// <summary>A fresh browser UUID is accepted only on the generated loopback endpoint.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task BrowserEndpointIsLoopback()
    {
        var id = Guid.NewGuid();
        var endpoint = BrowserProcess.ParseEndpoint($"43123\n/devtools/browser/{id}\n");
        await Assert.That(endpoint?.AbsoluteUri).IsEqualTo($"ws://127.0.0.1:43123/devtools/browser/{id}");
    }

    /// <summary>Malformed or target-level debugging endpoints cannot redirect the launcher.</summary>
    /// <param name="content">An invalid port-file payload.</param>
    /// <returns>The test operation.</returns>
    [Test]
    [Arguments("0\n/devtools/browser/11111111-1111-1111-1111-111111111111")]
    [Arguments("65536\n/devtools/browser/11111111-1111-1111-1111-111111111111")]
    [Arguments("9222\n/devtools/page/11111111-1111-1111-1111-111111111111")]
    [Arguments("9222\nws://example.org/devtools/browser/11111111-1111-1111-1111-111111111111")]
    [Arguments("9222\n/devtools/browser/11111111-1111-1111-1111-111111111111?redirect=evil")]
    [Arguments("9222\n/devtools/browser/invalid")]
    [Arguments("9222")]
    [Arguments("9222\n/devtools/browser/11111111-1111-1111-1111-111111111111\nextra")]
    internal async Task InvalidEndpointIsRejected(string content) =>
        await Assert.That(BrowserProcess.ParseEndpoint(content)).IsNull();

    /// <summary>Commands resolved through PATH never run.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task RelativeExecutableIsRejected()
    {
        await using var process = new BrowserProcess();
        await Assert.That(async () => await process.StartAsync("chrome", Path.GetTempPath(), CancellationToken.None)).Throws<ArgumentException>();
    }

    /// <summary>A browser-shaped executable cannot open an unowned profile.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task PersonalProfileIsRejectedBeforeLaunch()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"agentgrid-browser-test-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(folder);
        var unixName = OperatingSystem.IsMacOS() ? "Chromium" : "chromium";
        var name = OperatingSystem.IsWindows() ? "chrome.exe" : unixName;
        var executable = Path.Combine(folder, name);
        await File.WriteAllTextAsync(executable, "not an executable");
        try
        {
            await using var process = new BrowserProcess();
            await Assert.That(async () => await process.StartAsync(executable, folder, CancellationToken.None)).Throws<IOException>();
            await Assert.That(File.Exists(Path.Combine(folder, ".agentgrid-browser.lock"))).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Disposal permanently prevents another child from starting.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task DisposedLauncherCannotRestart()
    {
        var process = new BrowserProcess();
        await process.DisposeAsync();
        await process.DisposeAsync();
        await Assert.That(async () => await process.StartAsync("chrome", Path.GetTempPath(), CancellationToken.None)).Throws<ObjectDisposedException>();
    }
}
