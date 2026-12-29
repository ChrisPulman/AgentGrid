// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Previews;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises owner approval against real listener inventory and live paired credentials.</summary>
internal sealed class PreviewGrantTests
{
    /// <summary>Selected paired Master.</summary>
    private const string Alice = "Alice";

    /// <summary>Listener option.</summary>
    private const string PortOption = "--port";

    /// <summary>Workspace option.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>Checks exact workspace and port authorization, listener shutdown and explicit revocation.</summary>
    /// <returns>The listener checks.</returns>
    [Test]
    internal async Task LocalWorkspacePort()
    {
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        var first = Directory.CreateDirectory(Path.Combine(node, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(node, "second")).FullName;
        var store = new NodeStore(node);
        var hash = Secrets.Hash(store.LoadLocalToken());
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await Assert.That(PreviewGrants.List(node, first, hash)).IsEmpty();
        PreviewGrants.Set(node, first, string.Empty, port, true);
        await Assert.That(PreviewGrants.Allows(node, first, hash, port)).IsTrue();
        await Assert.That(PreviewGrants.List(node, first + Path.DirectorySeparatorChar, hash)).Contains(port);
        await Assert.That(PreviewGrants.Allows(node, second, hash, port)).IsFalse();
        PreviewGrants.Set(node, first, string.Empty, port, false);
        await Assert.That(PreviewGrants.Allows(node, first, hash, port)).IsFalse();
        PreviewGrants.Set(node, first, string.Empty, port, true);
        listener.Stop();

        // macOS can still report the stopped socket in its first listener snapshot.
        await Wait.UntilAsync(() => !Array.Exists(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), endpoint => endpoint.Port == port));
        await Assert.That(PreviewGrants.List(node, first, hash)).IsEmpty();
    }

    /// <summary>Revoked or replaced pairing never inherits a previously approved service.</summary>
    /// <returns>The identity checks.</returns>
    [Test]
    internal async Task LivePairingRequired()
    {
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        var store = new NodeStore(node);
        var first = Secrets.Hash(Secrets.CreateToken());
        var second = Secrets.Hash(Secrets.CreateToken());
        store.SaveMasters([new(Alice, first, DateTimeOffset.UnixEpoch), new("Bob", second, DateTimeOffset.UnixEpoch)]);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        PreviewGrants.Set(node, node, Alice, port, true);
        await Assert.That(PreviewGrants.Allows(node, node, first, port)).IsTrue();
        await Assert.That(PreviewGrants.Allows(node, node, second, port)).IsFalse();
        store.SaveMasters([new(Alice, second, DateTimeOffset.UnixEpoch)]);
        await Assert.That(PreviewGrants.Allows(node, node, first, port)).IsFalse();
        await Assert.That(PreviewGrants.Allows(node, node, second, port)).IsFalse();
    }

    /// <summary>Malformed and oversized grant content always closes access.</summary>
    /// <returns>The fail-closed checks.</returns>
    [Test]
    internal async Task CorruptGrant()
    {
        const int oversized = 4097;
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        var hash = Secrets.Hash(new NodeStore(node).LoadLocalToken());
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        PreviewGrants.Set(node, node, string.Empty, port, true);
        var file = GrantFile(node);
        await File.WriteAllTextAsync(file, "1\ninvalid\n");
        await Assert.That(PreviewGrants.Allows(node, node, hash, port)).IsFalse();
        await File.WriteAllTextAsync(file, new string('1', oversized));
        await Assert.That(PreviewGrants.Allows(node, node, hash, port)).IsFalse();
        await File.WriteAllTextAsync(file, $"1\n{port}\n{port}\n");
        await Assert.That(PreviewGrants.Allows(node, node, hash, port)).IsFalse();
    }

    /// <summary>Rejects unsafe directories, ports and ambiguous paired names before writing a grant.</summary>
    /// <returns>The validation checks.</returns>
    [Test]
    internal async Task RejectInvalidGrant()
    {
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        var hash = Secrets.Hash(Secrets.CreateToken());
        var store = new NodeStore(node);
        store.SaveMasters([new(Alice, hash, DateTimeOffset.UnixEpoch), new(Alice, hash, DateTimeOffset.UnixEpoch)]);
        await Assert.That(() => PreviewGrants.Set(node, node, Alice, 1, true)).Throws<ArgumentException>();
        await Assert.That(() => PreviewGrants.Set(node, node, "missing", 1, true)).Throws<ArgumentException>();
        await Assert.That(() => PreviewGrants.Set(node, ".", string.Empty, 1, true)).Throws<ArgumentException>();
        await Assert.That(() => PreviewGrants.Set(node, Path.Combine(node, "..", Path.GetFileName(node)), string.Empty, 1, true)).Throws<ArgumentException>();
        await Assert.That(() => PreviewGrants.Set(node, node, string.Empty, 0, true)).Throws<ArgumentException>();
    }

    /// <summary>Checks CLI approval, inventory, revocation and strict unique option handling.</summary>
    /// <returns>The CLI checks.</returns>
    [Test]
    internal async Task OwnerCommand()
    {
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        _ = new NodeStore(node).LoadLocalToken();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await ServicesCommand.RunAsync(["allow", DirectoryOption, node, PortOption, port], output, node)).IsEqualTo(0);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await ServicesCommand.RunAsync(["list", DirectoryOption, node], output, node)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains($"127.0.0.1:{port}");
        await Assert.That(await ServicesCommand.RunAsync(["revoke", DirectoryOption, node, PortOption, port], output, node)).IsEqualTo(0);
        await Assert.That(await ServicesCommand.RunAsync(["allow", DirectoryOption, node, DirectoryOption, node, PortOption, port], output, node)).IsEqualTo(1);
        await Assert.That(await ServicesCommand.RunAsync(["list", DirectoryOption, node, PortOption, port], output, node)).IsEqualTo(1);
    }

    /// <summary>A symlink or junction cannot inherit the real folder's service grant.</summary>
    /// <returns>The linked path checks.</returns>
    [Test]
    internal async Task LinkedWorkspace()
    {
        using var temporary = new TestFolder();
        var node = Canonical(temporary.Path);
        var target = Directory.CreateDirectory(Path.Combine(node, "workspace")).FullName;
        var link = Path.Combine(node, "alias");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in new[] { "/d", "/c", "mklink", "/J", link, target })
            {
                start.ArgumentList.Add(argument);
            }

            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(link, target);
        }

        _ = new NodeStore(node).LoadLocalToken();
        await Assert.That(() => PreviewGrants.Set(node, link, string.Empty, 1, true)).Throws<ArgumentException>();
    }

    /// <summary>Round-trips mappings and rejects corrupt or stale process snapshots.</summary>
    /// <returns>The CLI status checks.</returns>
    [Test]
    internal async Task ForwardStatus()
    {
        using var temporary = new TestFolder();
        var folder = Canonical(temporary.Path);
        const int remote = 3000;
        const int local = 40_001;
        var mapping = new PreviewMapping(Guid.NewGuid(), Alice, folder, remote, local);
        PreviewStatus.Write(folder, [mapping]);
        await Assert.That(PreviewStatus.Read(folder)).IsEquivalentTo(new[] { mapping });
        await File.WriteAllTextAsync(Path.Combine(folder, PreviewStatus.FileName), "corrupt");
        await Assert.That(PreviewStatus.Read(folder)).IsEmpty();
        using var process = Process.GetCurrentProcess();
        using var buffer = new FrameBuffer();
        buffer.WriteString("AgentGrid.PreviewStatus.v1");
        buffer.WriteCount(process.Id);
        buffer.WriteInt64(process.StartTime.ToUniversalTime().Ticks - 1);
        buffer.WriteCount(0);
        await File.WriteAllBytesAsync(Path.Combine(folder, PreviewStatus.FileName), buffer.Written.ToArray());
        await Assert.That(PreviewStatus.Read(folder)).IsEmpty();
        PreviewStatus.Write(folder, []);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await ServicesCommand.RunAsync(["status"], output, masterFolder: folder)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("No workspace forwards");
    }

    /// <summary>Finds the single grant while ignoring its persistent lock file.</summary>
    /// <param name="node">The node folder.</param>
    /// <returns>The private grant path.</returns>
    /// <exception cref="InvalidOperationException">The fixture has no grant.</exception>
    private static string GrantFile(string node)
    {
        foreach (var path in Directory.GetFiles(Path.Combine(node, "preview-consents")))
        {
            if (!path.EndsWith(".lock", StringComparison.Ordinal))
            {
                return path;
            }
        }

        throw new InvalidOperationException("No grant.");
    }

    /// <summary>Resolves physical temporary paths on systems whose temporary root is linked.</summary>
    /// <param name="path">Owned temporary directory.</param>
    /// <returns>The ordinary physical directory.</returns>
    private static string Canonical(string path)
    {
        var directory = new DirectoryInfo(path);
        if (directory.Parent is not { } parent)
        {
            return directory.FullName;
        }

        return directory.ResolveLinkTarget(returnFinalTarget: true) is { } target
            ? target.FullName
            : Path.Combine(Canonical(parent.FullName), directory.Name);
    }
}
