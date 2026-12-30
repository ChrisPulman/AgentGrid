// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Engine.Hosting;

/// <summary>Answers the calls of masters and other hosts.</summary>
/// <param name="limits">The limits in force.</param>
/// <param name="files">The files that belong to prompts.</param>
/// <param name="workspaces">The copies of projects.</param>
/// <param name="projects">The project folders of this host.</param>
/// <param name="setup">Installs and sets up what masters may change.</param>
/// <param name="updates">Updates this host.</param>
/// <param name="handlers">Finds agents and uses task memory after task scope and permission checks.</param>
internal sealed class CallService(
    NodeLimitsPolicy limits,
    FileStore files,
    Workspaces workspaces,
    ProjectService projects,
    HostSetup setup,
    UpdateService updates,
    (Func<CancellationToken, Task> FindAgents, Func<string, Guid, string, string, CancellationToken, Task<string>> Memory) handlers) : IAsyncDisposable
{
    /// <summary>The destructive memory operation and its confirmation text.</summary>
    private const string ClearMemory = "clear";

    /// <summary>The most calls to answer at the same time.</summary>
    private const int MaxOpen = 8;

    /// <summary>The largest answer that fits in a message with room for the rest.</summary>
    private const int MaxAnswer = ProtocolLimits.MaxPayload - ProtocolLimits.MaxGreeting;

    /// <summary>The most answers to keep for callers that lost the connection before they had them.</summary>
    private const int MaxKept = 16;

    /// <summary>Guards the calls.</summary>
    private readonly Lock _gate = new();

    /// <summary>The calls that are being answered and the last ones that were. A caller that asks again gets the same answer, so that nothing is done twice.</summary>
    private readonly Dictionary<CallKey, OpenCall> _calls = [];

    /// <summary>The calls that were answered, the oldest first.</summary>
    private readonly Queue<CallKey> _answered = [];

    /// <summary>Limits the calls that are answered at the same time.</summary>
    private readonly SemaphoreSlim _room = new(MaxOpen, MaxOpen);

    /// <summary>Stops the work when the host stops.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Gets the running attempts owned by this particular node.</summary>
    public required RunScheduler Scheduler { get; init; }

    /// <summary>Gets the node-owned automation registry.</summary>
    public Orchestration.BotService? Bots { get; init; }

    /// <summary>Gets the authoritative conversation queue.</summary>
    public Orchestration.OrchestratorService? Conversations { get; init; }

    /// <summary>Gets the fixed-policy external task launcher.</summary>
    public Action<string, TaskRequest>? ExternalTasks { get; init; }

    /// <summary>Gets the task owner check for provider child operations.</summary>
    public Func<Guid, string, bool> CanControlTask { get; init; } = static (_, _) => true;

    /// <summary>Gets the node's interactive sessions.</summary>
    public required Terminals.TerminalService Terminals { get; init; }

    /// <summary>Gets the node's explicitly approved notebook kernels.</summary>
    public required Notebooks.NotebookService Notebooks { get; init; }

    /// <summary>Gets a value indicating whether no call is at work that must not be cut off.</summary>
    public bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                foreach (var call in _calls.Values)
                {
                    if (call is { IsWork: true, Reply: null })
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        for (var index = 0; index < MaxOpen; index++)
        {
            // Every call gives its place back when it ends.
            await _room.WaitAsync().ConfigureAwait(false);
        }

        await Terminals.DisposeAsync().ConfigureAwait(false);
        Bots?.Dispose();
        await Notebooks.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
        _room.Dispose();
    }

    /// <summary>Answers a call without holding up the messages behind it.</summary>
    /// <param name="access">Who calls.</param>
    /// <param name="linkId">What stays the same when the caller connects again.</param>
    /// <param name="message">The call.</param>
    /// <param name="sender">Sends the reply.</param>
    internal void Handle(PeerAccess access, Guid linkId, WireReader message, FrameSender sender)
    {
        var key = new CallKey(access.Hash, linkId, message.ReadVarint());
        var call = (HostCall)message.ReadNumber();
        OpenCall open;
        lock (_gate)
        {
            if (_calls.TryGetValue(key, out var known))
            {
                known.Sender = sender;
                if (known.Reply is { } reply)
                {
                    Send(sender, key.Number, reply);
                }

                return;
            }

            open = new() { Sender = sender, IsWork = !IsRepeatable(call) };
            _calls.Add(key, open);
        }

        var body = message.ReadRest().ToArray();

        // A command goes on when its caller is gone, because half a commit helps nobody.
        _ = Task.Run(() => AnswerAsync(access, key, call, body, open, _stop.Token), _stop.Token);
    }

    /// <summary>Checks whether a call can simply be done again. Its answer can be large, so it is not kept.</summary>
    /// <param name="call">The call.</param>
    /// <returns>Whether it can.</returns>
    private static bool IsRepeatable(HostCall call) =>
        call is HostCall.FindFile or HostCall.PutFile or HostCall.GetFile or HostCall.OfferUpdate or HostCall.FindAgents;

    /// <summary>Checks whether a call is about what is installed and set up here.</summary>
    /// <param name="call">The call.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsMasterCall(HostCall call) =>
        call is HostCall.SelectTaskDevice or HostCall.StartExternal or HostCall.ContinueThread or HostCall.Bots or HostCall.Terminal or HostCall.Notebook or HostCall.Memory or HostCall.NativeChild
            || IsSetupCall(call);

    /// <summary>Checks Master-only installation and network operations.</summary>
    /// <param name="call">Requested operation.</param>
    /// <returns>Whether this is a setup operation.</returns>
    private static bool IsSetupCall(HostCall call) =>
        call is HostCall.ListOffers or HostCall.InstallAgent or HostCall.UpdateAgent or HostCall.FindAgents or HostCall.Tailnet;

    /// <summary>Sends a reply.</summary>
    /// <param name="sender">The connection of the caller.</param>
    /// <param name="number">The number of the call.</param>
    /// <param name="reply">The reply.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void Send(FrameSender sender, uint number, CallReply reply) =>
        sender.Send(MessageKind.Reply, (number, reply), static (buffer, state) =>
        {
            buffer.WriteVarint(state.number);
            buffer.WriteString(state.reply.Problem);
            buffer.WriteRaw(state.reply.Answer);
        });

    /// <summary>Writes a value as JSON.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="type">How to serialize it.</param>
    /// <returns>The JSON text.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static byte[] Write<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToUtf8Bytes(value, type);

    /// <summary>Reads a value from JSON.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="body">The JSON text.</param>
    /// <param name="type">How to read it.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidDataException">There is no value.</exception>
    private static T Read<T>(byte[] body, JsonTypeInfo<T> type)
        where T : class => JsonSerializer.Deserialize(body, type) ?? throw new InvalidDataException("The call is empty.");

    /// <summary>Reads and validates a bounded task memory request.</summary>
    /// <param name="body">The request.</param>
    /// <returns>The validated task scope, operation and text.</returns>
    /// <exception cref="InvalidDataException">The request is invalid.</exception>
    private static (Guid Id, string Operation, string Text) ReadMemory(byte[] body)
    {
        const int maximumText = 16_384;
        var reader = new WireReader(body);
        var id = reader.ReadGuid();
        var operation = reader.ReadString();
        var text = reader.ReadString();
        if (reader.HasMore || id == Guid.Empty || text.Length > maximumText || !IsMemoryTextValid(operation, text))
        {
            throw new InvalidDataException("Supply a task, a valid memory operation and bounded text; clear requires explicit confirmation.");
        }

        return (id, operation, text);
    }

    /// <summary>Checks text and confirmation for a supported memory operation.</summary>
    /// <param name="operation">The memory operation.</param>
    /// <param name="text">The bounded request text.</param>
    /// <returns>Whether the operation and text agree.</returns>
    private static bool IsMemoryTextValid(string operation, string text) => operation switch
    {
        "recall" or "remember" => !string.IsNullOrWhiteSpace(text),
        "status" => text.Length == 0,
        AgentGrid.Core.Client.HostCalls.EnableLocalMemory => text == AgentGrid.Core.Client.HostCalls.EnableLocalMemory,
        AgentGrid.Core.Client.HostCalls.EnableCloudMemory => text == AgentGrid.Core.Client.HostCalls.EnableCloudMemory,
        ClearMemory => text == ClearMemory,
        _ => false,
    };

    /// <summary>Reads a position in a file.</summary>
    /// <param name="body">The question.</param>
    /// <returns>The file and the position.</returns>
    private static (string Hash, long Offset) ReadRange(byte[] body)
    {
        var reader = new WireReader(body);
        return (reader.ReadString(), reader.ReadInt64());
    }

    /// <summary>Reads a part of a file.</summary>
    /// <param name="body">The question.</param>
    /// <returns>The transfer, the file, the position, the full size and the content.</returns>
    private static (Guid Transfer, string Hash, long Offset, long Total, ReadOnlyMemory<byte> Content) ReadPart(byte[] body)
    {
        var reader = new WireReader(body);
        var (transfer, hash, offset, total) = (reader.ReadGuid(), reader.ReadString(), reader.ReadInt64(), reader.ReadInt64());
        return (transfer, hash, offset, total, body.AsMemory(body.Length - reader.ReadRest().Length));
    }

    /// <summary>Remembers the last replies.</summary>
    /// <param name="key">The caller and the number of the call.</param>
    /// <param name="open">The call.</param>
    /// <param name="reply">The reply, or <see langword="null"/> when the call can be done again.</param>
    private void Keep(in CallKey key, OpenCall open, CallReply? reply)
    {
        if (reply is null)
        {
            _ = _calls.Remove(key);
            return;
        }

        open.Reply = reply;
        _answered.Enqueue(key);
        if (_answered.Count > MaxKept)
        {
            _ = _calls.Remove(_answered.Dequeue());
        }
    }

    /// <summary>Answers a call.</summary>
    /// <param name="access">Who calls.</param>
    /// <param name="key">The caller and the number of the call.</param>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="open">Who waits for the reply.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the reply is on its way.</returns>
    private async Task AnswerAsync(PeerAccess access, CallKey key, HostCall call, byte[] body, OpenCall open, CancellationToken cancellationToken)
    {
        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);
        CallReply reply;
        try
        {
            var answer = await AnswerAsync(access, call, body, cancellationToken).ConfigureAwait(false);
            reply = answer.Length <= MaxAnswer ? new(string.Empty, answer) : new("The answer is too large to send.", []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The caller waits until it gets a reply, whatever went wrong here.
            reply = new(exception.Message.Length > 0 ? exception.Message : "The host could not do this.", []);
        }
        finally
        {
            _ = _room.Release();
        }

        lock (_gate)
        {
            Keep(key, open, IsRepeatable(call) ? null : reply);
            Send(open.Sender, key.Number, reply);
        }
    }

    /// <summary>Finds the answer to a call.</summary>
    /// <param name="access">Who calls.</param>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="InvalidDataException">This host does not know the call, or the caller may not use it.</exception>
    private async Task<byte[]> AnswerAsync(PeerAccess access, HostCall call, byte[] body, CancellationToken cancellationToken)
    {
        var role = access.Role;
        if (role == PeerRole.Master && IsMasterCall(call))
        {
            return await AnswerMasterAsync(access, call, body, cancellationToken).ConfigureAwait(false);
        }

        switch (call)
        {
            case HostCall.Project when role == PeerRole.Master:
                {
                    var command = Read(body, ControlJsonContext.Default.ProjectCommand);
                    command = CheckProject(access.Hash, command);
                    var answer = await projects.RunAsync(command, limits.Current.Value.MaxPermission, cancellationToken).ConfigureAwait(false);
                    return Write(answer, ControlJsonContext.Default.ProjectAnswer);
                }

            case HostCall.FindFile or HostCall.PutFile or HostCall.GetFile:
                {
                    return await AnswerFileAsync(call, body, cancellationToken).ConfigureAwait(false);
                }

            case HostCall.OfferUpdate when role is PeerRole.Master or PeerRole.Updater:
                {
                    using var answer = new FrameBuffer();
                    WireCodec.WriteUpdate(answer, await updates.OfferAsync(WireCodec.ReadOffer(body), access.IsOwn, cancellationToken).ConfigureAwait(false));
                    return answer.WrittenSpan.ToArray();
                }

            case HostCall.ListCommits or HostCall.ImportCommit or HostCall.ExportRun when role != PeerRole.Updater:
                {
                    var message = Read(body, ControlJsonContext.Default.WorkspaceMessage);
                    var answer = call switch
                    {
                        HostCall.ListCommits => workspaces.ListAsync(message, cancellationToken),
                        HostCall.ImportCommit => workspaces.ImportAsync(message, cancellationToken),
                        _ => workspaces.ExportAsync(message, cancellationToken),
                    };
                    return Write(await answer.ConfigureAwait(false), ControlJsonContext.Default.WorkspaceMessage);
                }

            default:
                {
                    throw new InvalidDataException(HostCalls.UnknownCall);
                }
        }
    }

    /// <summary>Answers notebook operations for the authenticated paired Master.</summary>
    /// <param name="master">The credential hash.</param>
    /// <param name="body">The bounded notebook request.</param>
    /// <param name="token">Stops waiting for the session lock.</param>
    /// <returns>The accepted execution or retained result.</returns>
    private async Task<byte[]> AnswerNotebookAsync(string master, byte[] body, CancellationToken token)
    {
        var request = Read(body, ControlJsonContext.Default.NotebookRequest);
        RequireWorkspace(master, request.Folder);
        var result = await Notebooks.ExecuteAsync(master, request, token).ConfigureAwait(false);
        return Write(result, ControlJsonContext.Default.NotebookReply);
    }

    /// <summary>Answers a call about what is installed and set up here.</summary>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private async Task<byte[]> AnswerSetupAsync(HostCall call, byte[] body, CancellationToken cancellationToken)
    {
        if (call == HostCall.FindAgents)
        {
            await handlers.FindAgents(cancellationToken).ConfigureAwait(false);
            return [];
        }

        var updater = setup.Updater;
        return call switch
        {
            HostCall.ListOffers => Write(updater.Installer.ListForMasters(), ControlJsonContext.Default.AgentOfferArray),
            HostCall.InstallAgent => Encoding.UTF8.GetBytes(await updater.Installer.InstallForMasterAsync((AgentKind)new WireReader(body).ReadVarint(), cancellationToken).ConfigureAwait(false)),
            HostCall.UpdateAgent => Encoding.UTF8.GetBytes(await updater.UpdateForMasterAsync(new WireReader(body).ReadString(), cancellationToken).ConfigureAwait(false)),
            _ => Write(await setup.Tailnet.AnswerAsync((TailnetWish)new WireReader(body).ReadVarint(), cancellationToken).ConfigureAwait(false), ControlJsonContext.Default.TailnetReport),
        };
    }

    /// <summary>Handles services bound to a paired Master's identity.</summary>
    /// <param name="access">Authenticated caller.</param>
    /// <param name="call">Service command.</param>
    /// <param name="body">Request bytes.</param>
    /// <param name="cancellationToken">Stops processing.</param>
    /// <returns>The service reply.</returns>
    private async Task<byte[]> AnswerMasterAsync(PeerAccess access, HostCall call, byte[] body, CancellationToken cancellationToken)
    {
        if (call == HostCall.Bots && Bots is { } bots)
        {
            var command = Read(body, ControlJsonContext.Default.BotCommand);
            var answer = await bots.ExecuteAsync(access.Hash, command, cancellationToken).ConfigureAwait(false);
            return Write(answer, ControlJsonContext.Default.BotReply);
        }

        switch (call)
        {
            case HostCall.Notebook:
                {
                    return await AnswerNotebookAsync(access.Hash, body, cancellationToken).ConfigureAwait(false);
                }

            case HostCall.Terminal:
                {
                    var request = Read(body, ControlJsonContext.Default.TerminalRequest);
                    RequireWorkspace(access.Hash, request.Folder);
                    var result = await Terminals.ExecuteAsync(access.Hash, request, cancellationToken).ConfigureAwait(false);
                    return Write(result, ControlJsonContext.Default.TerminalReply);
                }

            case HostCall.SelectTaskDevice:
                return SelectTaskDevice(access.Hash, body);

            case HostCall.ContinueThread:
                return ContinueThread(access.Hash, body);

            case HostCall.StartExternal:
                return StartExternal(access.Hash, body);

            case HostCall.Memory:
                {
                    return await AnswerMemoryAsync(access.Hash, body, cancellationToken).ConfigureAwait(false);
                }

            case HostCall.NativeChild:
                {
                    return await AnswerChildAsync(access.Hash, body, cancellationToken).ConfigureAwait(false);
                }

            default:
                return await AnswerSetupAsync(call, body, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads a device selection from the authenticated Master only.</summary>
    /// <param name="master">Authenticated owner.</param>
    /// <param name="body">Task and device identities.</param>
    /// <returns>A single acceptance flag.</returns>
    private byte[] SelectTaskDevice(string master, byte[] body)
    {
        var reader = new WireReader(body);
        var task = reader.ReadGuid();
        var device = new TaskDevice(reader.ReadGuid(), reader.ReadString());
        return !reader.HasMore && Conversations?.SelectTaskDevice(master, task, device) == true ? [1] : [0];
    }

    /// <summary>Requires current project authorization before the fixed policy is applied.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="body">Encoded task.</param>
    /// <returns>An empty acknowledgement.</returns>
    /// <exception cref="InvalidOperationException">The launcher or project is absent.</exception>
    private byte[] StartExternal(string master, byte[] body)
    {
        var request = Read(body, ControlJsonContext.Default.TaskRequest);
        if (ExternalTasks is not { } launch || request.Project is not { } project)
        {
            throw new InvalidOperationException("External task access is unavailable.");
        }

        foreach (var folder in project.Folders)
        {
            RequireWorkspace(master, folder.Path);
        }

        launch(master, request);
        return [];
    }

    /// <summary>Checks the retained workspace before appending an authenticated turn.</summary>
    /// <param name="master">Caller identity.</param>
    /// <param name="body">Encoded parent, order, queue mode and prompt.</param>
    /// <returns>The successor identity or an empty identifier while queued.</returns>
    /// <exception cref="InvalidDataException">The request is invalid.</exception>
    private byte[] ContinueThread(string master, byte[] body)
    {
        const int maximumPrompt = 1_000_000;
        var reader = new WireReader(body);
        var parent = reader.ReadGuid();
        var order = reader.ReadGuid();
        var queue = reader.ReadBoolean();
        var prompt = reader.ReadString();
        if (reader.HasMore || parent == Guid.Empty || order == Guid.Empty || parent == order
            || prompt.Length > maximumPrompt || string.IsNullOrWhiteSpace(prompt) || Conversations is not { } service)
        {
            throw new InvalidDataException("Invalid conversation request.");
        }

        return service.ContinueThread(master, new(parent, prompt) { Id = order }, queue, RequireWorkspace).ToByteArray();
    }

    /// <summary>Checks both sides of cross-worktree commands and resolves the default once.</summary>
    /// <param name="master">Authenticated caller.</param>
    /// <param name="command">Proposed project operation.</param>
    /// <returns>The checked command.</returns>
    private ProjectCommand CheckProject(string master, ProjectCommand command)
    {
        var folder = command.Folder.Length == 0 ? projects.DefaultFolder : command.Folder;
        RequireWorkspace(master, folder);
        if (command.Action == ProjectAction.ReadReference)
        {
            RequireWorkspace(master, Path.Combine(folder, command.Name));
        }

        if (Path.IsPathFullyQualified(command.Target))
        {
            RequireWorkspace(master, command.Target);
        }

        return command with { Folder = folder };
    }

    /// <summary>Checks the private owner of a bot checkout.</summary>
    /// <param name="master">Paired credential.</param>
    /// <param name="folder">Requested workspace.</param>
    private void RequireWorkspace(string master, string folder)
    {
        if (Bots is { } bots)
        {
            Orchestration.BotPaths.Require(bots.Registry, master, folder);
        }
    }

    /// <summary>Only a Master may address a registered child of an active physical attempt.</summary>
    /// <param name="master">Authenticated caller.</param>
    /// <param name="body">The task, run, route and operation.</param>
    /// <param name="token">Stops the call.</param>
    /// <returns>An empty success or a user-facing explanation.</returns>
    private async Task<byte[]> AnswerChildAsync(string master, byte[] body, CancellationToken token)
    {
        var reader = new WireReader(body);
        var task = reader.ReadGuid();
        var run = Scheduler.Find(reader.ReadGuid());
        var route = reader.ReadGuid();
        var stop = reader.ReadBoolean();
        var text = reader.ReadString();
        return !CanControlTask(task, master) || run?.Controls is not { } controls || run.Request.TaskId != task || run.Log.Phase.IsFinished || run.IsStopped || run.PauseRequested
            ? "The provider attempt has ended or is paused."u8.ToArray()
            : Encoding.UTF8.GetBytes(await controls.SendAsync(route, stop, text, token).ConfigureAwait(false));
    }

    /// <summary>Answers a validated task memory request.</summary>
    /// <param name="master">The authenticated master credential hash.</param>
    /// <param name="body">The memory request.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The encoded memory answer.</returns>
    private async Task<byte[]> AnswerMemoryAsync(string master, byte[] body, CancellationToken cancellationToken)
    {
        var request = ReadMemory(body);
        var answer = await handlers.Memory(master, request.Id, request.Operation, request.Text, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetBytes(answer);
    }

    /// <summary>Answers a call about a file.</summary>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private async Task<byte[]> AnswerFileAsync(HostCall call, byte[] body, CancellationToken cancellationToken)
    {
        if (call == HostCall.FindFile)
        {
            return files.Touch(new WireReader(body).ReadString()) ? [1] : [];
        }

        if (call == HostCall.GetFile)
        {
            var (hash, offset) = ReadRange(body);
            return await files.GetAsync(hash, offset, cancellationToken).ConfigureAwait(false);
        }

        var part = ReadPart(body);
        await files.PutAsync(part.Transfer, part.Hash, part.Offset, part.Total, part.Content, cancellationToken).ConfigureAwait(false);
        return [];
    }
}
