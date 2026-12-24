// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security.Principal;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Lets the owner of the node decide about newer versions that a master brings.</summary>
internal static class UpdateCommand
{
    /// <summary>How long to wait for the node.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(50);

    /// <summary>Shows or changes whether masters may update this node.</summary>
    /// <param name="choice">The choice, or an empty string to show it.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">There is no such choice.</exception>
    internal static async Task<int> ChooseAsync(string choice, TextWriter output)
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        var chosen = settings.Updates;
        if (choice.Length > 0)
        {
            if (!Enum.TryParse(choice, ignoreCase: true, out chosen) || !Enum.IsDefined(chosen))
            {
                throw new InvalidOperationException("Use agentgrid-node updates automatic, agentgrid-node updates ask or agentgrid-node updates never.");
            }

            store.SaveSettings(settings with { Updates = chosen });
        }

        await output.WriteLineAsync(chosen switch
        {
            UpdateChoice.Automatic => "Masters bring newer versions, and the node installs them when no agent works.",
            UpdateChoice.Ask => "Masters bring newer versions, and the node installs them after you run: agentgrid-node update",
            _ => "Masters cannot update this node.",
        }).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Installs the version that waits for its owner.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(TextWriter output)
    {
        var status = await AskAsync().ConfigureAwait(false);
        if (status.State == UpdateState.Asking && OperatingSystem.IsWindows())
        {
            await output.WriteLineAsync($"Windows asks for the rights of an administrator now, to install AgentGrid {status.Version}.").ConfigureAwait(false);
            using var identity = WindowsIdentity.GetCurrent();
            var result = await Elevation.RunAsync($"switch {identity.User!.Value}", output).ConfigureAwait(false);
            if (result != 0)
            {
                return result;
            }

            status = status with { State = UpdateState.Waiting };
        }

        await output.WriteLineAsync(status.State switch
        {
            UpdateState.None => $"The node runs AgentGrid {ProgramVersion.Shorten(ProgramVersion.Current)}, and no master has brought a newer version.",
            UpdateState.Receiving => $"AgentGrid {status.Version} is on its way to this computer.",
            UpdateState.Checking => $"The node checks AgentGrid {status.Version} and installs it then.",
            UpdateState.Waiting or UpdateState.Asking => $"The node changes to AgentGrid {status.Version} when no agent works.",
            UpdateState.Installing => $"The node changes to AgentGrid {status.Version} now.",
            _ => $"AgentGrid {status.Version} is not installed. {status.Problem}",
        }).ConfigureAwait(false);
        return status.State is UpdateState.Failed or UpdateState.Refused ? 1 : 0;
    }

    /// <summary>Installs the version that the node of a user has left, with the rights of an administrator.</summary>
    /// <param name="userSid">The user.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">The rights are missing.</exception>
    [SupportedOSPlatform("windows")]
    internal static async Task<int> SwitchAsync(string userSid, TextWriter output)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            throw new InvalidOperationException("This needs the rights of an administrator. Use agentgrid-node update instead.");
        }

        var stage = ServiceUpdate.FindStage(new SecurityIdentifier(userSid).Value);
        var program = new ProgramFolder(Restart.Location, TimeProvider.System);

        // An installation that was interrupted is finished or taken back first. Only an administrator can do that here.
        _ = await program.BeginAsync().ConfigureAwait(false);
        await program.ConfirmAsync().ConfigureAwait(false);
        var package = await UpdateStage.ReadAsync(UpdateTrust.BuiltIn, Open, CancellationToken.None).ConfigureAwait(false);
        await UpdateStage.InstallAsync(program, package, Open, CancellationToken.None).ConfigureAwait(false);

        // Nobody with these rights is there later to take it back, but the node has tried the version before it asked.
        await program.ConfirmAsync().ConfigureAwait(false);
        await output.WriteLineAsync($"AgentGrid {package.Version} is installed.").ConfigureAwait(false);
        return 0;

        FileStream Open(string name) => new(Path.Combine(stage, name), FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>Checks the signed list of files of a version, as a node does before an update.</summary>
    /// <param name="path">The list.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero when the publisher of AgentGrid signed it.</returns>
    internal static async Task<int> VerifyAsync(string path, TextWriter output)
    {
        var package = UpdatePackage.Read(await File.ReadAllBytesAsync(path).ConfigureAwait(false), UpdateTrust.BuiltIn);
        await output.WriteLineAsync($"AgentGrid {package.Version}, {package.List.Files.Length} files").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Tells the node that its owner agrees.</summary>
    /// <returns>How far the update is.</returns>
    /// <exception cref="IOException">The node does not answer.</exception>
    private static async Task<UpdateStatus> AskAsync()
    {
        using var deadline = new CancellationTokenSource(_patience);
        await using var link = await NodeConnector.ConnectAsync(NodeHost.ReadEndpoint(AgentGridPaths.Node), Guid.NewGuid(), deadline.Token).ConfigureAwait(false);
        var sending = link.Sender.RunAsync(deadline.Token);
        link.Sender.Send(MessageKind.Call, new UpdateOffer(UpdateWish.Approve | UpdateWish.Retry, []), static (buffer, offer) =>
        {
            buffer.WriteVarint(1);
            buffer.WriteCount((int)HostCall.OfferUpdate);
            WireCodec.WriteOffer(buffer, offer);
        });
        while (await link.Reader.ReadAsync(deadline.Token).ConfigureAwait(false))
        {
            if (link.Reader.Kind != MessageKind.Reply)
            {
                continue;
            }

            var status = ReadReply(link.Reader.Payload);
            await deadline.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return status;
        }

        throw new IOException("The node does not answer.");
    }

    /// <summary>Reads the answer of the node.</summary>
    /// <param name="payload">The answer.</param>
    /// <returns>How far the update is.</returns>
    /// <exception cref="InvalidOperationException">The node could not do it.</exception>
    private static UpdateStatus ReadReply(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        _ = reader.ReadVarint();
        var problem = reader.ReadString();
        return problem.Length == 0 ? WireCodec.ReadUpdate(reader.ReadRest()) : throw new InvalidOperationException(problem);
    }
}
