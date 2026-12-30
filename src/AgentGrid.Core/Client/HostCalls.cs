// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Asks a host for things that have one answer.</summary>
internal static class HostCalls
{
    /// <summary>Explicit Master-only opt-in with no cloud recall.</summary>
    internal const string EnableLocalMemory = "enable-local";

    /// <summary>Separate owner approval for recall by hosted jobs.</summary>
    internal const string EnableCloudMemory = "enable-cloud";

    /// <summary>Reported only to the verified owner of a task started without memory.</summary>
    internal const string MemoryDisabled = "Shared memory was not enabled for this task.";

    /// <summary>Older nodes intentionally combine ownership and availability failures.</summary>
    internal const string MemoryUnavailable = "Shared memory is disabled or unavailable here. Select the task's current orchestrator.";

    /// <summary>The largest part of a file that travels at once.</summary>
    internal const int PartSize = 1024 * 1024;

    /// <summary>What a host says to a call that its version does not have yet.</summary>
    internal const string UnknownCall = "This host does not answer such a call.";

    /// <summary>Asks the leading host to route future turns to a confirmed emulator.</summary>
    /// <param name="link">The task's authenticated link.</param>
    /// <param name="task">The current run.</param>
    /// <param name="device">The host and virtual device, without credentials.</param>
    /// <param name="token">Stops waiting for the receipt.</param>
    /// <returns>Whether the owner and selection were accepted.</returns>
    internal static async Task<bool> SelectTaskDeviceAsync(NodeLink link, Guid task, TaskDevice device, CancellationToken token)
    {
        var reply = await link.CallAsync(
            HostCall.SelectTaskDevice,
            (task, device),
            static (buffer, state) =>
            {
                buffer.WriteGuid(state.task);
                buffer.WriteGuid(state.device.HostId);
                buffer.WriteString(state.device.TargetId);
            },
            token).ConfigureAwait(false);
        return reply is [1];
    }

    /// <summary>Runs, polls or closes one host-authorized notebook session.</summary>
    /// <param name="link">The authenticated host link.</param>
    /// <param name="request">The approved execution or session operation.</param>
    /// <param name="token">Stops waiting without implicitly rerunning a cell.</param>
    /// <returns>The current execution state.</returns>
    internal static async Task<NotebookReply> NotebookAsync(NodeLink link, NotebookRequest request, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(request, ControlJsonContext.Default.NotebookRequest);
        var reply = await link.CallAsync(HostCall.Notebook, body, static (buffer, bytes) => buffer.WriteRaw(bytes), token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.NotebookReply) ?? new() { Error = "Missing notebook response." };
    }

    /// <summary>Controls one host-authorized terminal.</summary>
    /// <param name="link">The authenticated host link.</param>
    /// <param name="request">The session operation.</param>
    /// <param name="token">Stops waiting for a response.</param>
    /// <returns>The remote state.</returns>
    internal static async Task<TerminalReply> TerminalAsync(NodeLink link, TerminalRequest request, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(request, ControlJsonContext.Default.TerminalRequest);
        var reply = await link.CallAsync(HostCall.Terminal, body, static (buffer, bytes) => buffer.WriteRaw(bytes), token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.TerminalReply) ?? new() { Error = "Missing terminal response." };
    }

    /// <summary>Uses the memory of an existing task on an authenticated host.</summary>
    /// <param name="link">The host.</param>
    /// <param name="taskId">The task scope.</param>
    /// <param name="operation">Status, recall, remember or clear.</param>
    /// <param name="text">The query, memory or explicit clear confirmation.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The host's answer.</returns>
    internal static async Task<string> MemoryAsync(NodeLink link, Guid taskId, string operation, string text, CancellationToken cancellationToken)
    {
        var reply = await link.CallAsync(
            HostCall.Memory,
            (taskId, operation, text),
            static (buffer, value) =>
            {
                buffer.WriteGuid(value.taskId);
                buffer.WriteString(value.operation);
                buffer.WriteString(value.text);
            },
            cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(reply);
    }

    /// <summary>Routes an operation to one live native turn without targeting the parent.</summary>
    /// <param name="link">The original host.</param>
    /// <param name="task">The owning task.</param>
    /// <param name="child">The last advertised route.</param>
    /// <param name="stop">Whether to interrupt the turn.</param>
    /// <param name="text">The explicit follow-up.</param>
    /// <param name="token">The request deadline.</param>
    /// <returns>The provider's result.</returns>
    internal static async Task<string> ControlChildAsync(NodeLink link, Guid task, NativeChildEvent child, bool stop, string text, CancellationToken token)
    {
        var reply = await link.CallAsync(
            HostCall.NativeChild,
            (task, child, stop, text),
            static (buffer, value) =>
            {
                buffer.WriteGuid(value.task);
                buffer.WriteGuid(value.child.RunId);
                buffer.WriteGuid(value.child.ControlId);
                buffer.WriteBoolean(value.stop);
                buffer.WriteString(value.text);
            },
            token).ConfigureAwait(false);
        return Encoding.UTF8.GetString(reply);
    }

    /// <summary>Runs a paired bot operation on a specific host.</summary>
    /// <param name="link">Authenticated connection.</param>
    /// <param name="command">Requested bot action.</param>
    /// <param name="token">Stops waiting.</param>
    /// <returns>The caller's visible bots.</returns>
    /// <exception cref="IOException">The reply was missing.</exception>
    internal static async Task<BotReply> BotsAsync(NodeLink link, BotCommand command, CancellationToken token)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(command, ControlJsonContext.Default.BotCommand);
        var reply = await link.CallAsync(HostCall.Bots, body, static (buffer, bytes) => buffer.WriteRaw(bytes), token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.BotReply) ?? throw new IOException("The bot reply was empty.");
    }

    /// <summary>Works with a project folder.</summary>
    /// <param name="link">The host.</param>
    /// <param name="command">What to do.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The answer.</returns>
    internal static async Task<ProjectAnswer> RunProjectAsync(NodeLink link, ProjectCommand command, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(command, ControlJsonContext.Default.ProjectCommand);
        var reply = await link.CallAsync(HostCall.Project, body, static (buffer, bytes) => buffer.WriteRaw(bytes), cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.ProjectAnswer) ?? new();
    }

    /// <summary>Asks which known agents a host does not have.</summary>
    /// <param name="link">The host.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The agents.</returns>
    internal static async Task<AgentOffer[]> ListOffersAsync(NodeLink link, CancellationToken cancellationToken)
    {
        var reply = await link.CallAsync(HostCall.ListOffers, 0, static (_, _) => { }, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.AgentOfferArray) ?? [];
    }

    /// <summary>Installs an agent on a host. That can take minutes.</summary>
    /// <param name="link">The host.</param>
    /// <param name="kind">The agent product.</param>
    /// <param name="cancellationToken">Stops the wait, but not the installation.</param>
    /// <returns>What is left to do, in words.</returns>
    internal static async Task<string> InstallAsync(NodeLink link, AgentKind kind, CancellationToken cancellationToken)
    {
        var reply = await link.CallAsync(HostCall.InstallAgent, kind, static (buffer, value) => buffer.WriteVarint((uint)value), cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(reply);
    }

    /// <summary>Installs the newest version of an agent that a host has. That can take minutes.</summary>
    /// <param name="link">The host.</param>
    /// <param name="installationId">The agent.</param>
    /// <param name="cancellationToken">Stops the wait, but not the update.</param>
    /// <returns>How it went, in words.</returns>
    internal static async Task<string> UpdateAgentAsync(NodeLink link, string installationId, CancellationToken cancellationToken)
    {
        var reply = await link.CallAsync(HostCall.UpdateAgent, installationId, static (buffer, id) => buffer.WriteString(id), cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(reply);
    }

    /// <summary>Asks how far the private network of a host is, or lets the host set it up.</summary>
    /// <param name="link">The host.</param>
    /// <param name="wish">What to do.</param>
    /// <param name="cancellationToken">Stops the wait, but not an installation.</param>
    /// <returns>How far it is then.</returns>
    internal static async Task<TailnetReport> AskTailnetAsync(NodeLink link, TailnetWish wish, CancellationToken cancellationToken)
    {
        var reply = await link.CallAsync(HostCall.Tailnet, wish, static (buffer, value) => buffer.WriteVarint((uint)value), cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.TailnetReport) ?? new(TailnetState.Stopped, string.Empty, string.Empty, default);
    }

    /// <summary>Lets a host look for agents again and ask each for its models.</summary>
    /// <param name="link">The host.</param>
    /// <param name="cancellationToken">Stops the wait, but not the search.</param>
    /// <returns>A task that ends when the host has published what it found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task FindAgentsAsync(NodeLink link, CancellationToken cancellationToken) => link.CallAsync(HostCall.FindAgents, 0, static (_, _) => { }, cancellationToken);

    /// <summary>Offers a version to a host.</summary>
    /// <param name="link">The host.</param>
    /// <param name="offer">The offer.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What the host needs or does.</returns>
    internal static async Task<UpdateStatus> OfferUpdateAsync(NodeLink link, UpdateOffer offer, CancellationToken cancellationToken) =>
        WireCodec.ReadUpdate(await link.CallAsync(HostCall.OfferUpdate, offer, WireCodec.WriteOffer, cancellationToken).ConfigureAwait(false));

    /// <summary>Moves a state of a project.</summary>
    /// <param name="link">The host.</param>
    /// <param name="call">What to do.</param>
    /// <param name="message">The state.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The answer.</returns>
    internal static async Task<WorkspaceMessage> MoveAsync(NodeLink link, HostCall call, WorkspaceMessage message, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, ControlJsonContext.Default.WorkspaceMessage);
        var reply = await link.CallAsync(call, body, static (buffer, bytes) => buffer.WriteRaw(bytes), cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize(reply, ControlJsonContext.Default.WorkspaceMessage) ?? message;
    }

    /// <summary>Sends a file unless the host has it already.</summary>
    /// <param name="link">The host.</param>
    /// <param name="hash">The hash of the content.</param>
    /// <param name="content">The content.</param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <param name="progress">Receives how many bytes are sent.</param>
    /// <returns>A task that ends when the host has the file.</returns>
    internal static async Task UploadAsync(NodeLink link, string hash, Stream content, CancellationToken cancellationToken, Action<long>? progress = null)
    {
        var found = await link.CallAsync(HostCall.FindFile, hash, static (buffer, value) => buffer.WriteString(value), cancellationToken).ConfigureAwait(false);
        if (found.Length > 0)
        {
            return;
        }

        var part = ArrayPool<byte>.Shared.Rent(PartSize);
        try
        {
            var transfer = Guid.NewGuid();
            var offset = 0L;
            do
            {
                var size = await content.ReadAtLeastAsync(part.AsMemory(0, PartSize), PartSize, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
                _ = await link.CallAsync(HostCall.PutFile, (transfer, hash, offset, content.Length, part.AsMemory(0, size)), WritePart, cancellationToken).ConfigureAwait(false);
                offset += size;
                progress?.Invoke(offset);
                if (size == 0)
                {
                    return;
                }
            }
            while (offset < content.Length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(part);
        }
    }

    /// <summary>Fetches a file.</summary>
    /// <param name="link">The host.</param>
    /// <param name="hash">The hash of the content.</param>
    /// <param name="target">Receives the content.</param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <returns>A task that ends when the file is complete.</returns>
    internal static async Task DownloadAsync(NodeLink link, string hash, Stream target, CancellationToken cancellationToken)
    {
        var offset = 0L;
        while (true)
        {
            var part = await link.CallAsync(HostCall.GetFile, (hash, offset), WriteRange, cancellationToken).ConfigureAwait(false);
            await target.WriteAsync(part, cancellationToken).ConfigureAwait(false);
            offset += part.Length;
            if (part.Length < PartSize)
            {
                return;
            }
        }
    }

    /// <summary>Writes a part of a file.</summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="part">The transfer, the file, the position, the full size and the content.</param>
    private static void WritePart(FrameBuffer buffer, (Guid Transfer, string Hash, long Offset, long Total, Memory<byte> Content) part)
    {
        buffer.WriteGuid(part.Transfer);
        buffer.WriteString(part.Hash);
        buffer.WriteInt64(part.Offset);
        buffer.WriteInt64(part.Total);
        buffer.WriteRaw(part.Content.Span);
    }

    /// <summary>Writes a position in a file.</summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="range">The file and the position.</param>
    private static void WriteRange(FrameBuffer buffer, (string Hash, long Offset) range)
    {
        buffer.WriteString(range.Hash);
        buffer.WriteInt64(range.Offset);
    }
}
