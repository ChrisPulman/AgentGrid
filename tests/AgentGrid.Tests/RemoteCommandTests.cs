// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.IO.Pipelines;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises managed remote node ownership and real authenticated reconnects.</summary>
internal sealed class RemoteCommandTests
{
    /// <summary>The new profile mode.</summary>
    private const string Create = "create";

    /// <summary>The existing profile mode.</summary>
    private const string Resume = "resume";

    /// <summary>Asks the OS to allocate a test port.</summary>
    private const string FreePort = "0";

    /// <summary>The protocol's identity format.</summary>
    private const string CompactFormat = "N";

    /// <summary>Pairs through the live loopback protocol and retains the certificate and token after EOF.</summary>
    /// <returns>The live checks.</returns>
    [Test]
    internal async Task PairAndReconnect()
    {
        using var folder = new TestFolder();
        var id = Guid.NewGuid().ToString(CompactFormat, CultureInfo.InvariantCulture);
        var original = new NodeSettings { Name = "Owner node" };
        new NodeStore(folder.Path).SaveSettings(original);
        var endpoint = await RoundAsync(folder.Path, id, null);
        var reconnected = await RoundAsync(folder.Path, id, endpoint);
        await Assert.That(reconnected.Fingerprint).IsEqualTo(endpoint.Fingerprint);
        await Assert.That(reconnected.Token).IsEqualTo(endpoint.Token);
        await Assert.That(new NodeStore(folder.Path).LoadSettings().Id).IsEqualTo(original.Id);
    }

    /// <summary>Refuses reusing an existing folder even when no node is running.</summary>
    /// <returns>The refusal checks.</returns>
    [Test]
    internal async Task RefuseUnownedProfile()
    {
        using var folder = new TestFolder();
        var id = Guid.NewGuid().ToString(CompactFormat, CultureInfo.InvariantCulture);
        var target = Path.Combine(folder.Path, "remote", id);
        _ = Directory.CreateDirectory(target);
        var file = Path.Combine(target, "keep.txt");
        await File.WriteAllTextAsync(file, "owner content");
        using var input = new StringReader("stop\n");
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(async () => await RemoteCommand.RunAsync([id, FreePort, Create], folder.Path, input, output, Start)).Throws<IOException>();
        await Assert.That(async () => await RemoteCommand.RunAsync([id, FreePort, Resume], folder.Path, input, output, Start)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("owner content");
    }

    /// <summary>Does not issue a replacement pairing code when the first session was never paired.</summary>
    /// <returns>The retained-profile checks.</returns>
    [Test]
    internal async Task UnpairedResumeIsRefused()
    {
        using var folder = new TestFolder();
        var id = Guid.NewGuid().ToString(CompactFormat, CultureInfo.InvariantCulture);
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await RemoteCommand.RunAsync([id, FreePort, Create], folder.Path, input, output, Start)).IsEqualTo(0);
        await Assert.That(async () => await RemoteCommand.RunAsync([id, FreePort, Resume], folder.Path, input, output, Start)).Throws<IOException>();
        await Assert.That(async () => await RemoteCommand.RunAsync([id, FreePort, Create], folder.Path, input, output, Start)).Throws<IOException>();
    }

    /// <summary>Rejects invalid profile identifiers, ports and operations before creating files.</summary>
    /// <param name="profile">The profile identifier.</param>
    /// <param name="port">The requested port.</param>
    /// <param name="operation">The startup mode.</param>
    /// <returns>The validation checks.</returns>
    [Test]
    [Arguments("../escape", "1", Create)]
    [Arguments("00000000000000000000000000000000", "1", Create)]
    [Arguments("0123456789abcdef0123456789abcdef", "65536", Create)]
    [Arguments("0123456789abcdef0123456789abcdef", "1", "remove")]
    internal async Task ValidateOptions(string profile, string port, string operation)
    {
        using var folder = new TestFolder();
        using var input = new StringReader(string.Empty);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await RemoteCommand.RunAsync([profile, port, operation], folder.Path, input, output, Start)).IsEqualTo(1);
        await Assert.That(Directory.GetFileSystemEntries(folder.Path)).IsEmpty();
    }

    /// <summary>Runs one session over pipes, then closes standard input and waits for the listener to stop.</summary>
    /// <param name="root">The isolated user profile.</param>
    /// <param name="id">The managed node identity.</param>
    /// <param name="previous">The previous authenticated endpoint, if reconnecting.</param>
    /// <returns>The endpoint with durable credentials.</returns>
    private static async Task<NodeEndpoint> RoundAsync(string root, string id, NodeEndpoint? previous)
    {
        var input = new Pipe();
        var output = new Pipe();

        using var reader = new StreamReader(output.Reader.AsStream());
        var operation = previous is null ? Create : Resume;
        var port = previous?.Port.ToString(CultureInfo.InvariantCulture) ?? FreePort;
        var work = ServeAsync([id, port, operation], root, input, output);
        try
        {
            var ready = await reader.ReadLineAsync(CancellationToken.None).AsTask().WaitAsync(Wait.Patience);
            await Assert.That(ready).IsNotNull();
            var parts = ready!.Split(' ');
            await Assert.That(parts[0]).IsEqualTo(RemoteCommand.Ready);
            await Assert.That(parts[1]).IsEqualTo(id);
            var store = new NodeStore(Path.Combine(root, "remote", id, "node"));
            await Assert.That(store.LoadSettings().Address).IsEqualTo(NodeSettings.LoopbackAddress);
            using var deadline = new CancellationTokenSource(Wait.Patience);
            if (previous is null)
            {
                await Assert.That(PairingTicket.TryParse(parts[2], out var ticket)).IsTrue();
                var (acceptance, host) = await NodeConnector.PairAsync(ticket!, deadline.Token);
                return new([host], ticket!.Port, ticket.Fingerprint, acceptance.Token);
            }

            await Assert.That(parts[2]).IsEqualTo("-");
            var endpoint = NodeHost.ReadEndpoint(store.Folder) with { Token = previous.Token };
            await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), deadline.Token);
            await Assert.That(link.Acceptance.Node.Id.ToString(CompactFormat, CultureInfo.InvariantCulture)).IsEqualTo(id);
            using var probe = new StringReader("stop\n");
            await using var sink = new StringWriter(CultureInfo.InvariantCulture);
            await Assert.That(async () => await RemoteCommand.RunAsync([id, FreePort, Resume], root, probe, sink, Start)).Throws<IOException>();
            return endpoint;
        }
        finally
        {
            await input.Writer.CompleteAsync();
            await Assert.That(await work.WaitAsync(Wait.Patience)).IsEqualTo(0);
        }
    }

    /// <summary>Owns the service readers until the remote command exits.</summary>
    /// <param name="args">Protocol parameters.</param>
    /// <param name="root">Isolated folder.</param>
    /// <param name="input">Lifetime pipe.</param>
    /// <param name="output">Handshake pipe.</param>
    /// <returns>The exit status.</returns>
    private static async Task<int> ServeAsync(string[] args, string root, Pipe input, Pipe output)
    {
        using var lifetime = new StreamReader(input.Reader.AsStream());
        await using var writer = new StreamWriter(output.Writer.AsStream());
        return await RemoteCommand.RunAsync(args, root, lifetime, writer, Start);
    }

    /// <summary>Uses the real node protocol with an isolated scripted provider.</summary>
    /// <param name="folder">The managed profile.</param>
    /// <returns>The live node.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static NodeHost? Start(string folder) => NodeHost.TryStart(folder, [new FakeDriver()], sampler: new FakeSampler());
}
