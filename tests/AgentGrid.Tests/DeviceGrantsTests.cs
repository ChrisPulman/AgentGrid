// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks explicit device approval and live pairing.</summary>
internal sealed class DeviceGrantsTests
{
    /// <summary>Named paired Master.</summary>
    private const string Master = "Alice";

    /// <summary>Local access requires approval and respects revocation and corrupt storage.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LocalApprovalIsExplicit()
    {
        using var temporary = new TestFolder();
        var node = temporary.Path;
        var hash = Secrets.Hash(new NodeStore(node).LoadLocalToken());
        await Assert.That(DeviceGrants.Allows(node, hash)).IsFalse();
        await using var output = new StringWriter();
        await Assert.That(await TestDevicesCommand.RunOwnerOrConsoleAsync(["allow"], output, node)).IsEqualTo(0);
        await Assert.That(DeviceGrants.Allows(node, hash)).IsTrue();
        await Assert.That(await TestDevicesCommand.RunOwnerOrConsoleAsync(["revoke"], output, node)).IsEqualTo(0);
        await Assert.That(DeviceGrants.Allows(node, hash)).IsFalse();
        DeviceGrants.Set(node, string.Empty, true);
        await File.WriteAllTextAsync(Path.Combine(node, "test-device-consents", hash), "invalid");
        await Assert.That(DeviceGrants.Allows(node, hash)).IsFalse();
        await Assert.That(DeviceGrants.Allows(node, "../invalid")).IsFalse();
    }

    /// <summary>Pairing replacement cannot inherit a previous device grant.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PairingMustRemainLive()
    {
        using var temporary = new TestFolder();
        var node = temporary.Path;
        var store = new NodeStore(node);
        var first = Secrets.Hash(Secrets.CreateToken());
        var replacement = Secrets.Hash(Secrets.CreateToken());
        store.SaveMasters([new(Master, first, DateTimeOffset.UnixEpoch)]);
        DeviceGrants.Set(node, Master, true);
        await Assert.That(DeviceGrants.Allows(node, first)).IsTrue();
        store.SaveMasters([new(Master, replacement, DateTimeOffset.UnixEpoch)]);
        await Assert.That(DeviceGrants.Allows(node, first)).IsFalse();
        await Assert.That(DeviceGrants.Allows(node, replacement)).IsFalse();
        await Assert.That(() => DeviceGrants.Set(node, "missing", true)).Throws<ArgumentException>();
        store.SaveMasters([new(Master, first, DateTimeOffset.UnixEpoch), new(Master, replacement, DateTimeOffset.UnixEpoch)]);
        await Assert.That(() => DeviceGrants.Set(node, Master, true)).Throws<ArgumentException>();
    }
}
