// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Pins forge API requests to the origin host and authenticated account.</summary>
internal static partial class ForgeTransport
{
    /// <summary>The explicit API host option.</summary>
    private const string HostOption = "--hostname";

    /// <summary>The largest accepted CLI response.</summary>
    private const int MaximumResponse = 4_000_000;

    /// <summary>Resolves the origin and the CLI account used to access it.</summary>
    /// <param name="root">The repository checkout.</param>
    /// <param name="token">Stops Git and account inspection.</param>
    /// <param name="call">Optional API runner for isolated verification.</param>
    /// <returns>The pinned destination and account.</returns>
    internal static async Task<ForgeTarget> ResolveAsync(string root, CancellationToken token, ForgeCall? call = null)
    {
        var target = Parse(await DestinationAsync(root, token).ConfigureAwait(false));
        var output = await (call ?? RawAsync)(target, ["api", HostOption, target.Host, "user"], token).ConfigureAwait(false);
        return target with { Account = ReadAccount(target, output) };
    }

    /// <summary>Rechecks the account before executing a request for a reviewed target.</summary>
    /// <param name="target">The pinned forge destination.</param>
    /// <param name="arguments">Explicit API command arguments.</param>
    /// <param name="token">Stops the API call.</param>
    /// <returns>The complete bounded response.</returns>
    /// <exception cref="InvalidOperationException">The active account or host has changed.</exception>
    internal static async Task<string> RunAsync(ForgeTarget target, string[] arguments, CancellationToken token)
    {
        RequireArguments(target, arguments);
        var current = await RawAsync(target, ["api", HostOption, target.Host, "user"], token).ConfigureAwait(false);
        RequireAccount(target, current);
        return await RawAsync(target, arguments, token).ConfigureAwait(false);
    }

    /// <summary>Requires the same signed-in account as the reviewed target.</summary>
    /// <param name="target">The reviewed destination.</param>
    /// <param name="json">The current API user.</param>
    /// <exception cref="InvalidOperationException">The account changed.</exception>
    internal static void RequireAccount(ForgeTarget target, string json)
    {
        if (target.Account.Length == 0 || !string.Equals(target.Account, ReadAccount(target, json), StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The forge account changed. Refresh the review before continuing.");
        }
    }

    /// <summary>Creates a shell-free request without repository inference.</summary>
    /// <param name="target">The validated destination.</param>
    /// <param name="arguments">The API arguments.</param>
    /// <returns>The process configuration.</returns>
    internal static ProcessStartInfo CreateStart(ForgeTarget target, string[] arguments)
    {
        RequireArguments(target, arguments);
        var start = new ProcessStartInfo(target.GitLab ? "glab" : "gh", arguments)
        {
            WorkingDirectory = Path.GetTempPath(),
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var name in new[] { "GH_REPO", "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE", "GH_DEBUG", "GLAB_DEBUG" })
        {
            _ = start.Environment.Remove(name);
        }

        start.Environment["GH_HOST"] = target.Host;
        start.Environment["GITLAB_HOST"] = target.Host;
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["GLAB_PROMPT_DISABLED"] = "1";
        start.Environment["GLAB_CHECK_UPDATE"] = "false";
        start.Environment["NO_COLOR"] = "1";
        start.Environment["LC_ALL"] = "C";
        return start;
    }

    /// <summary>Rejects requests that could select a different CLI host.</summary>
    /// <param name="target">The selected repository.</param>
    /// <param name="arguments">The requested API operation.</param>
    /// <exception cref="InvalidOperationException">The request is not explicitly scoped.</exception>
    private static void RequireArguments(ForgeTarget target, string[] arguments)
    {
        RequireTarget(target);
        if (arguments.Length == 0 || arguments[0] != "api")
        {
            throw new InvalidOperationException("Choose a validated forge API destination.");
        }

        var hosts = 0;
        for (var index = 1; index < arguments.Length; index++)
        {
            if (!arguments[index].StartsWith(HostOption, StringComparison.Ordinal))
            {
                continue;
            }

            if (arguments[index] != HostOption || index + 1 >= arguments.Length || arguments[index + 1] != target.Host)
            {
                throw new InvalidOperationException("Every forge request must use its reviewed host.");
            }

            hosts++;
            index++;
        }

        if (hosts != 1)
        {
            throw new InvalidOperationException("Every forge request must name its reviewed host exactly once.");
        }
    }

    /// <summary>Requires target metadata to match its original repository URL.</summary>
    /// <param name="target">The destination being reviewed.</param>
    /// <exception cref="InvalidOperationException">The metadata has changed.</exception>
    private static void RequireTarget(ForgeTarget target)
    {
        var parsed = Parse(target.Url);
        if (parsed.Host != target.Host || parsed.Repository != target.Repository || parsed.GitLab != target.GitLab)
        {
            throw new InvalidOperationException("The forge destination changed. Refresh the review.");
        }
    }

    /// <summary>Reads a bounded identity without including private response details in errors.</summary>
    /// <param name="target">The forge type.</param>
    /// <param name="json">The API user response.</param>
    /// <returns>The login name.</returns>
    /// <exception cref="InvalidOperationException">The account response is invalid.</exception>
    private static string ReadAccount(ForgeTarget target, string json)
    {
        const int maximumIdentity = 256;
        if (json.Length > MaximumResponse)
        {
            throw new InvalidOperationException("The forge account response exceeded the review limit.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var login = document.RootElement.TryGetProperty(target.GitLab ? "username" : "login", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (!string.IsNullOrWhiteSpace(login) && login.Length <= maximumIdentity)
            {
                return login;
            }
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Sign in to the forge CLI and refresh the review.");
        }

        throw new InvalidOperationException("Sign in to the forge CLI and refresh the review.");
    }

    /// <summary>Runs the selected CLI with bounded, credential-free failure reporting.</summary>
    /// <param name="target">The host and CLI.</param>
    /// <param name="arguments">The explicit API arguments.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>The API response.</returns>
    /// <exception cref="InvalidOperationException">The CLI is unavailable or the request failed.</exception>
    private static async Task<string> RawAsync(ForgeTarget target, string[] arguments, CancellationToken token)
    {
        try
        {
            var result = await ToolProcess.RunAsync(CreateStart(target, arguments), token).ConfigureAwait(false);
            if (!result.IsSuccess || result.Output.Length > MaximumResponse)
            {
                throw new InvalidOperationException("The forge API request failed or exceeded the review limit. Check CLI sign-in and repository access.");
            }

            return result.Output;
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"Install {(target.GitLab ? "glab" : "gh")} and sign in to {target.Host} on this computer.", exception);
        }
    }
}
