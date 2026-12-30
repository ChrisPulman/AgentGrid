// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Tests;

/// <summary>Checks installed emulator discovery independently of attached or booted transports.</summary>
internal sealed class LocalEmulatorsTests
{
    /// <summary>Android emulator tool fixture.</summary>
    private const string Android = "android";

    /// <summary>Simulator tool fixture.</summary>
    private const string Apple = "apple";

    /// <summary>Stopped AVDs and iOS simulators remain visible while unavailable runtimes are excluded.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task IncludesStoppedDevices()
    {
        var calls = new List<string>();
        Task<byte[]> Run(string executable, string[] arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            calls.Add(string.Join(' ', arguments));
            const string apple = """
                {"devices":{"com.apple.CoreSimulator.SimRuntime.iOS-26-0":[
                  {"name":"iPhone 17","state":"Shutdown","isAvailable":true},
                  {"name":"Missing runtime","state":"Shutdown","isAvailable":false}],
                  "com.apple.CoreSimulator.SimRuntime.watchOS-26-0":[
                  {"name":"Watch","state":"Booted","isAvailable":true}]}}
                """;
            return Task.FromResult(Encoding.UTF8.GetBytes(executable == Android ? "Pixel_9\r\nPixel_9\r\nINFO | diagnostic\r\n" : apple));
        }

        var names = await LocalEmulators.DiscoverAsync(Android, Apple, Run, CancellationToken.None);
        await Assert.That(string.Join('|', names)).IsEqualTo("Android · Pixel_9|iOS · iPhone 17 (Shutdown)");
        await Assert.That(string.Join('|', calls)).IsEqualTo("-list-avds|simctl list devices available --json");
    }

    /// <summary>Missing Android tooling does not hide an installed Apple inventory.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ToleratesMissingTool()
    {
        Func<string, string[], CancellationToken, Task<byte[]>> run = static (executable, _, _) =>
            executable == Android ? Task.FromException<byte[]>(new IOException("Missing")) : Task.FromResult("{}"u8.ToArray());
        var names = await LocalEmulators.DiscoverAsync(Android, Apple, run, CancellationToken.None);
        await Assert.That(names.Length).IsEqualTo(0);
    }

    /// <summary>Malformed optional JSON preserves the Android inventory.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ToleratesMalformedAppleInventory()
    {
        Func<string, string[], CancellationToken, Task<byte[]>> run = static (executable, _, _) =>
            Task.FromResult(Encoding.UTF8.GetBytes(executable == Android ? "Pixel" : "not JSON"));
        var names = await LocalEmulators.DiscoverAsync(Android, Apple, run, CancellationToken.None);
        await Assert.That(string.Join('|', names)).IsEqualTo("Android · Pixel");
    }

    /// <summary>Caller cancellation is preserved even when the optional tools are absent.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PreservesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(() => LocalEmulators.DiscoverAsync(null, null, static (_, _, _) => Task.FromResult(Array.Empty<byte>()), cancellation.Token)).Throws<OperationCanceledException>();
    }
}
