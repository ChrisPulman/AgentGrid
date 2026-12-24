// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Hosting;

/// <summary>Answers the calls of masters and other hosts.</summary>
/// <param name="limits">The limits in force.</param>
/// <param name="files">The files that belong to prompts.</param>
/// <param name="workspaces">The copies of projects.</param>
/// <param name="projects">The project folders of this host.</param>
internal sealed class CallService(
    NodeLimitsPolicy limits,
    FileStore files,
    Workspaces workspaces,
    ProjectService projects) : IAsyncDisposable
{
    /// <summary>The most calls to answer at the same time.</summary>
    private const int MaxOpen = 8;

    /// <summary>Limits the calls that are answered at the same time.</summary>
    private readonly SemaphoreSlim _room = new(MaxOpen, MaxOpen);

    /// <summary>Stops the work when the host stops.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        for (var index = 0; index < MaxOpen; index++)
        {
            // Every call gives its place back when it ends.
            await _room.WaitAsync().ConfigureAwait(false);
        }

        _stop.Dispose();
        _room.Dispose();
    }

    /// <summary>Answers a call without holding up the messages behind it.</summary>
    /// <param name="role">Who calls.</param>
    /// <param name="message">The call.</param>
    /// <param name="sender">Sends the reply.</param>
    internal void Handle(PeerRole role, WireReader message, FrameSender sender)
    {
        var id = message.ReadVarint();
        var call = (HostCall)message.ReadNumber();
        var body = message.ReadRest().ToArray();

        // A command goes on when its caller is gone, because half a commit helps nobody.
        _ = Task.Run(() => AnswerAsync(role, id, call, body, sender, _stop.Token), _stop.Token);
    }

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

    /// <summary>Answers a call.</summary>
    /// <param name="role">Who calls.</param>
    /// <param name="id">The number of the call.</param>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="sender">Sends the reply.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the reply is on its way.</returns>
    private async Task AnswerAsync(PeerRole role, uint id, HostCall call, byte[] body, FrameSender sender, CancellationToken cancellationToken)
    {
        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);
        var problem = string.Empty;
        byte[] answer = [];
        try
        {
            answer = await AnswerAsync(role, call, body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
            or ArgumentException or JsonException)
        {
            problem = exception.Message.Length > 0 ? exception.Message : "The host could not do this.";
        }
        finally
        {
            _ = _room.Release();
        }

        sender.Send(MessageKind.Reply, (id, problem, answer), static (buffer, reply) =>
        {
            buffer.WriteVarint(reply.id);
            buffer.WriteString(reply.problem);
            buffer.WriteRaw(reply.answer);
        });
    }

    /// <summary>Finds the answer to a call.</summary>
    /// <param name="role">Who calls.</param>
    /// <param name="call">What is asked for.</param>
    /// <param name="body">The question.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    /// <exception cref="InvalidDataException">This host does not know the call, or the caller may not use it.</exception>
    private async Task<byte[]> AnswerAsync(PeerRole role, HostCall call, byte[] body, CancellationToken cancellationToken)
    {
        switch (call)
        {
            case HostCall.Project when role == PeerRole.Master:
                {
                    var command = Read(body, ControlJsonContext.Default.ProjectCommand);
                    var answer = await projects.RunAsync(command, limits.Current.Value.MaxPermission, cancellationToken).ConfigureAwait(false);
                    return Write(answer, ControlJsonContext.Default.ProjectAnswer);
                }

            case HostCall.FindFile or HostCall.PutFile or HostCall.GetFile:
                {
                    return await AnswerFileAsync(call, body, cancellationToken).ConfigureAwait(false);
                }

            case HostCall.ListCommits or HostCall.ImportCommit or HostCall.ExportRun:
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
                    throw new InvalidDataException("This host does not answer such a call.");
                }
        }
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
