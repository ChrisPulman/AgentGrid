// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.Services.Diagnostics;

/// <summary>Classifies paired hosts and offers bounded repairs without exposing their text.</summary>
internal static class HostHealth
{
    /// <summary>The action offered for an offline idle remote host.</summary>
    private const string Reconnect = "Dry run: request one reconnect to this paired host. No settings or work will be changed.";

    /// <summary>The action offered for an idle host with incomplete providers.</summary>
    private const string Rescan = "Dry run: rescan this host's provider catalog. No installation, sign-in, account or permission changes will be made.";

    /// <summary>Checks only typed facts from an already paired host.</summary>
    /// <param name="host">The selected paired host.</param>
    /// <param name="ordinal">Its display position.</param>
    /// <returns>The redacted observation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static HostFinding Check(HostViewModel host, int ordinal) => Check(Read(host), ordinal);

    /// <summary>Classifies a snapshot containing no untrusted strings.</summary>
    /// <param name="state">The classified facts.</param>
    /// <param name="ordinal">The display position.</param>
    /// <returns>The redacted observation.</returns>
    internal static HostFinding Check(HostHealthState state, int ordinal)
    {
        var plan = Plan(state);
        var summary = $"Host {ordinal}. " + string.Join(" ", Connection(state), Resources(state), Versions(state), Providers(state), Accounts(state));
        return new(summary, plan, plan is Reconnect or Rescan, $"{ordinal}:{state}:{plan}");
    }

    /// <summary>Rechecks the approved snapshot immediately before requesting its bounded action.</summary>
    /// <param name="host">The host bound by the approval owner.</param>
    /// <param name="ordinal">The approved display position.</param>
    /// <param name="actionKey">The approved observation token.</param>
    /// <returns>A fixed, redacted outcome.</returns>
    internal static async Task<string> ApplyAsync(HostViewModel host, int ordinal, string actionKey)
    {
        var finding = Check(host, ordinal);
        if (!finding.CanApply || !string.Equals(actionKey, finding.ActionKey, StringComparison.Ordinal))
        {
            return "Repair was not applied because the host state or approved plan changed. Run the health check again.";
        }

        try
        {
            if (finding.Plan == Reconnect)
            {
                host.Link.Reconnect();
                return "Reconnect requested. Run the health check again to verify the connection.";
            }

            return await host.RefreshAsync().ConfigureAwait(false)
                ? "Provider catalog rescan requested. Run the health check again to verify readiness."
                : "Provider catalog rescan failed. Check connectivity and review the host before retrying.";
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
        {
            return "Repair could not be completed. Run the health check again before retrying.";
        }
    }

    /// <summary>Reads boolean classifications without retaining source text.</summary>
    /// <param name="host">The paired host.</param>
    /// <returns>A safe snapshot.</returns>
    private static HostHealthState Read(HostViewModel host)
    {
        var unready = false;
        var limited = false;
        var unknown = false;
        var update = false;
        foreach (var node in host.Nodes)
        {
            unready |= !node.Agent.IsUsable;
            limited |= node.Agent.Account is AccountState.UsedUp or AccountState.UsedUpForNow or AccountState.NoCredits;
            unknown |= node.Agent.Account == AccountState.Unknown;
            update |= node.Agent.NewVersion.Length > 0;
        }

        return new(
            host.IsLocal,
            host.IsOnline,
            host.IsBusy,
            host.IsSearching,
            host.IsStrained || host.IsDiskLow,
            host.Update.IsOutdated,
            host.Update.Status.State != UpdateState.None,
            host.Nodes.Count > 0,
            unready,
            limited,
            unknown,
            update);
    }

    /// <summary>Chooses only an idle, bounded repair.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The dry-run plan.</returns>
    private static string Plan(HostHealthState state) => state switch
    {
        { IsBusy: true } => "Manual review: work is active or queued. Wait for it to finish before any repair.",
        { IsSearching: true } => "Manual review: wait for the current provider scan to finish.",
        { HasUpdate: true } => "Manual review: review the host update before requesting a repair.",
        { IsOnline: false, IsLocal: false } => Reconnect,
        { IsOnline: true, HasProviders: false } or { IsOnline: true, HasUnready: true } => Rescan,
        _ => "Manual review: no automatic repair is available. Review resource, update, authorization and account findings locally.",
    };

    /// <summary>Describes connectivity using fixed statements.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The statement.</returns>
    private static string Connection(HostHealthState state) => state.IsOnline ? "Connected." : "Offline. Observations may be stale.";

    /// <summary>Describes classified resource pressure.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The statement.</returns>
    private static string Resources(HostHealthState state) => state.HasPressure ? "Resource pressure or low disk space reported." : "No resource pressure reported. Freshness unverified.";

    /// <summary>Describes host and provider update flags.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The statement.</returns>
    private static string Versions(HostHealthState state) => state.IsOutdated || state.HasUpdate || state.HasProviderUpdate
        ? "An update is available or needs review. Separate approval required."
        : "No update reported. Latest versions unverified.";

    /// <summary>Describes readiness without echoing provider problems.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The statement.</returns>
    private static string Providers(HostHealthState state) => !state.HasProviders || state.HasUnready
        ? "Providers missing or unready. Authorization unverified. Review sign-in locally."
        : "Providers report ready. Authorization unverified.";

    /// <summary>Describes only classified account states.</summary>
    /// <param name="state">The safe facts.</param>
    /// <returns>The statement.</returns>
    private static string Accounts(HostHealthState state) => state switch
    {
        { HasLimitedAccount: true } => "Account usage or credit limit reported. Review locally.",
        { HasUnknownAccount: true } => "An account state is unknown.",
        { HasProviders: false } => "Account observations unavailable.",
        _ => "Accounts report available usage.",
    };
}
