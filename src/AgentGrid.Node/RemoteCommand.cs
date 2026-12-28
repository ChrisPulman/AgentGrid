// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Node;

/// <summary>Owns a loopback node for the lifetime of an authenticated remote session.</summary>
internal static class RemoteCommand
{
    /// <summary>The ready record shared with the Master.</summary>
    internal const string Ready = "AGENTGRID-REMOTE-1";

    /// <summary>The profile ownership record.</summary>
    private const string Marker = "remote.owner";

    /// <summary>The required number of options.</summary>
    private const int OptionCount = 3;

    /// <summary>The first-time allocation mode.</summary>
    private const string Create = "create";

    /// <summary>Runs a node below this user's node folder.</summary>
    /// <param name="args">The profile identifier, port and create or resume choice.</param>
    /// <param name="input">The session lifetime.</param>
    /// <param name="output">The ready record.</param>
    /// <returns>The command status.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<int> RunAsync(string[] args, TextReader input, TextWriter output) =>
        RunAsync(args, AgentGridPaths.Node, input, output, static path => NodeHost.TryStart(path));

    /// <summary>Runs an isolated owned profile without changing the normal node settings.</summary>
    /// <param name="args">The profile identifier, port and create or resume choice.</param>
    /// <param name="root">The user's node folder.</param>
    /// <param name="input">An open stream while the remote transport lives.</param>
    /// <param name="output">The readiness writer.</param>
    /// <param name="start">Starts the node.</param>
    /// <returns>The exit status.</returns>
    /// <exception cref="IOException">The profile is unowned, invalid or already running.</exception>
    internal static async Task<int> RunAsync(string[] args, string root, TextReader input, TextWriter output, Func<string, NodeHost?> start)
    {
        if (!ReadOptions(args, out var id, out var port))
        {
            await output.WriteLineAsync("Use remote <profile-guid-N> <port> <create|resume>.").ConfigureAwait(false);
            return Program.Failure;
        }

        var folder = PrepareFolder(root, id, args[2] == Create);
        var lockPath = Path.Combine(folder, "remote.lock");
        RequireOrdinary(lockPath);
        await using var guard = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var node = Path.Combine(folder, "node");
        RequireOrdinary(node);
        if (args[2] == Create)
        {
            PrivateFile.CreateFolder(node);
        }

        var store = new NodeStore(node);
        PrepareSettings(store, id, port, args[2] == Create);
        await using var host = start(node) ?? throw new IOException("This managed node is already running.");
        var ticket = "-";
        if (args[2] == Create)
        {
            var offer = PairingTicket.Create([NodeSettings.LoopbackAddress], host.Endpoint.Port, host.Endpoint.Fingerprint);
            NodeAuthority.Offer(store, TimeProvider.System, offer);
            ticket = offer.ToString();
        }

        await output.WriteLineAsync($"{Ready} {store.LoadSettings().Id:N} {ticket}").ConfigureAwait(false);
        await output.FlushAsync().ConfigureAwait(false);
        while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.Equals(line, "stop", StringComparison.Ordinal))
            {
                break;
            }
        }

        return 0;
    }

    /// <summary>Validates the exact command words before inspecting profile paths.</summary>
    /// <param name="args">The profile, port and mode.</param>
    /// <param name="id">The requested identity.</param>
    /// <param name="port">The remote listener port.</param>
    /// <returns>Whether all options are valid.</returns>
    private static bool ReadOptions(string[] args, out Guid id, out int port)
    {
        id = Guid.Empty;
        port = 0;
        return args.Length == OptionCount && Guid.TryParseExact(args[0], "N", out id) && id != Guid.Empty
            && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port is >= 0 and <= ushort.MaxValue && args[2] is Create or "resume";
    }

    /// <summary>Creates a new profile or verifies the existing ownership record.</summary>
    /// <param name="root">The ordinary node's directory.</param>
    /// <param name="id">The session profile identifier.</param>
    /// <param name="create">Whether to allocate a fresh profile.</param>
    /// <returns>The isolated profile path.</returns>
    /// <exception cref="IOException">An existing path is unowned or redirects elsewhere.</exception>
    private static string PrepareFolder(string root, Guid id, bool create)
    {
        var parent = Path.Combine(root, "remote");
        var folder = Path.Combine(parent, id.ToString("N", CultureInfo.InvariantCulture));
        RequireOrdinary(root);
        RequireOrdinary(parent);
        RequireOrdinary(folder);
        if (create && Directory.Exists(folder))
        {
            throw new IOException("This remote profile already exists. Resume the paired profile or create another identifier.");
        }

        if (create)
        {
            PrivateFile.CreateFolder(parent);
            PrivateFile.CreateFolder(folder);
            if (!PrivateFile.TryCreate(Path.Combine(folder, Marker), Encoding.UTF8.GetBytes($"{Ready}\n{id:N}")))
            {
                throw new IOException("Another session owns this remote profile.");
            }
        }

        var marker = Path.Combine(folder, Marker);
        RequireOrdinary(marker);
        if (!File.Exists(marker) || File.ReadAllText(marker) != $"{Ready}\n{id:N}")
        {
            throw new IOException("This is not an AgentGrid managed remote profile.");
        }

        return folder;
    }

    /// <summary>Preserves pairing and identity while enforcing a loopback listener.</summary>
    /// <param name="store">The isolated store.</param>
    /// <param name="id">The newly allocated node identifier.</param>
    /// <param name="port">The remote loopback port.</param>
    /// <param name="create">Whether the profile is fresh.</param>
    /// <exception cref="IOException">A resumed profile is missing its pairing or certificate.</exception>
    private static void PrepareSettings(NodeStore store, Guid id, int port, bool create)
    {
        RequireOrdinary(store.SettingsPath);
        RequireOrdinary(store.CertificatePath);
        if (!create && (!File.Exists(store.SettingsPath) || !File.Exists(store.CertificatePath) || store.LoadMasters().Length == 0))
        {
            throw new IOException("Pair this managed node before reconnecting. Its settings, certificate and trusted Master must still exist.");
        }

        var settings = create ? new NodeSettings { Id = id, Name = $"{Environment.MachineName} remote" } : store.LoadSettings();
        if (settings.Id != id)
        {
            throw new IOException("The remote profile identity changed.");
        }

        store.SaveSettings(settings with { Address = NodeSettings.LoopbackAddress, Port = port, IsPrivate = false });
    }

    /// <summary>Refuses symbolic links and Windows junctions in a managed path.</summary>
    /// <param name="path">The path to inspect.</param>
    /// <exception cref="IOException">The path redirects to another resource.</exception>
    private static void RequireOrdinary(string path)
    {
        if ((Directory.Exists(path) || File.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Managed remote node paths must not be symbolic links or junctions.");
        }
    }
}
