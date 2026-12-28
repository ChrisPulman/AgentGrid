// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies permission changes during the background owner refresh.</summary>
internal sealed class NodeLimitsPolicyTests
{
    /// <summary>Reloading a previous restriction cannot override the more recent owner decision.</summary>
    /// <returns>Concurrent refresh and permission checks.</returns>
    [Test]
    internal async Task OwnerRestoreSurvivesConcurrentReload()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var settings = new OwnerSettings(store);
        var writable = settings.Current.Limits with { MaxPermission = PermissionLevel.AutoEdit };
        var restricted = writable with { MaxPermission = PermissionLevel.ReadOnly };
        using var policy = new NodeLimitsPolicy(store, settings.Current.Limits);
        const int rounds = 12;
        for (var i = 0; i < rounds; i++)
        {
            policy.Apply(restricted, isOwner: true);
            await Assert.That(policy.Current.Value).IsEqualTo(restricted);
            var refresh = Task.Run(() => policy.ReloadOwner(settings));
            policy.Apply(writable, isOwner: true);
            _ = await refresh;
            await Assert.That(policy.Current.Value).IsEqualTo(writable);
            await Assert.That(store.LoadMasterLimits()).IsEqualTo(writable);
            await Assert.That(store.LoadSettings().Limits).IsEqualTo(writable);
        }

        policy.Apply(restricted, isOwner: false);
        _ = policy.ReloadOwner(settings);
        await Assert.That(policy.Current.Value).IsEqualTo(restricted);
        await Assert.That(store.LoadSettings().Limits).IsEqualTo(writable);
    }
}
