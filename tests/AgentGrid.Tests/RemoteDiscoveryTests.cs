// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Remote;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks local WSL names and SSH configuration discovery.</summary>
internal sealed class RemoteDiscoveryTests
{
    /// <summary>The literal aliases.</summary>
    private static readonly string[] Expected = ["alpha", "beta", "delta", "Gamma"];

    /// <summary>Finds literal aliases across quoted includes, wildcard includes and cycles.</summary>
    /// <returns>The discovery checks.</returns>
    [Test]
    internal async Task IncludesAndAliases()
    {
        using var folder = new TestFolder();
        var config = Path.Combine(folder.Path, "config");
        var child = Path.Combine(folder.Path, "child config");
        var nested = Directory.CreateDirectory(Path.Combine(folder.Path, "conf.d")).FullName;
        await File.WriteAllTextAsync(config, "Host alpha beta *.example !denied -unsafe\nInclude \"child config\" conf.d/*.conf\n");
        await File.WriteAllTextAsync(child, "Host Gamma alpha\nInclude config\n");
        await File.WriteAllTextAsync(Path.Combine(nested, "one.conf"), "Host delta # comment\n");
        await File.WriteAllTextAsync(Path.Combine(nested, "ignored.txt"), "Host ignored\n");
        var aliases = RemoteDiscovery.Profiles(config);
        await Assert.That(aliases).IsEquivalentTo(Expected);
    }

    /// <summary>Returns no aliases for a missing configuration.</summary>
    /// <returns>The missing-file check.</returns>
    [Test]
    internal async Task MissingConfig()
    {
        using var folder = new TestFolder();
        await Assert.That(RemoteDiscovery.Profiles(Path.Combine(folder.Path, "missing"))).IsEmpty();
    }

    /// <summary>Accepts only literal destinations and rejects options or patterns.</summary>
    /// <returns>The destination checks.</returns>
    [Test]
    internal async Task SafeDestinations()
    {
        await Assert.That(RemoteDiscovery.IsSafeName("build-host.example_1")).IsTrue();
        await Assert.That(RemoteDiscovery.IsSafeName("-oProxyCommand")).IsFalse();
        await Assert.That(RemoteDiscovery.IsSafeName("*.example")).IsFalse();
        await Assert.That(RemoteDiscovery.IsSafeName("host name")).IsFalse();
        await Assert.That(RemoteDiscovery.IsSafeName("host;command")).IsFalse();
        await Assert.That(RemoteDiscovery.IsDistribution("Fedora 45")).IsTrue();
        await Assert.That(RemoteDiscovery.IsDistribution("-d")).IsFalse();
        await Assert.That(RemoteDiscovery.IsDistribution("Fedora\ncommand")).IsFalse();
    }
}
