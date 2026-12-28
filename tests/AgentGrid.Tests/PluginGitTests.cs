// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.App.Plugins;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests;

/// <summary>Checks pinned Git validation and real object-only manifest reads.</summary>
internal sealed class PluginGitTests
{
    /// <summary>A syntactically valid pin used for validation-only cases.</summary>
    private const string Pin = "0123456789abcdef0123456789abcdef01234567";

    /// <summary>Rejects unsafe transports and ambiguous URLs before invoking Git.</summary>
    /// <param name="url">The rejected URL.</param>
    /// <returns>The rejection assertion.</returns>
    [Test]
    [Arguments("http://example.com/repo")]
    [Arguments("file:///tmp/repo")]
    [Arguments("ssh://example.com/repo")]
    [Arguments("https://user:secret@example.com/repo")]
    [Arguments("https://example.com/repo?token=secret")]
    [Arguments("https://example.com/repo#main")]
    [Arguments("https://example.com/repo?")]
    [Arguments("https://example.com/repo#")]
    [Arguments("--upload-pack=evil")]
    internal async Task RejectsUnsafeUrl(string url) =>
        await Assert.That(async () => await PluginGit.ReadAsync(url, Pin, CancellationToken.None)).Throws<IOException>();

    /// <summary>Rejects mutable names and abbreviated or malformed pins.</summary>
    /// <param name="pin">The rejected pin.</param>
    /// <returns>The rejection assertion.</returns>
    [Test]
    [Arguments("main")]
    [Arguments("0123456")]
    [Arguments("0123456789abcdef0123456789abcdef0123456g")]
    [Arguments("--help")]
    internal async Task RejectsMutablePin(string pin) =>
        await Assert.That(async () => await PluginGit.ReadAsync("https://example.com/repo", pin, CancellationToken.None)).Throws<IOException>();

    /// <summary>Cancellation prevents starting a network operation.</summary>
    /// <returns>The cancellation assertion.</returns>
    [Test]
    internal async Task HonorsCancellation() =>
        await Assert.That(static async () => await PluginGit.ReadAsync("https://example.com/repo", Pin, new(true))).Throws<OperationCanceledException>();

    /// <summary>Reads exactly the pinned regular blob from a real bare repository.</summary>
    /// <returns>The content assertion.</returns>
    [Test]
    internal async Task ReadsPinnedBareBlob()
    {
        var root = Directory.CreateTempSubdirectory("agentgrid-plugin-test-").FullName;
        try
        {
            var pin = await CreateCommitAsync(root, "100644", "{\"name\":\"example\"}");
            await Assert.That(await PluginGit.ReadFromBareRepositoryAsync(root, pin, CancellationToken.None)).IsEqualTo("{\"name\":\"example\"}");
            await Assert.That(File.Exists(Path.Combine(root, "agentgrid-plugin.json"))).IsFalse();
        }
        finally
        {
            Workspaces.DeleteFolder(new(root));
        }
    }

    /// <summary>Rejects oversized blobs and symbolic links without checkout.</summary>
    /// <param name="mode">The tree entry mode.</param>
    /// <param name="length">The blob size.</param>
    /// <returns>The rejection assertion.</returns>
    [Test]
    [Arguments("100644", 65_537)]
    [Arguments("120000", 20)]
    internal async Task RejectsUnsafeBlob(string mode, int length)
    {
        var root = Directory.CreateTempSubdirectory("agentgrid-plugin-test-").FullName;
        try
        {
            var pin = await CreateCommitAsync(root, mode, new('x', length));
            await Assert.That(async () => await PluginGit.ReadFromBareRepositoryAsync(root, pin, CancellationToken.None)).Throws<IOException>();
        }
        finally
        {
            Workspaces.DeleteFolder(new(root));
        }
    }

    /// <summary>Creates a fixture commit directly from Git objects.</summary>
    /// <param name="root">The bare fixture directory.</param>
    /// <param name="mode">The manifest mode.</param>
    /// <param name="content">The manifest content.</param>
    /// <returns>The fixture commit identifier.</returns>
    private static async Task<string> CreateCommitAsync(string root, string mode, string content)
    {
        await GitAsync(root, string.Empty, "init", "--bare", "--template=", ".");
        var blob = await GitAsync(root, content, "hash-object", "-w", "--stdin");
        var tree = await GitAsync(root, $"{mode} blob {blob}\tagentgrid-plugin.json\n", "mktree");
        return await GitAsync(root, "fixture\n", "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit-tree", tree);
    }

    /// <summary>Runs a local Git fixture command with literal arguments.</summary>
    /// <param name="root">The fixture working directory.</param>
    /// <param name="input">The object input.</param>
    /// <param name="arguments">The command arguments.</param>
    /// <returns>The trimmed command output.</returns>
    /// <exception cref="IOException">Git cannot start or rejects a fixture operation.</exception>
    private static async Task<string> GitAsync(string root, string input, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new IOException("Git fixture could not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var status = await process.WaitForExitStatusAsync(CancellationToken.None);
        if (status.ExitCode != 0)
        {
            throw new IOException(await error);
        }

        return (await output).Trim();
    }
}
