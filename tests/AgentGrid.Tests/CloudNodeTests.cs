// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the nodes that run in the cloud of an agent's maker.</summary>
internal sealed class CloudNodeTests
{
    /// <summary>The programs of Tailscale.</summary>
    private const int Programs = 2;

    /// <summary>A session in the cloud.</summary>
    private const string Session = "session_01ABC";

    /// <summary>The start of a pairing code.</summary>
    private const string Code = "agentgrid://";

    /// <summary>Gets the list of the packages of Tailscale.</summary>
    private static ReadOnlySpan<byte> PackageList => """{"Tarballs":{"amd64":"tailscale_1_amd64.tgz","arm64":"tailscale_1_arm64.tgz"}}"""u8;

    /// <summary>The command asks for the sign-in, starts the node once and shows a pairing code. A new environment keeps the identifier.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NodeStartsInTheCloud()
    {
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(new() { Port = FindPort(), DefaultFolder = folder.Path });
        var id = Guid.NewGuid();
        string[] options = [$"id={id}", "name=My cloud (1)"];
        var network = new FakeCloudNetwork();
        NodeHost? host = null;
        await using var end = new HostEnd(() => host);
        var starts = 0;
        await using var output = new StringWriter();
        var command = new CloudCommand(folder.Path, network, StartAsync, output);
        await Assert.That(await command.RunAsync(options)).IsEqualTo(1);
        await Assert.That(output.ToString()).Contains(FakeCloudNetwork.Link);
        await Assert.That(network.Name).IsEqualTo("agentgrid-my-cloud-1");
        await Assert.That(starts).IsEqualTo(0);

        network.IsSignedIn = true;
        await Assert.That(await command.RunAsync(options)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains(Code);
        await Assert.That(await command.RunAsync(options)).IsEqualTo(0);
        await Assert.That(starts).IsEqualTo(1);
        var settings = new NodeStore(folder.Path).LoadSettings();
        await Assert.That(settings.Id).IsEqualTo(id);
        await Assert.That(settings.Cloud).IsNotEmpty();

        // The node says that it is in the cloud, and the wait ends when nobody works.
        await using (var link = await NodeConnector.ConnectAsync(NodeHost.ReadEndpoint(folder.Path), Guid.Empty, CancellationToken.None))
        {
            await Assert.That(link.Acceptance.Node.Cloud).IsEqualTo(settings.Cloud);
        }

        _ = await command.WaitAsync(TimeSpan.FromSeconds(1), TimeSpan.FromHours(1), CancellationToken.None);
        await Assert.That(output.ToString()).Contains("Run this command again");
        _ = await command.WaitAsync(TimeSpan.FromMinutes(1), TimeSpan.Zero, CancellationToken.None);
        await Assert.That(output.ToString()).Contains("can pause");

        Task StartAsync()
        {
            starts++;
            host = NodeHost.TryStart(folder.Path, [new FakeDriver()], sampler: new FakeSampler());
            return Task.CompletedTask;
        }
    }

    /// <summary>An option that is not known is not ignored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownOptionIsRefused()
    {
        await Assert.That(static () => CloudCommand.Read(new(), ["id=1"], Session)).Throws<InvalidOperationException>();
        await Assert.That(static () => CloudCommand.Read(new(), ["name"], Session)).Throws<InvalidOperationException>();
        await Assert.That(CloudCommand.Read(new(), ["name=A"], Session).Cloud).IsEqualTo(Session);
    }

    /// <summary>Tailscale is only used when its package is the one that its maker describes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TailscaleIsChecked()
    {
        using var folder = new TestFolder();
        var package = await PackAsync();
        var hash = Convert.ToHexStringLower(SHA256.HashData(package));
        var network = new CloudTailscale(folder.Path, (name, _) => LoadAsync(name), string.Empty);
        await network.InstallAsync(CancellationToken.None);
        await Assert.That(Directory.GetFiles(folder.Path).Length).IsEqualTo(Programs);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(folder.Path, "tailscaled"))).IsEqualTo("tailscale_1/tailscaled");

        using var other = new TestFolder();
        hash = Convert.ToHexStringLower(SHA256.HashData([1]));
        await Assert.That(() => new CloudTailscale(other.Path, (name, _) => LoadAsync(name), string.Empty).InstallAsync(CancellationToken.None)).Throws<IOException>();
        await Assert.That(Directory.GetFiles(other.Path)).IsEmpty();

        Task<byte[]> LoadAsync(string name) => Task.FromResult(name switch
        {
            "?mode=json" => PackageList.ToArray(),
            _ when name.EndsWith(".sha256", StringComparison.Ordinal) => Encoding.UTF8.GetBytes($"{hash}\n"),
            _ => package,
        });
    }

    /// <summary>A master learns the session. An older node does not send one, and an older master does not read it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SessionIsSent()
    {
        using var buffer = new FrameBuffer();
        var node = new NodeIdentity(Guid.NewGuid(), "Cloud", "linux-x64", "1", []) { Cloud = Session };
        WireCodec.WriteAcceptance(buffer, new(node, "t", ProtocolLimits.Version) { Proof = "p" });
        var content = buffer.Written.ToArray();
        await Assert.That(WireCodec.ReadAcceptance(content).Node.Cloud).IsEqualTo(Session);
        var older = WireCodec.ReadAcceptance(content.AsSpan(0, content.Length - Session.Length - 1));
        await Assert.That(older.Node.Cloud).IsEmpty();
        await Assert.That(older.Proof).IsEqualTo("p");
    }

    /// <summary>The task for the agent has a safe command, and a sleeping computer is woken up with the same identifier.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SleepingNodeIsWokenUp()
    {
        var saved = new SavedHost(Guid.NewGuid(), "It's $(mine)", "100.64.0.2", 1, "F", "T") { Cloud = Session };
        var sent = new List<(string Session, string Command)>();
        var problem = "Not signed in";
        var cloud = new HostCloudViewModel(() => saved, (session, command) =>
        {
            sent.Add((session, command));
            return Task.FromResult(problem);
        });
        cloud.Show(isOnline: false);
        await Assert.That(cloud.IsAsleep).IsTrue();
        await Assert.That(cloud.Page!.ToString()).EndsWith($"/code/{Session}");
        await Assert.That(cloud.Task).Contains($"id={saved.Id}").And.Contains("name='Its mine'").And.Contains("--strip-components=1");
        await cloud.WakeAsync();
        await Assert.That(sent[0].Session).IsEqualTo(Session);
        await Assert.That(sent[0].Command).DoesNotContain("\n");
        await Assert.That(cloud.Message).IsEqualTo(problem);
        problem = string.Empty;
        await cloud.WakeAsync();
        await Assert.That(cloud.Message).Contains("connects by itself");
        cloud.Show(isOnline: true);
        await Assert.That(cloud.IsAsleep).IsFalse();
        await Assert.That(cloud.Message).IsEmpty();

        // A host has named the session, so it must not get to a command line as an option.
        await Assert.That(CloudSession.CanWake("--dangerous")).IsFalse();
        await Assert.That(CloudSession.CanWake("cloud")).IsFalse();
        await Assert.That(CloudSession.FindPage("session_1/../x y")).IsNull();
    }

    /// <summary>Finds a port that nobody uses. The command reads it from the settings, so the system cannot choose one later.</summary>
    /// <returns>The port.</returns>
    private static int FindPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Packs two programs and a file that does not belong to them.</summary>
    /// <returns>The package.</returns>
    private static async Task<byte[]> PackAsync()
    {
        await using var target = new MemoryStream();
        await using (var compressed = new GZipStream(target, CompressionLevel.Fastest))
        {
            await using var archive = new TarWriter(compressed);
            foreach (var name in (string[])["tailscale_1/tailscale", "tailscale_1/tailscaled", "tailscale_1/systemd/tailscaled.service"])
            {
                await archive.WriteEntryAsync(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(name)) });
            }
        }

        return target.ToArray();
    }

    /// <summary>Stops a host at the end of a test, also of one that fails.</summary>
    /// <param name="find">Gets the host.</param>
    private sealed class HostEnd(Func<NodeHost?> find) : IAsyncDisposable
    {
        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public ValueTask DisposeAsync() => find()?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
