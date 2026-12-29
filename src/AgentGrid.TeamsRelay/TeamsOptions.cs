// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.TeamsRelay;

/// <summary>The single-tenant application identity.</summary>
/// <param name="TenantId">The permitted Entra tenant.</param>
/// <param name="AppId">The Azure Bot application identifier.</param>
/// <param name="AppSecret">The application credential.</param>
internal sealed record TeamsOptions(Guid TenantId, Guid AppId, string AppSecret)
{
    /// <summary>Reads and validates required identity settings.</summary>
    /// <param name="configuration">The host configuration.</param>
    /// <returns>The validated identity.</returns>
    /// <exception cref="InvalidOperationException">Required identity settings are absent.</exception>
    internal static TeamsOptions Read(IConfiguration configuration)
    {
        if (!Guid.TryParse(configuration["Teams:TenantId"], out var tenant) || tenant == Guid.Empty
            || !Guid.TryParse(configuration["Teams:AppId"], out var app) || app == Guid.Empty
            || string.IsNullOrWhiteSpace(configuration["Teams:AppSecret"]))
        {
            throw new InvalidOperationException("Teams:TenantId, Teams:AppId and Teams:AppSecret are required.");
        }

        return new(tenant, app, configuration["Teams:AppSecret"]!);
    }
}
