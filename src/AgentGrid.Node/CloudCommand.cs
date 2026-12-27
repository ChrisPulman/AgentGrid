// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Node;

/// <summary>
/// Runs the node in the cloud of an agent's maker. The user cannot get at such a computer, so the agent there runs this command for them.
/// It does what is missing each time: everything in a new environment, and only the start of the programs after a pause.
/// </summary>
/// <param name="folder">The node's folder.</param>
/// <param name="network">The private network.</param>
/// <param name="startNode">Starts the node in the background.</param>
/// <param name="output">Receives messages.</param>
internal sealed class CloudCommand(string folder, ICloudNetwork network, Func<Task> startNode, TextWriter output)
{
    /// <summary>What to call a session that has no identifier.</summary>
    internal const string UnknownSession = "cloud";

    /// <summary>The option with the wait.</summary>
    private const string WaitOption = "wait";

    /// <summary>The variable with the session in the cloud of Claude.</summary>
    private const string SessionVariable = "CLAUDE_CODE_REMOTE_SESSION_ID";

    /// <summary>How often to look whether the node runs.</summary>
    private const int Attempts = 60;

    /// <summary>The longest name of a computer in a network.</summary>
    private const int NameLength = 63;

    /// <summary>The pause between two looks.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(500);

    /// <summary>How long one wait takes at most. An agent stops a command that takes longer than ten minutes.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(8);

    /// <summary>How long the environment stays awake without work.</summary>
    private static readonly TimeSpan _rest = TimeSpan.FromMinutes(20);

    /// <summary>The node's files.</summary>
    private readonly NodeStore _store = new(folder);

    /// <summary>Gets the file whose time tells when an agent worked last.</summary>
    private string MarkPath => Path.Combine(folder, "cloud.time");

    /// <summary>Creates the command for this computer.</summary>
    /// <param name="folder">The node's folder.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>The command.</returns>
    /// <exception cref="InvalidOperationException">This is no cloud environment.</exception>
    internal static CloudCommand Create(string folder, TextWriter output)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidOperationException("This command is for the Linux environments in the cloud of an agent. Use agentgrid-node setup on this computer.");
        }

        var key = Environment.GetEnvironmentVariable(CloudTailscale.KeyVariable) ?? string.Empty;
        var network = new CloudTailscale(Path.Combine(folder, "tailscale"), CloudTailscale.DownloadAsync, key);
        return new(folder, network, () => BackgroundProgram.StartAsync(Path.Combine(folder, "node.log"), Restart.Location, "run"), output);
    }

    /// <summary>Makes a name for the private network.</summary>
    /// <param name="name">The name of the node.</param>
    /// <returns>The name with the characters that a computer can have in its name.</returns>
    internal static string CreateHostName(string name)
    {
        var text = new StringBuilder("agentgrid-");
        foreach (var letter in name)
        {
            var next = char.IsAsciiLetterOrDigit(letter) ? char.ToLowerInvariant(letter) : '-';
            if (text.Length < NameLength && (next != '-' || text[^1] != '-'))
            {
                _ = text.Append(next);
            }
        }

        return text.ToString().TrimEnd('-');
    }

    /// <summary>Reads the options.</summary>
    /// <param name="settings">The settings from before.</param>
    /// <param name="options">The options.</param>
    /// <param name="session">The session in the cloud.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidOperationException">An option is not known.</exception>
    internal static NodeSettings Read(NodeSettings settings, ReadOnlySpan<string> options, string session)
    {
        var changed = settings with { Cloud = session };
        foreach (var option in options)
        {
            var split = option.IndexOf('=', StringComparison.Ordinal);
            var value = option[(split + 1)..].Trim();
            changed = option[..Math.Max(split, 0)] switch
            {
                "name" when value.Length > 0 => changed with { Name = value },
                "id" when Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) => changed with { Id = id },
                _ => throw new InvalidOperationException($"\"{option}\" is not an option. Write name=<name>, id=<identifier> or wait."),
            };
        }

        return changed;
    }

    /// <summary>Runs the command.</summary>
    /// <param name="options">The options.</param>
    /// <returns>Zero when the node can be reached.</returns>
    /// <exception cref="InvalidOperationException">An option is not known.</exception>
    internal async Task<int> RunAsync(ReadOnlyMemory<string> options)
    {
        if (!options.IsEmpty && options.Span[0] == WaitOption)
        {
            return await WaitAsync(_patience, _rest, CancellationToken.None).ConfigureAwait(false);
        }

        var settings = Read(_store.LoadSettings(), options.Span, FindSession());
        _store.SaveSettings(settings);
        var (status, link) = await network.ConnectAsync(CreateHostName(settings.Name), output, CancellationToken.None).ConfigureAwait(false);
        if (status.State != TailnetState.Connected)
        {
            await output.WriteLineAsync(link.Length > 0
                ? $"The user has to connect this environment with their Tailscale network. Show them this link, and run the same command again when they have signed in:\n{link}"
                : $"{status.Describe("this environment")} Run the same command again after that.").ConfigureAwait(false);
            return 1;
        }

        if (!await StartAsync().ConfigureAwait(false))
        {
            await output.WriteLineAsync($"The node does not start. {Path.Combine(folder, "node.log")} says why.").ConfigureAwait(false);
            return 1;
        }

        await File.WriteAllTextAsync(MarkPath, status.Address).ConfigureAwait(false);
        await ShowCodeAsync(settings, status.Address).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Keeps the command open while agents work, so that the environment is not paused in the middle of their work.</summary>
    /// <param name="patience">How long to wait at most.</param>
    /// <param name="rest">How long there must have been no work.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Zero.</returns>
    internal async Task<int> WaitAsync(TimeSpan patience, TimeSpan rest, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience);
        var isOver = false;
        try
        {
            isOver = await RestAsync(rest, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // It is time to report, because the agent does not wait longer for a command.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }

        var text = isOver ? "No agent has worked here for a while. This session can pause now. AgentGrid wakes it up with a message." : "The node is in use. Run this command again now.";
        await output.WriteLineAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Finds the session that the environment belongs to.</summary>
    /// <returns>Its identifier as the command line of the agent wants it.</returns>
    private static string FindSession()
    {
        const string Inner = "cse_";
        var session = Environment.GetEnvironmentVariable(SessionVariable) ?? string.Empty;
        session = session.StartsWith(Inner, StringComparison.Ordinal) ? $"session_{session[Inner.Length..]}" : session;
        return session.Length > 0 ? session : UnknownSession;
    }

    /// <summary>Waits until there has been no work for long enough.</summary>
    /// <param name="rest">How long there must have been none.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Whether that is so. Otherwise the node has stopped.</returns>
    private async Task<bool> RestAsync(TimeSpan rest, CancellationToken cancellationToken)
    {
        await using var link = await NodeConnector.ConnectAsync(NodeHost.ReadEndpoint(folder), Guid.Empty, cancellationToken).ConfigureAwait(false);
        while (await link.Reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (link.Reader.Kind == MessageKind.Status && IsOver(link.Reader, rest))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Starts the node unless it runs.</summary>
    /// <returns>Whether it runs.</returns>
    private async Task<bool> StartAsync()
    {
        if (NodeHost.IsRunning(folder))
        {
            return true;
        }

        await startNode().ConfigureAwait(false);
        for (var attempt = 0; attempt < Attempts && !NodeHost.IsRunning(folder); attempt++)
        {
            await Task.Delay(_pause).ConfigureAwait(false);
        }

        return NodeHost.IsRunning(folder);
    }

    /// <summary>Shows a pairing code when no master knows the node yet.</summary>
    /// <param name="settings">The node's settings.</param>
    /// <param name="address">Its address in the private network.</param>
    /// <returns>A task that ends when it is shown.</returns>
    private async Task ShowCodeAsync(NodeSettings settings, string address)
    {
        if (_store.LoadMasters() is [var master, ..])
        {
            var text = $"The node {settings.Name} runs again and {master.Name} connects to it by itself. For another pairing code, run agentgrid-node pair {address}";
            await output.WriteLineAsync(text).ConfigureAwait(false);
        }
        else
        {
            var ticket = NodeHost.CreateTicket(folder, address);
            var text = $"The node {settings.Name} runs. The user has to paste this line into Settings, Computers in AgentGrid. It works once, for 10 minutes:\n{ticket}";
            await output.WriteLineAsync(text).ConfigureAwait(false);
        }

        await output.WriteLineAsync("Now run the same program with \"cloud wait\", so that this environment stays awake while agents work.").ConfigureAwait(false);
    }

    /// <summary>Checks whether there has been no work for long enough.</summary>
    /// <param name="reader">The load of the node.</param>
    /// <param name="rest">How long there must have been none.</param>
    /// <returns>Whether that is so.</returns>
    private bool IsOver(FrameReader reader, TimeSpan rest)
    {
        var status = WireCodec.ReadStatus(reader.Payload);
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        if (status.Running + status.Queued > 0 || !File.Exists(MarkPath))
        {
            File.WriteAllText(MarkPath, string.Empty);
            return false;
        }

        return now - File.GetLastWriteTimeUtc(MarkPath) >= rest;
    }
}
