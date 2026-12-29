// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Resolves a user-designated alternative against the installation that actually won the worker slot.</summary>
internal static class WorkerModel
{
    /// <summary>Checks both choices against the current catalog, including full IDs behind aliases.</summary>
    /// <param name="worker">The saved worker profile.</param>
    /// <param name="agent">The current installation.</param>
    /// <returns>A distinct, explicitly selected model when available.</returns>
    internal static ModelInfo? Alternative(NodeProfile worker, AgentInstallation? agent)
    {
        if (worker.IsUltracode || string.IsNullOrWhiteSpace(worker.EconomyModel) || agent is null || agent.Id != worker.InstallationId)
        {
            return null;
        }

        var primary = worker.Model.Length == 0
            ? Array.Find(agent.Models, static model => model.IsDefault)
            : Array.Find(agent.Models, model => model.Is(worker.Model));
        var other = Array.Find(agent.Models, model => model.Is(worker.EconomyModel));
        return primary is null || other is null || SameOrDefault(primary, other) ? null : other;
    }

    /// <summary>Overrides only the current run, retaining an effort only when supported.</summary>
    /// <param name="worker">The selected worker.</param>
    /// <param name="agent">The current installation.</param>
    /// <returns>The effective profile for the lane, usage and provider request.</returns>
    internal static NodeProfile ForRoutineWork(NodeProfile worker, AgentInstallation? agent) =>
        Alternative(worker, agent) is { } alternative
            ? worker with
            {
                Model = worker.EconomyModel,
                Effort = alternative.Efforts.Contains(worker.Effort) ? worker.Effort : string.Empty,
            }
            : worker;

    /// <summary>Rejects placeholders and aliases of the current model.</summary>
    /// <param name="primary">The current model.</param>
    /// <param name="other">The alternative.</param>
    /// <returns>Whether the alternative would fail to select a distinct model.</returns>
    private static bool SameOrDefault(ModelInfo primary, ModelInfo other) =>
        other.Id is "" or "default"
            || primary.Is(other.Id) || other.Is(primary.Id) || (other.FullId.Length > 0 && primary.Is(other.FullId));
}
