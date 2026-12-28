// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Node;

/// <summary>Lets the node owner register exact workspace listeners and inspect active Master forwards.</summary>
internal static class ServicesCommand
{
    /// <summary>Approval action.</summary>
    private const string Allow = "allow";

    /// <summary>Revocation action.</summary>
    private const string Revoke = "revoke";

    /// <summary>Registered listener inventory.</summary>
    private const string List = "list";

    /// <summary>Active forward inventory.</summary>
    private const string Status = "status";

    /// <summary>Number of words in an option pair.</summary>
    private const int PairWords = 2;

    /// <summary>Handles owner CLI actions without accepting task credentials.</summary>
    /// <param name="args">Action and options.</param>
    /// <param name="output">Human-readable command result.</param>
    /// <param name="nodeFolder">Existing node store or the default.</param>
    /// <param name="masterFolder">Master store for local forward status.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, string? nodeFolder = null, string? masterFolder = null)
    {
        try
        {
            if (args is [Status])
            {
                return await StatusAsync(masterFolder ?? AgentGridPaths.Master, output).ConfigureAwait(false);
            }

            var options = Parse(args);
            var node = nodeFolder ?? AgentGridPaths.Node;
            if (options.Action is Allow or Revoke)
            {
                PreviewGrants.Set(node, options.Folder, options.Master, options.Port, options.Action == Allow);
                await output.WriteLineAsync("Workspace service authorization updated for the selected Master.").ConfigureAwait(false);
                return 0;
            }

            return await InventoryAsync(node, options, output).ConfigureAwait(false);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            await output.WriteLineAsync("Service command failed. Check the existing directory, paired Master and port. See agentgrid-node help for service command options.").ConfigureAwait(false);
            return Program.Failure;
        }
    }

    /// <summary>Identifies the public listener operations without capturing the Windows service entry point.</summary>
    /// <param name="action">First service argument.</param>
    /// <returns>Whether it belongs to this command.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Handles(string action) => action is Allow or Revoke or List or Status;

    /// <summary>Shows the current listening ports.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="options">Workspace selection.</param>
    /// <param name="output">Command output.</param>
    /// <returns>Success.</returns>
    private static async Task<int> InventoryAsync(string node, Options options, TextWriter output)
    {
        var hash = PreviewGrants.MasterHash(node, options.Master);
        var ports = PreviewGrants.List(node, options.Folder, hash);
        if (ports.Length == 0)
        {
            await output.WriteLineAsync("No approved IPv4 loopback services are listening for this workspace and Master.").ConfigureAwait(false);
        }

        foreach (var port in ports)
        {
            await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"tcp 127.0.0.1:{port}")).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Reads active local loopback mappings written by the Master.</summary>
    /// <param name="folder">Master profile.</param>
    /// <param name="output">Status destination.</param>
    /// <returns>Success.</returns>
    private static async Task<int> StatusAsync(string folder, TextWriter output)
    {
        var mappings = PreviewStatus.Read(folder);
        if (mappings.Length == 0)
        {
            await output.WriteLineAsync("No workspace forwards are active in this Master profile.").ConfigureAwait(false);
        }

        foreach (var mapping in mappings)
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{mapping.HostName} ({mapping.HostId:D}) {mapping.Folder} remote {mapping.RemotePort} -> {mapping.Url}");
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Accepts only unique known option pairs appropriate for the action.</summary>
    /// <param name="args">CLI arguments.</param>
    /// <returns>The validated request.</returns>
    /// <exception cref="ArgumentException">An option is missing, duplicated or unsuitable.</exception>
    private static Options Parse(string[] args)
    {
        if (args.Length == 0 || args[0] is not (Allow or Revoke or List) || args.Length % PairWords != 1)
        {
            throw new ArgumentException("Select a service action with option pairs.", nameof(args));
        }

        return ParseOptions(args);
    }

    /// <summary>Validates the workspace and port arguments.</summary>
    /// <param name="args">Action and option pairs.</param>
    /// <returns>The command options.</returns>
    /// <exception cref="ArgumentException">An option is invalid.</exception>
    private static Options ParseOptions(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += PairWords)
        {
            if (args[index] is not ("--directory" or "--master" or "--port") || !values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException("The service option is unknown or duplicated.", nameof(args));
            }
        }

        if (!values.TryGetValue("--directory", out var folder) || !Path.IsPathFullyQualified(folder))
        {
            throw new ArgumentException("Select an existing absolute workspace.", nameof(args));
        }

        var action = args[0];
        var port = Port(values.GetValueOrDefault("--port"), action);
        return new(action, folder, values.GetValueOrDefault("--master", string.Empty), port);
    }

    /// <summary>Requires a port only for grant changes.</summary>
    /// <param name="text">Optional port text.</param>
    /// <param name="action">Requested operation.</param>
    /// <returns>The selected port or zero for listing.</returns>
    /// <exception cref="ArgumentException">The port is missing, out of range or unexpected.</exception>
    private static int Port(string? text, string action)
    {
        if (action == List && text is null)
        {
            return 0;
        }

        if (action != List && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= ushort.MaxValue)
        {
            return port;
        }

        throw new ArgumentException("Specify one service port for allow or revoke.", nameof(text));
    }

    /// <summary>Validated local request.</summary>
    /// <param name="Action">Grant change or list.</param>
    /// <param name="Folder">Exact workspace.</param>
    /// <param name="Master">Selected paired identity.</param>
    /// <param name="Port">Grant port or zero for listing.</param>
    private sealed record Options(string Action, string Folder, string Master, int Port);
}
