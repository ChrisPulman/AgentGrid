// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Builds ephemeral Git authentication without repository or global command configuration.</summary>
internal static partial class RepositoryCatalog
{
    /// <summary>Creates a private Git configuration and process-only authentication headers.</summary>
    /// <param name="repository">The validated repository.</param>
    /// <param name="secret">The short-lived provider credential.</param>
    /// <param name="staging">The operation-owned staging directory.</param>
    /// <returns>The process environment overrides.</returns>
    private static Dictionary<string, string> CloneEnvironment(HostedRepository repository, string secret, string staging)
    {
        var hooks = Path.Combine(staging, "hooks");
        _ = Directory.CreateDirectory(hooks);
        var config = Path.Combine(staging, "gitconfig");
        File.WriteAllText(config, string.Empty);
        var authorization = repository.Provider == GitHub ? $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"x-access-token:{secret}"))}" : $"Bearer {secret}";
        return new()
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "Never",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = config,
            ["GIT_ATTR_NOSYSTEM"] = "1",
            ["GIT_CONFIG_COUNT"] = "3",
            ["GIT_CONFIG_KEY_0"] = $"http.{repository.Url.GetLeftPart(UriPartial.Authority)}/.extraheader",
            ["GIT_CONFIG_VALUE_0"] = $"Authorization: {authorization}",
            ["GIT_CONFIG_KEY_1"] = "credential.helper",
            ["GIT_CONFIG_VALUE_1"] = string.Empty,
            ["GIT_CONFIG_KEY_2"] = "core.hooksPath",
            ["GIT_CONFIG_VALUE_2"] = hooks,
        };
    }

    /// <summary>Reports cleanup failures separately when the checkout is already in place.</summary>
    /// <param name="staging">Operation-owned scratch folder.</param>
    /// <param name="committed">Whether the destination was published.</param>
    /// <returns>A warning for an otherwise successful checkout.</returns>
    private static string RemoveStaging(string staging, bool committed)
    {
        try
        {
            Directory.Delete(staging, true);
            return string.Empty;
        }
        catch (Exception error) when (committed && error is IOException or UnauthorizedAccessException)
        {
            return $" Could not remove the temporary directory at {staging}.";
        }
    }
}
