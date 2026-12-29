// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Accounts;

/// <summary>Checks account choices against current provider metadata without changing node settings.</summary>
internal static class AccountPresets
{
    /// <summary>Checks whether a preset can be used by the current installation.</summary>
    /// <param name="preset">The saved choices.</param>
    /// <param name="node">The installation currently advertised by its host.</param>
    /// <returns>An actionable problem, or an empty string when the choices can be used.</returns>
    internal static string Validate(AccountPreset preset, NodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(node);
        if (string.IsNullOrWhiteSpace(preset.Label) || string.IsNullOrWhiteSpace(preset.InstallationId))
        {
            return "Name the preset and select an installed account.";
        }

        if (preset.HostId != node.HostId || preset.InstallationId != node.InstallationId)
        {
            return "This preset belongs to another installed account. Select its original host and agent.";
        }

        if (!Enum.IsDefined(node.Agent.Kind) || node.Agent.Kind == AgentKind.None)
        {
            return "The account provider is unknown. Refresh the installed agent before using this preset.";
        }

        return IsAvailable(node)
            ? ValidateChoices(preset, node.Agent.Models)
            : "The account is unavailable. Reconnect its host, sign in again, or restore its usage before trying this preset.";
    }

    /// <summary>Describes where an account is owned without showing installation identifiers or credentials.</summary>
    /// <param name="node">The installed agent.</param>
    /// <returns>A human-readable ownership description.</returns>
    internal static string Describe(NodeViewModel node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var host = string.IsNullOrWhiteSpace(node.HostName) ? "its host" : node.HostName;
        var name = string.IsNullOrWhiteSpace(node.Name) ? node.Agent.Kind.ToString() : node.Name;
        return $"{name} ({node.Agent.Kind}) account managed by {host}. Sign-in and credentials stay with that installed agent.";
    }

    /// <summary>Creates task choices without changing saved settings or running work.</summary>
    /// <param name="preset">The choices to apply.</param>
    /// <param name="node">The current installation.</param>
    /// <returns>An independent task profile.</returns>
    /// <exception cref="InvalidOperationException">The preset cannot be used by the current installation.</exception>
    internal static NodeProfile WithPreset(AccountPreset preset, NodeViewModel node)
    {
        var error = Validate(preset, node);
        if (error.Length > 0)
        {
            throw new InvalidOperationException(error);
        }

        var profile = node.ToProfile();
        var model = FindModel(node.Agent.Models, preset.Model);
        return profile with
        {
            Model = preset.Model,
            Effort = preset.Effort,
            EconomyModel = profile.Model == preset.Model ? profile.EconomyModel : string.Empty,
            IsUltracode = profile.IsUltracode && model?.HasUltracode == true,
        };
    }

    /// <summary>Checks choices using only the models advertised by this provider.</summary>
    /// <param name="preset">The requested choices.</param>
    /// <param name="models">The provider's current catalog.</param>
    /// <returns>A problem, or an empty string.</returns>
    private static string ValidateChoices(AccountPreset preset, ModelInfo[] models)
    {
        if (preset.Model is null || preset.Effort is null)
        {
            return "Select a model and effort, or use the provider's defaults.";
        }

        var model = FindModel(models, preset.Model);
        if (model is null)
        {
            return "The provider no longer lists this model or its default. Refresh models and update the preset.";
        }

        return preset.Effort.Length == 0 || Array.Exists(model.Efforts, effort => effort == preset.Effort)
            ? string.Empty
            : "The selected model does not support this effort. Update the preset's effort.";
    }

    /// <summary>Checks connection, current cooldown, and the latest account state.</summary>
    /// <param name="node">The installed agent.</param>
    /// <returns>Whether the account can accept a new task.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsAvailable(NodeViewModel node) => node.IsReady
        && node.Agent.IsAvailable(TimeProvider.System.GetUtcNow())
        && node.Agent.Account is AccountState.Unknown or AccountState.Ready;

    /// <summary>Finds the explicit model or the provider's advertised default.</summary>
    /// <param name="models">The current catalog.</param>
    /// <param name="model">The explicit model or an empty string.</param>
    /// <returns>The matching model, or null when unsupported.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ModelInfo? FindModel(ModelInfo[] models, string model) =>
        Array.Find(models, candidate => model.Length == 0 ? candidate.IsDefault : candidate.Is(model));
}
