// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks update isolation, publisher compatibility and explicit trust.</summary>
internal sealed class DevelopmentPreviewTests
{
    /// <summary>The test archive.</summary>
    private const string Archive = "frontend.zip";

    /// <summary>A release candidate fixture.</summary>
    private const string Candidate = "99.2.0-preview.1";

    /// <summary>Checks the release channel and rejects an incompatible signed protocol.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ProtocolAndChannel()
    {
        using var publisher = new TestPublisher();
        var files = TestPrograms.Describe();
        using var release = new ReleaseViewModel(null);
        var preview = new UpdateLibrary(publisher.Pack(Candidate, files), string.Empty, string.Empty, static (_, _) => throw new InvalidOperationException());
        await Assert.That(release.Compatible(preview)).IsFalse();
        release.Preview = true;
        await Assert.That(release.Compatible(preview)).IsTrue();
        var list = preview.Package.List with { Protocol = ProtocolLimits.Version + 1 };
        var signed = publisher.Sign(JsonSerializer.SerializeToUtf8Bytes(list, UpdateJsonContext.Default.UpdateList));
        var newer = new UpdateLibrary(UpdatePackage.Read(signed, publisher.Trust), string.Empty, string.Empty, static (_, _) => throw new InvalidOperationException());
        await Assert.That(release.Compatible(newer)).IsFalse();
    }

    /// <summary>Switching channels invalidates the current offer immediately.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClearsOffer()
    {
        using var release = new ReleaseViewModel(null)
        {
            Source = new(
                string.Empty,
                static (_, _) => Task.FromResult<Uri?>(new($"https://github.com/ChrisPulman/AgentGrid/releases/tag/v{TestPublisher.Newer}")),
                static (_, _) => throw new InvalidOperationException(),
                UpdateTrust.BuiltIn),
        };
        await release.CheckAsync();
        await Assert.That(release.IsShown).IsTrue();
        release.Preview = true;
        await Assert.That(release.IsNewer).IsFalse();
        await Assert.That(release.IsShown).IsFalse();
    }

    /// <summary>Exercises the real Linux desktop startup without an X server.</summary>
    /// <returns>The process checks.</returns>
    [Test]
    internal async Task MissingDisplay()
    {
        Skip.Unless(OperatingSystem.IsLinux(), "The X display is specific to Linux.");
        using var folder = new TestFolder();
        const int displayUnavailable = 3;
        const int startupSeconds = 30;
        var desktop = Path.Combine(AppContext.BaseDirectory, "AgentGrid.dll");
        var start = new ProcessStartInfo("dotnet", [desktop, "--isolated-frontend"]) { RedirectStandardError = true, UseShellExecute = false };
        start.Environment[AgentGridPaths.HomeVariable] = folder.Path;
        _ = start.Environment.Remove("DISPLAY");
        _ = start.Environment.Remove("WAYLAND_DISPLAY");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(startupSeconds));
        using var child = Process.Start(start)!;
        try
        {
            var error = child.StandardError.ReadToEndAsync(timeout.Token);
            var status = await child.WaitForExitStatusAsync(timeout.Token);
            await Assert.That(status.ExitCode).IsEqualTo(displayUnavailable);
            await Assert.That(await error).Contains("XWayland").And.Contains("DISPLAY").And.Contains("agentgrid-node");
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(true);
            }
        }
    }

    /// <summary>Launches only the verified executable in a disposable profile and propagates child failure.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IsolatedChild()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, Archive);
        var digest = await PackAsync(path, ProtocolLimits.Version);
        string? home = null;
        var program = string.Empty;
        var result = await DevelopmentPreview.RunAsync(path, digest, async info =>
        {
            home = info.Environment[AgentGridPaths.HomeVariable];
            program = info.FileName;
            await Assert.That(info.UseShellExecute).IsFalse();
            await Assert.That(info.ArgumentList).Contains("--isolated-frontend");
            await Assert.That(File.Exists(program)).IsTrue();
            await Assert.That(Directory.Exists(home)).IsTrue();
            await Assert.That(home).IsNotEqualTo(AgentGridPaths.Home);
            return 1;
        });
        await Assert.That(result).IsEqualTo(1);
        await Assert.That(program).IsNotEmpty();
        await Assert.That(Directory.Exists(home)).IsFalse();
        await Assert.That(File.Exists(program)).IsFalse();
        await Assert.That(File.Exists(path)).IsTrue();
    }

    /// <summary>Invalid pins, protocol mismatches and escaping paths cannot execute a child.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnsafeBuilds()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, Archive);
        var digest = await PackAsync(path, ProtocolLimits.Version + 1);
        await RejectAsync(path, digest);
        await RejectAsync(path, string.Empty);
        var unsafePath = Path.Combine(folder.Path, "unsafe.zip");
        await RejectAsync(unsafePath, await PackAsync(unsafePath, ProtocolLimits.Version, escape: true));
        var changed = Path.Combine(folder.Path, "changed.zip");
        _ = await PackAsync(changed, ProtocolLimits.Version);
        await RejectAsync(changed, digest);
    }

    /// <summary>Verifies rejection before a process can start.</summary>
    /// <param name="path">The ZIP file.</param>
    /// <param name="digest">The trusted pin.</param>
    /// <returns>The assertion.</returns>
    private static async Task RejectAsync(string path, string digest)
    {
        var launched = false;
        var result = await DevelopmentPreview.RunAsync(path, digest, _ =>
        {
            launched = true;
            return Task.FromResult(0);
        });
        await Assert.That(launched).IsFalse();
        await Assert.That(result).IsNotEqualTo(0);
    }

    /// <summary>Writes a disposable desktop archive.</summary>
    /// <param name="path">The ZIP path.</param>
    /// <param name="protocol">The declared protocol.</param>
    /// <param name="escape">Whether to include a traversal entry.</param>
    /// <returns>The trusted digest.</returns>
    private static async Task<string> PackAsync(string path, int protocol, bool escape = false)
    {
        await using (var archive = await ZipFile.OpenAsync(path, ZipArchiveMode.Create))
        {
            _ = archive.CreateEntry(OperatingSystem.IsWindows() ? "AgentGrid.exe" : "AgentGrid");
            if (escape)
            {
                _ = archive.CreateEntry("../escape");
            }

            await using var writer = new StreamWriter(await archive.CreateEntry("agentgrid-preview.txt").OpenAsync());
            await writer.WriteAsync($"{RuntimeInformation.RuntimeIdentifier}/{protocol}");
        }

        return Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path)));
    }
}
