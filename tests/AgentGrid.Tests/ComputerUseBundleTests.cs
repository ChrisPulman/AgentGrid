// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Desktop;

namespace AgentGrid.Tests;

/// <summary>Checks the trust boundary around the embedded computer executable.</summary>
internal sealed class ComputerUseBundleTests
{
    /// <summary>The Windows executable name.</summary>
    private const string WindowsExecutable = "CodexComputerRunMCPServer.exe";

    /// <summary>The Windows runtime identifier.</summary>
    private const string WindowsRuntime = "win-x64";

    /// <summary>The hexadecimal digest length.</summary>
    private const int DigestLength = 64;

    /// <summary>The revision length.</summary>
    private const int RevisionLength = 40;

    /// <summary>The manifest cannot choose an arbitrary destination or runtime.</summary>
    /// <param name="name">The proposed executable name.</param>
    /// <param name="runtime">The proposed runtime.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../server", WindowsRuntime)]
    [Arguments("C:\\server.exe", WindowsRuntime)]
    [Arguments(WindowsExecutable, "linux-x64")]
    internal async Task RejectsManifestPathAndRuntime(string name, string runtime)
    {
        await using var manifest = Manifest(name, runtime, new('a', DigestLength));
        await Assert.That(() => ComputerUseBundle.ReadManifest(manifest, WindowsRuntime)).Throws<InvalidDataException>();
    }

    /// <summary>Only a complete pinned manifest with a lowercase SHA256 digest is accepted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ValidatesManifestDigest()
    {
        var hash = new string('a', DigestLength);
        await using var valid = Manifest(WindowsExecutable, WindowsRuntime, hash);
        await Assert.That(ComputerUseBundle.ReadManifest(valid, WindowsRuntime)).IsEqualTo(hash);
        await using var invalid = Manifest(WindowsExecutable, WindowsRuntime, hash.ToUpperInvariant());
        await Assert.That(() => ComputerUseBundle.ReadManifest(invalid, WindowsRuntime)).Throws<InvalidDataException>();
    }

    /// <summary>Extracted content is verified again and tampering prevents a subsequent launch.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExtractsPrivateCopyAndRejectsTampering()
    {
        var bytes = "test executable payload"u8.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        await using var executable = new MemoryStream(bytes);
        await using var license = new MemoryStream("test license"u8.ToArray());
        var path = await ComputerUseBundle.ExtractAsync(executable, license, hash, CancellationToken.None);
        try
        {
            await Assert.That(await File.ReadAllBytesAsync(path)).IsEquivalentTo(bytes);
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(path)!, "LICENSE"))).IsEqualTo("test license");
            await ComputerUseBundle.VerifyAsync(path, hash, CancellationToken.None);
            if (!OperatingSystem.IsWindows())
            {
                await Assert.That(File.GetUnixFileMode(path)).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserExecute);
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            await File.WriteAllTextAsync(path, "changed");
            await Assert.That(() => ComputerUseBundle.VerifyAsync(path, hash, CancellationToken.None)).Throws<InvalidDataException>();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    /// <summary>A digest mismatch and cancellation never return an executable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsBadPayloadAndCancellation()
    {
        await using var executable = new MemoryStream("payload"u8.ToArray());
        await using var license = new MemoryStream("license"u8.ToArray());
        await Assert.That(() => ComputerUseBundle.ExtractAsync(executable, license, new('0', DigestLength), CancellationToken.None)).Throws<InvalidDataException>();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.That(() => ComputerUseBundle.GetPathAsync(canceled.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>A substituted symbolic link is rejected even when its target has the correct digest.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsSymbolicLink()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Directory.CreateTempSubdirectory("AgentGrid-Bundle-Test-");
        try
        {
            var original = Path.Combine(directory.FullName, "original");
            var link = Path.Combine(directory.FullName, "link");
            var bytes = "payload"u8.ToArray();
            await File.WriteAllBytesAsync(original, bytes);
            _ = File.CreateSymbolicLink(link, original);
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            await Assert.That(() => ComputerUseBundle.VerifyAsync(link, hash, CancellationToken.None)).Throws<IOException>();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Creates a test manifest.</summary>
    /// <param name="name">The executable name.</param>
    /// <param name="runtime">The runtime identifier.</param>
    /// <param name="hash">The digest.</param>
    /// <returns>The manifest stream.</returns>
    private static MemoryStream Manifest(string name, string runtime, string hash) => new(Encoding.UTF8.GetBytes(
        $$"""
        {
            "schemaVersion":1,
            "runtimeIdentifier":"{{runtime}}",
            "fileName":"{{name.Replace("\\", "\\\\", StringComparison.Ordinal)}}",
            "sha256":"{{hash}}",
            "sourceRevision":"{{new string('b', RevisionLength)}}",
            "sourceRepository":"https://github.com/ChrisPulman/CodexComputerRunMCPServer.git"
        }
        """));
}
