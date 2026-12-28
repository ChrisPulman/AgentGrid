// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Node;

/// <summary>Registers credential references exclusively through the node owner's CLI.</summary>
internal static class SecretCommand
{
    /// <summary>Maximum consent lifetime in minutes.</summary>
    private const int MaximumMinutes = 1_440;

    /// <summary>Allow arguments without the optional Master name.</summary>
    private const int AllowWords = 6;

    /// <summary>Revoke arguments without the optional Master name.</summary>
    private const int RevokeWords = 3;

    /// <summary>List arguments without the optional Master name.</summary>
    private const int ListWords = 2;

    /// <summary>Position of the consent duration.</summary>
    private const int MinutesIndex = 5;

    /// <summary>Runs a local reference authorization command without resolving secrets.</summary>
    /// <param name="args">Action and positional arguments.</param>
    /// <param name="output">Human-readable metadata output.</param>
    /// <param name="nodeFolder">Optional node profile.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, string? nodeFolder = null)
    {
        try
        {
            var words = RequiredWords(args);
            var project = ReadProject(args);
            var node = nodeFolder ?? AgentGridPaths.Node;
            var master = args.Length > words ? args[^1] : string.Empty;
            var registry = new SecretRegistry(node);
            if (args[0] == "list")
            {
                return await ListAsync(registry, node, project, master, output).ConfigureAwait(false);
            }

            Change(registry, project, master, args);
            await output.WriteLineAsync("Project credential authorization updated for the selected Master.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            await output.WriteLineAsync("Credential command failed. Run agentgrid-node help for the secrets command syntax.").ConfigureAwait(false);
            return Program.Failure;
        }
    }

    /// <summary>Reads a nonempty project scope.</summary>
    /// <param name="args">Validated argument count.</param>
    /// <returns>The selected project identifier.</returns>
    /// <exception cref="ArgumentException">The scope is invalid.</exception>
    private static Guid ReadProject(string[] args) => Guid.TryParse(args[1], out var project) && project != Guid.Empty
        ? project
        : throw new ArgumentException("Select a project identifier.", nameof(args));

    /// <summary>Validates exact positional arity and optional identity selection.</summary>
    /// <param name="args">Action arguments.</param>
    /// <returns>Required word count.</returns>
    /// <exception cref="ArgumentException">Arguments have invalid arity or identity selection.</exception>
    private static int RequiredWords(string[] args)
    {
        var words = args.Length == 0 ? 0 : args[0] switch
        {
            "allow" => AllowWords,
            "revoke" => RevokeWords,
            "list" => ListWords,
            _ => 0,
        };
        if (words == 0 || (args.Length != words && args.Length != words + 1))
        {
            throw new ArgumentException("Invalid credential command arguments.", nameof(args));
        }

        if (args.Length > words && string.IsNullOrWhiteSpace(args[^1]))
        {
            throw new ArgumentException("Select a unique paired Master name.", nameof(args));
        }

        return words;
    }

    /// <summary>Changes metadata using the selected owner's live pairing.</summary>
    /// <param name="registry">Private node registry.</param>
    /// <param name="project">Exact project.</param>
    /// <param name="master">Paired owner selection.</param>
    /// <param name="args">Validated positional arguments.</param>
    /// <exception cref="ArgumentException">The consent duration is missing or outside its bounds.</exception>
    private static void Change(SecretRegistry registry, Guid project, string master, string[] args)
    {
        if (args[0] == "revoke")
        {
            registry.Revoke(project, master, args[2]);
            return;
        }

        if (!int.TryParse(args[MinutesIndex], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 1 or > MaximumMinutes)
        {
            throw new ArgumentException("Consent must last from one minute to one day.", nameof(args));
        }

        registry.Allow(project, master, new(args[2], args[3], args[4], TimeProvider.System.GetUtcNow().AddMinutes(minutes)));
    }

    /// <summary>Lists approved names, providers and expiration without references or values.</summary>
    /// <param name="registry">Private metadata registry.</param>
    /// <param name="node">Node profile.</param>
    /// <param name="project">Exact project.</param>
    /// <param name="master">Unique paired name.</param>
    /// <param name="output">Metadata destination.</param>
    /// <returns>Success.</returns>
    private static async Task<int> ListAsync(SecretRegistry registry, string node, Guid project, string master, TextWriter output)
    {
        var grants = registry.List(project, PreviewGrants.MasterHash(node, master));
        if (grants.Length == 0)
        {
            await output.WriteLineAsync("No approved credential references for this project and Master.").ConfigureAwait(false);
        }

        foreach (var grant in grants)
        {
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{grant.Name} {grant.Source} {grant.Expires:O}")).ConfigureAwait(false);
        }

        return 0;
    }
}
