// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Managed;

namespace AgentGrid.Node;

/// <summary>Shows managed settings resolved on the local node.</summary>
internal static class ManagedSettingsCommand
{
    /// <summary>The exit code for invalid command syntax.</summary>
    private const int UsageError = 2;

    /// <summary>Inspects settings for the node or one project.</summary>
    /// <param name="args">The action and optional project identity and folder.</param>
    /// <param name="output">Receives the report.</param>
    /// <param name="node">The local node profile directory.</param>
    /// <param name="cancellationToken">Stops the inspection.</param>
    /// <returns>Zero when inspection succeeds.</returns>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, string node, CancellationToken cancellationToken)
    {
        if (!TryScope(args, out var project, out var folder))
        {
            await output.WriteLineAsync("settings effective [<project-guid> <absolute-folder>]".AsMemory(), cancellationToken).ConfigureAwait(false);
            return UsageError;
        }

        ManagedReport report;
        try
        {
            report = await new ManagedPolicy(node).InspectAsync(project, folder, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            await output.WriteLineAsync("Could not inspect managed settings. Check the local policy files.".AsMemory(), cancellationToken).ConfigureAwait(false);
            return Program.Failure;
        }

        await WriteAsync(report, output, cancellationToken).ConfigureAwait(false);
        return report.Success ? 0 : Program.Failure;
    }

    /// <summary>Validates the optional project scope.</summary>
    /// <param name="args">The action and optional scope.</param>
    /// <param name="project">The project identity, or empty for node scope.</param>
    /// <param name="folder">The absolute project folder, or empty for node scope.</param>
    /// <returns>Whether the complete command is valid.</returns>
    private static bool TryScope(string[] args, out Guid project, out string folder)
    {
        project = Guid.Empty;
        folder = string.Empty;
        if (args is ["effective"])
        {
            return true;
        }

        if (args is not ["effective", var id, var path] || !Guid.TryParse(id, out project) || project == Guid.Empty || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        folder = path;
        return true;
    }

    /// <summary>Writes each effective value with its provenance and lock state.</summary>
    /// <param name="report">The inspected settings.</param>
    /// <param name="output">Receives the report.</param>
    /// <param name="cancellationToken">Stops writing.</param>
    /// <returns>A task representing the output operation.</returns>
    private static async Task WriteAsync(ManagedReport report, TextWriter output, CancellationToken cancellationToken)
    {
        await output.WriteLineAsync($"Status: {report.Status}".AsMemory(), cancellationToken).ConfigureAwait(false);
        foreach (var source in report.Sources)
        {
            await output.WriteLineAsync($"Source: {source}".AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        foreach (var setting in report.Settings)
        {
            await output.WriteLineAsync($"{setting.Name} = {setting.Value}; source: {setting.Source}; locked: {setting.Locked}; {setting.Detail}".AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }
}
