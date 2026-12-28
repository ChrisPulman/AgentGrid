// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Diagnostics;

namespace AgentGrid.Tests;

/// <summary>Checks safe classifications and bounded host repair proposals.</summary>
internal sealed class HostHealthTests
{
    /// <summary>The stable display position used by these checks.</summary>
    private const int Ordinal = 1;

    /// <summary>A complete idle remote host observation.</summary>
    private static readonly HostHealthState Ready = new(false, true, false, false, false, false, false, true, false, false, false, false);

    /// <summary>Offline idle hosts get only a reconnect proposal.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OfflineHostGetsBoundedReconnect()
    {
        var finding = HostHealth.Check(Ready with { IsOnline = false }, Ordinal);
        await Assert.That(finding.CanApply).IsTrue();
        await Assert.That(finding.Summary).Contains("Offline.");
        await Assert.That(finding.Plan).Contains("one reconnect");
        await Assert.That(finding.ActionKey).IsEqualTo(HostHealth.Check(Ready with { IsOnline = false }, Ordinal).ActionKey);
    }

    /// <summary>Busy hosts are never reconnected or scanned.</summary>
    /// <param name="online">Whether the host is connected.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task BusyHostHasNoRepair(bool online)
    {
        var finding = HostHealth.Check(Ready with { IsOnline = online, IsBusy = true, HasUnready = true }, Ordinal);
        await Assert.That(finding.CanApply).IsFalse();
        await Assert.That(finding.Plan).Contains("work is active or queued");
    }

    /// <summary>A missing or unready catalog gets a bounded rescan.</summary>
    /// <param name="hasProviders">Whether a provider is known.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task IncompleteCatalogGetsRescan(bool hasProviders)
    {
        var finding = HostHealth.Check(Ready with { HasProviders = hasProviders, HasUnready = hasProviders }, Ordinal);
        await Assert.That(finding.CanApply).IsTrue();
        await Assert.That(finding.Plan).Contains("rescan");
        await Assert.That(finding.Plan).Contains("No installation, sign-in, account or permission changes");
        await Assert.That(finding.Summary).Contains("Authorization unverified");
    }

    /// <summary>Changing safety observations invalidates the displayed action token.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChangedObservationsInvalidateApproval()
    {
        var state = Ready with { HasUnready = true };
        var original = HostHealth.Check(state, Ordinal);
        await Assert.That(HostHealth.Check(state with { HasLimitedAccount = true }, Ordinal).ActionKey).IsNotEqualTo(original.ActionKey);
        await Assert.That(HostHealth.Check(state with { HasPressure = true }, Ordinal).ActionKey).IsNotEqualTo(original.ActionKey);
        await Assert.That(HostHealth.Check(state with { IsBusy = true }, Ordinal).ActionKey).IsNotEqualTo(original.ActionKey);
    }

    /// <summary>Local hosts, active scans and updates cannot trigger reconnects.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RepairsRespectLocalAndMaintenanceBoundaries()
    {
        await Assert.That(HostHealth.Check(Ready with { IsLocal = true, IsOnline = false }, Ordinal).CanApply).IsFalse();
        await Assert.That(HostHealth.Check(Ready with { IsSearching = true, HasUnready = true }, Ordinal).CanApply).IsFalse();
        await Assert.That(HostHealth.Check(Ready with { HasUpdate = true, IsOnline = false }, Ordinal).CanApply).IsFalse();
    }

    /// <summary>Accounts, versions and resources remain distinct manual observations.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PressureVersionsAndAccountsAreReported()
    {
        var finding = HostHealth.Check(Ready with { HasPressure = true, HasProviderUpdate = true, HasLimitedAccount = true }, Ordinal);
        await Assert.That(finding.Summary).Contains("low disk space");
        await Assert.That(finding.Summary).Contains("An update is available");
        await Assert.That(finding.Summary).Contains("usage or credit limit");
        await Assert.That(finding.CanApply).IsFalse();
        await Assert.That(HostHealth.Check(Ready with { HasUnknownAccount = true }, Ordinal).Summary).Contains("account state is unknown");
    }
}
