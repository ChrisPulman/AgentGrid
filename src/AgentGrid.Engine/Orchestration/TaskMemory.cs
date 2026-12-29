// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Memory;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Serialises access to one conversation on its owning node, including ownership changes.</summary>
internal sealed class TaskMemory : IAsyncDisposable
{
    /// <summary>Store a fact.</summary>
    private const string Remember = "remember";

    /// <summary>Remove the current records.</summary>
    private const string Clear = "clear";

    /// <summary>Number of bytes in a persisted identifier.</summary>
    private const int GuidSize = 16;

    /// <summary>Size of the successor and task identifiers.</summary>
    private const int HeaderSize = GuidSize + GuidSize;

    /// <summary>Excludes in-flight calls from shutdown and handover.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Private data folder for this generation.</summary>
    private readonly string _directory;

    /// <summary>Permanent release marker outside the resettable store.</summary>
    private readonly string _fence;

    /// <summary>Clock for health reporting.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Lazy process used by all attached runs.</summary>
    private MemoryCore? _core;

    /// <summary>Latest health marker when persistence failed.</summary>
    private string? _unsaved;

    /// <summary>Set when the hosting node shuts down.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="TaskMemory"/> class.</summary>
    /// <param name="folder">Private node storage.</param>
    /// <param name="binding">Conversation, owner, generation and project.</param>
    /// <param name="clock">The node clock.</param>
    /// <exception cref="InvalidDataException">The identity is invalid.</exception>
    internal TaskMemory(string folder, MemoryBinding binding, TimeProvider clock)
    {
        _clock = clock;
        Binding = binding;
        if (binding.Id == Guid.Empty || binding.Owner == Guid.Empty || binding.Generation < 0)
        {
            throw new InvalidDataException("Invalid shared memory binding.");
        }

        var root = Path.Combine(folder, "memory", binding.Id.ToString("N"), binding.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _directory = Path.Combine(root, "store");
        _fence = Path.Combine(root, "released");
    }

    /// <summary>Gets the immutable authority for this generation.</summary>
    internal MemoryBinding Binding { get; }

    /// <summary>Gets the only host allowed to replay a sealed transfer.</summary>
    internal Guid? PendingSuccessor => ReadIdentity(0);

    /// <summary>Gets the task that requested this handover.</summary>
    internal Guid? PendingTask => ReadIdentity(GuidSize);

    /// <summary>Gets the generation-local marker, separate from the store and its transferable data.</summary>
    private string Marker => Path.ChangeExtension(_fence, "health");

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Dispose();
        }
    }

    /// <summary>Grants the authenticated physical run exactly two operations for its lifetime.</summary>
    /// <param name="request">The physical provider run.</param>
    /// <param name="stopping">Revocation signal.</param>
    /// <returns>A restricted callback for the run.</returns>
    internal Func<string, string, CancellationToken, Task<string>> Bind(RunRequest request, CancellationToken stopping) =>
        async (operation, text, token) =>
        {
            if (!request.SharedMemory || request.MemoryBinding != Binding || operation is not (Remember or "recall")
                || (operation == Remember && request.Permission == PermissionLevel.ReadOnly))
            {
                throw new IOException("This run cannot perform that memory operation.");
            }

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stopping, token);
            return await ExecuteAsync(operation, text, $"Task {request.TaskId:N}, run {request.RunId:N}, {request.InstallationId}", lifetime.Token).ConfigureAwait(false);
        };

    /// <summary>Handles a trusted Master request or an operation already authorised by the run binding.</summary>
    /// <param name="operation">The permitted action.</param>
    /// <param name="text">Input for the action.</param>
    /// <param name="source">Caller provenance.</param>
    /// <param name="token">Stops the call.</param>
    /// <returns>The bounded server response.</returns>
    /// <exception cref="IOException">The executable is missing or the operation is not permitted.</exception>
    internal async Task<string> ExecuteAsync(string operation, string text, string source, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            RequireOwner();
            if (operation == Clear && (source != "Master" || text != Clear))
            {
                throw new IOException("Confirm clearing this conversation's memory.");
            }

            _core ??= new(await MemoryInstaller.EnsureAsync(token).ConfigureAwait(false), _directory) { OnSuccess = RecordSuccess };
            var result = await _core.ExecuteAsync(operation, text, source, canWrite: true, token).ConfigureAwait(false);
            return operation == "status"
                ? $"{result} Last successful operation: {ReadSuccess()}. "
                    + "Master via authenticated link. Claude Code, Codex and compatible ACP use MCP plus mediation. Pi and other ACP use mediation. "
                    + "Codex Cloud and Copilot cloud require export consent. Refresh to retry setup on this orchestrator."
                : result;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Stops the process while the task is idle. A later Master request reopens the same store.</summary>
    /// <returns>Completion of the shutdown.</returns>
    internal async Task IdleAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Flushes and permanently fences this generation before the successor can receive its data.</summary>
    /// <param name="successor">The selected target node.</param>
    /// <param name="taskId">The task transferring this store.</param>
    /// <param name="token">Stops the wait for pending calls.</param>
    /// <returns>The sealed snapshot.</returns>
    internal async Task<byte[]> ReleaseAsync(Guid successor, Guid taskId, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (PendingTask == taskId)
            {
                return ReadRelease(successor);
            }

            RequireOwner();
            await CloseAsync().ConfigureAwait(false);
            _ = Directory.CreateDirectory(_directory);
            var snapshot = MemoryTransfer.Capture(_directory);
            PrivateFile.Write(_fence, [.. successor.ToByteArray(), .. taskId.ToByteArray(), .. snapshot]);
            return snapshot;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Replays a durable sealed snapshot after a crash before checkpoint delivery.</summary>
    /// <param name="successor">The expected target.</param>
    /// <returns>The sealed bytes.</returns>
    /// <exception cref="IOException">The fence names a different successor.</exception>
    internal byte[] ReadRelease(Guid successor)
    {
        var data = PrivateFile.Read(_fence);
        return data.Length > HeaderSize && new Guid(data.AsSpan(0, GuidSize)) == successor
            ? data[(HeaderSize)..]
            : throw new IOException("Only the designated successor can receive this sealed store.");
    }

    /// <summary>Imports a sealed generation exactly once, before dispatching any providers.</summary>
    /// <param name="snapshot">The verified predecessor data.</param>
    internal void Restore(byte[] snapshot)
    {
        RequireOwner();
        _ = Directory.CreateDirectory(Path.GetDirectoryName(_directory)!);
        MemoryTransfer.Restore(_directory, snapshot);
    }

    /// <summary>Records only a trusted operation name and UTC time after a successful data operation.</summary>
    /// <param name="operation">The verified action.</param>
    private void RecordSuccess(string operation)
    {
        var stamp = FormattableString.Invariant($"{operation} at {_clock.GetUtcNow():O}");
        try
        {
            PrivateFile.Write(Marker, System.Text.Encoding.UTF8.GetBytes(stamp));
            _unsaved = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A failed health write cannot turn a committed operation into a retry.
            _unsaved = $"{stamp} (health record could not be saved)";
        }
    }

    /// <summary>Reads a bounded, validated health record without displaying arbitrary file contents.</summary>
    /// <returns>The last successful operation and time or a recovery hint.</returns>
    private string ReadSuccess()
    {
        if (_unsaved is not null)
        {
            return _unsaved;
        }

        const int maximumBytes = 64;
        const string unavailable = "unavailable (check node storage)";
        try
        {
            if (!File.Exists(Marker))
            {
                return "none recorded";
            }

            if (new FileInfo(Marker).Length > maximumBytes)
            {
                return unavailable;
            }

            var value = System.Text.Encoding.UTF8.GetString(PrivateFile.Read(Marker));
            return value.Split(" at ") is [Remember or Clear or "recall", var timestamp]
                && DateTimeOffset.TryParseExact(timestamp, "O", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)
                ? value
                : unavailable;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return unavailable;
        }
    }

    /// <summary>Reads one identifier from a durable handover fence.</summary>
    /// <param name="offset">Offset within the header.</param>
    /// <returns>The identifier if this is a recoverable transfer.</returns>
    private Guid? ReadIdentity(int offset)
    {
        if (!File.Exists(_fence))
        {
            return null;
        }

        var data = PrivateFile.Read(_fence);
        return data.Length > HeaderSize ? new Guid(data.AsSpan(offset, GuidSize)) : null;
    }

    /// <summary>Rejects a call after ownership ends.</summary>
    /// <exception cref="IOException">This generation is closed or ownership has moved.</exception>
    private void RequireOwner()
    {
        if (Volatile.Read(ref _disposed) != 0 || File.Exists(_fence))
        {
            throw new IOException("This memory generation has been released. Reconnect to the selected orchestrator.");
        }
    }

    /// <summary>Releases the server while holding the gate.</summary>
    /// <returns>Completion of process shutdown.</returns>
    private async Task CloseAsync()
    {
        if (_core is null)
        {
            return;
        }

        await _core.DisposeAsync().ConfigureAwait(false);
        _core = null;
    }
}
