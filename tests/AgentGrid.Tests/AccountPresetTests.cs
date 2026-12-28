// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Accounts;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests provider-scoped account choices and immutable task snapshots.</summary>
internal sealed class AccountPresetTests
{
    /// <summary>Advertised test model identifier.</summary>
    private const string ModelId = "model";

    /// <summary>Valid choices create a snapshot while preserving node settings and earlier profiles.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PresetCreatesIndependentSnapshot()
    {
        var node = Create();
        node.WorkingDirectory = "workspace";
        node.Instructions = "Review carefully";
        node.Permission = PermissionLevel.Full;
        node.MaxPermission = PermissionLevel.ReadOnly;
        var running = node.ToProfile();
        var preset = Preset(node);
        var profile = AccountPresets.WithPreset(preset, node);
        await Assert.That(AccountPresets.Validate(preset, node)).IsEmpty();
        await Assert.That((profile.Model, profile.Effort)).IsEqualTo((ModelId, "high"));
        await Assert.That(profile.Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That((profile.WorkingDirectory, profile.Instructions)).IsEqualTo(("workspace", "Review carefully"));
        await Assert.That(node.ToProfile()).IsEqualTo(running);
        await Assert.That(running.Model).IsEmpty();
    }

    /// <summary>Unknown models and efforts never fall back to provider defaults.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnsupportedChoicesAreRejected()
    {
        var node = Create();
        var preset = Preset(node);
        await Assert.That(AccountPresets.Validate(preset with { Model = "missing" }, node)).Contains(ModelId);
        await Assert.That(() => AccountPresets.WithPreset(preset with { Model = "missing" }, node)).Throws<InvalidOperationException>();
        await Assert.That(AccountPresets.Validate(preset with { Effort = "unsupported" }, node)).Contains("effort");
        await Assert.That(AccountPresets.Validate(preset with { Label = " " }, node)).Contains("Name");
        await Assert.That(AccountPresets.Validate(preset with { Model = string.Empty, Effort = string.Empty }, node)).IsEmpty();
        node.Update(node.Agent with { Models = [] });
        await Assert.That(AccountPresets.Validate(preset, node)).Contains(ModelId);
    }

    /// <summary>Account ownership is bound to the host and installation, including across providers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AnotherAccountIsRejected()
    {
        var node = Create();
        var preset = Preset(node);
        await Assert.That(AccountPresets.Validate(preset with { HostId = Guid.NewGuid() }, node)).Contains("another");
        await Assert.That(AccountPresets.Validate(preset with { InstallationId = "another-provider" }, node)).Contains("another");
        node.Update(node.Agent with { Kind = AgentKind.None });
        await Assert.That(AccountPresets.Validate(preset, node)).Contains("provider");
    }

    /// <summary>Offline, expired sign-in, and exhausted accounts are unavailable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnavailableAccountsAreRejected()
    {
        var node = Create();
        var preset = Preset(node);
        node.ShowState(isOnline: false);
        await Assert.That(AccountPresets.Validate(preset, node)).Contains("unavailable");
        await Assert.That(() => AccountPresets.WithPreset(preset, node)).Throws<InvalidOperationException>();
        node.Update(node.Agent with { Problem = "Sign-in expired" });
        await Assert.That(AccountPresets.Validate(preset, node)).Contains("sign in");
        node.Update(node.Agent with { Problem = string.Empty, LimitedUntil = TimeProvider.System.GetUtcNow().AddHours(1), Account = AccountState.NoCredits });
        await Assert.That(AccountPresets.Validate(preset, node)).Contains("usage");
    }

    /// <summary>Descriptions explain ownership without exposing opaque installation identifiers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DescriptionShowsOwnership()
    {
        var node = Create();
        node.HostName = "Office";
        node.Update(node.Agent with { Name = "Codex Work" });
        await Assert.That(AccountPresets.Describe(node)).Contains("Codex Work (Codex) account managed by Office");
        await Assert.That(AccountPresets.Describe(node).Contains(node.InstallationId, StringComparison.Ordinal)).IsFalse();
        var work = AccountPresets.Describe(node);
        node.Update(node.Agent with { Name = "Codex Personal", Id = "another-private-id" });
        await Assert.That(AccountPresets.Describe(node)).Contains("Codex Personal (Codex) account managed by Office");
        await Assert.That(AccountPresets.Describe(node) == work).IsFalse();
    }

    /// <summary>Creates an available provider with an advertised model and effort.</summary>
    /// <returns>The node.</returns>
    private static NodeViewModel Create() => new(
        Guid.NewGuid(),
        new("opaque-account-id", AgentKind.Codex, "Codex", "1", string.Empty, [new(ModelId, "Model", string.Empty, IsDefault: true, ["high"])], default),
        null,
        static () => { });

    /// <summary>Creates choices scoped to an installed account.</summary>
    /// <param name="node">The account owner.</param>
    /// <returns>The preset.</returns>
    private static AccountPreset Preset(NodeViewModel node) => new("Review", node.HostId, node.InstallationId, ModelId, "high");
}
