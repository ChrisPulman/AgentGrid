// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks that settings distinguish host headroom from per-agent estimates.</summary>
internal sealed class ComputerLimitsTests
{
    /// <summary>Checks owner settings, including blank fields during an edit.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task OwnerKeepsDistinctMemorySettings()
    {
        const int slots = 3;
        const int reserve = 4096;
        const int estimate = 1536;
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { Name = "Test", DefaultFolder = folder.Path });
        var owner = new LocalNodeViewModel(store, static () => { });
        owner.Load();
        owner.AgentMemory = estimate;
        owner.ReserveMemory = reserve;
        owner.Save();
        owner.AgentMemory = null;
        owner.MaxAgents = slots;
        owner.Save();
        owner.LoadLimits();
        await Assert.That(owner.AgentMemory).IsEqualTo((decimal?)estimate);
        await Assert.That(owner.ReserveMemory).IsEqualTo((decimal?)reserve);
        await Assert.That(store.LoadSettings().Limits.MaxAgents).IsEqualTo(slots);
    }
}
