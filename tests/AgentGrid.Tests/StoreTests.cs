// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests what happens when several programs use the folder of a node at the same moment.</summary>
internal sealed class StoreTests
{
    /// <summary>The programs that use a folder.</summary>
    private const int Programs = 6;

    /// <summary>The settings, the certificate and the token.</summary>
    private const int CreatedFiles = 3;

    /// <summary>A service that has just been installed starts while the owner already runs commands. All of them create what is missing, and they have to agree on it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ProgramsMayStartTogether()
    {
        const int Rounds = 20;
        for (var round = 0; round < Rounds; round++)
        {
            using var folder = new TestFolder();
            var found = await Task.WhenAll(Array.ConvertAll(new string[Programs], _ => Task.Run(() => ReadHost(folder.Path))));
            await Assert.That(Array.TrueForAll(found, host => host == found[0])).IsTrue();
            await Assert.That(ReadHost(folder.Path)).IsEqualTo(found[0]);
            await Assert.That(Directory.GetFiles(folder.Path)).Count().IsEqualTo(CreatedFiles);
        }
    }

    /// <summary>Programs that save and read the settings at the same moment do not get in each other's way, and nobody ever sees half a file.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SettingsAreSharedBetweenPrograms()
    {
        const int Rounds = 40;
        using var folder = new TestFolder();
        var id = new NodeStore(folder.Path).LoadSettings().Id;
        await Task.WhenAll(Array.ConvertAll(new string[Programs], _ => Task.Run(Work)));
        await Assert.That(new NodeStore(folder.Path).LoadSettings().Id).IsEqualTo(id);
        await Assert.That(Directory.GetFiles(folder.Path)).HasSingleItem();

        void Work()
        {
            var store = new NodeStore(folder.Path);
            for (var round = 0; round < Rounds; round++)
            {
                store.SaveSettings(store.LoadSettings() with { Port = round + 1 });
            }
        }
    }

    /// <summary>The Master reads the same identity as the service without replacing the certificate.</summary>
    /// <returns>The identity assertions.</returns>
    [Test]
    internal async Task ServiceAndMasterSharePin()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        using var service = NodeCertificate.Load(store);
        var original = await File.ReadAllBytesAsync(store.CertificatePath);
        var endpoint = NodeHost.ReadEndpoint(folder.Path);
        await Assert.That(endpoint.Fingerprint).IsEqualTo(AgentGrid.Core.Security.CertificatePin.GetFingerprint(service));
        var after = await File.ReadAllBytesAsync(store.CertificatePath);
        await Assert.That(after.AsSpan().SequenceEqual(original)).IsTrue();
    }

    /// <summary>Does what every program does first in the folder of a node.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Who the host is.</returns>
    private static (Guid Id, string Token, string Fingerprint) ReadHost(string folder)
    {
        var id = new NodeStore(folder).LoadSettings().Id;
        var endpoint = NodeHost.ReadEndpoint(folder);
        return (id, endpoint.Token, endpoint.Fingerprint);
    }
}
