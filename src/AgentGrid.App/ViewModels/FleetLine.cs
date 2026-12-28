// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Reporting;

namespace AgentGrid.App.ViewModels;

/// <summary>Displays a reporting bucket with explicit missing counters.</summary>
/// <param name="Period">UTC period.</param>
/// <param name="Scope">Project, agent, model and host.</param>
/// <param name="Tokens">Input and output tokens.</param>
/// <param name="Cache">Cache efficiency for measured input.</param>
/// <param name="Cost">Price estimate only.</param>
/// <param name="Detail">Coverage details.</param>
internal sealed record FleetLine(string Period, string Scope, string Tokens, string Cache, string Cost, string Detail)
{
    /// <summary>Formats a row without inferring missing values.</summary>
    /// <param name="row">One reporting bucket.</param>
    /// <returns>Desktop display values.</returns>
    internal static FleetLine From(FleetRow row)
    {
        var project = row.Project.Length == 0 ? "No project" : row.Project;
        var model = row.Model.Length == 0 ? "Provider default" : row.Model;
        var period = row.Month == 0 ? $"{row.Year}" : $"{row.Year}-{row.Month:00}";
        var cache = row.CacheEligibleInputTokens == 0 ? "Cache unavailable" : $"{(decimal)row.CachedInputTokens / row.CacheEligibleInputTokens:P1} cache hits";
        var price = row.EstimatedUsd is { } usd ? $"Est. USD {usd:N4}" : "Unpriced";
        var quality = $"{row.Finished}/{row.Runs} finished · {row.Reports} reported · {row.MissingCache} missing cache · {row.UnpricedRuns} unpriced · {row.PartialReports} partial";
        return new(period, $"{project}  ·  {row.Agent} / {model}  ·  {row.Host}", $"{row.InputTokens:N0} in   {row.OutputTokens:N0} out", cache, price, quality);
    }
}
