// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Notebooks;

/// <summary>Owns a persistent Jupyter kernel and its isolated local client.</summary>
internal sealed class NotebookKernel : IAsyncDisposable
{
    /// <summary>Diagnostic for missing response fields.</summary>
    private const string MissingResult = "The notebook bridge returned an incomplete result.";

    /// <summary>The most source characters accepted in one execution.</summary>
    private const int MaximumSource = 1_000_000;

    /// <summary>The most characters in an installed kernel name.</summary>
    private const int MaximumKernelName = 128;

    /// <summary>The maximum JSON response length, including escaped output.</summary>
    private const int MaximumLine = 512 * 1_024;

    /// <summary>The maximum returned plain-text characters, including a truncation notice.</summary>
    private const int MaximumOutput = 65_560;

    /// <summary>The stream buffer length.</summary>
    private const int BufferSize = 4_096;

    /// <summary>The maximum startup time for the selected kernel.</summary>
    private static readonly TimeSpan StartupDeadline = TimeSpan.FromSeconds(90);

    /// <summary>Limits how long shutdown waits for the bridge process.</summary>
    private static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(5);

    /// <summary>The owned interpreter and its descendants.</summary>
    private readonly ProcessGroup _group;

    /// <summary>Serializes requests and process disposal.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Guards the number of operations that still use the gate.</summary>
    private readonly Lock _lifecycle = new();

    /// <summary>Completes when all admitted operations have left.</summary>
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Drains the interpreter's error pipe without retaining user content.</summary>
    private readonly Task _stderr;

    /// <summary>Buffered characters not yet consumed by the response reader.</summary>
    private readonly char[] _buffer = new char[BufferSize];

    /// <summary>The next unread character.</summary>
    private int _offset;

    /// <summary>The number of buffered characters.</summary>
    private int _length;

    /// <summary>Whether disposal has started.</summary>
    private int _closed;

    /// <summary>The number of active or queued operations.</summary>
    private int _users;

    /// <summary>The local kernel process ID, or zero until startup has identified it.</summary>
    private int _kernelPid;

    /// <summary>The original kernel start time, used to avoid killing a reused process ID.</summary>
    private long _kernelStarted;

    /// <summary>Initializes a new instance of the <see cref="NotebookKernel"/> class.</summary>
    /// <param name="group">The owned process group.</param>
    private NotebookKernel(ProcessGroup group)
    {
        _group = group;
        _stderr = DrainAsync(group.Process.StandardError);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        lock (_lifecycle)
        {
            if (_closed != 0)
            {
                return;
            }

            _closed = 1;
            if (_users == 0)
            {
                _ = _drained.TrySetResult();
            }
        }

        Stop();
        await _drained.Task.ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(StopDeadline);
        await _group.Process.WaitForExitAsync(deadline.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _stderr.WaitAsync(StopDeadline).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _group.Dispose();
        _gate.Dispose();
    }

    /// <summary>Starts the selected interpreter and waits until its selected kernel is ready.</summary>
    /// <param name="interpreter">The absolute Python interpreter path.</param>
    /// <param name="kernel">The installed Jupyter kernel name.</param>
    /// <param name="folder">The local working directory.</param>
    /// <param name="token">Stops startup and terminates the process group.</param>
    /// <returns>The ready kernel.</returns>
    /// <exception cref="IOException">The interpreter, directory or kernel cannot be started.</exception>
    internal static async Task<NotebookKernel> StartAsync(string interpreter, string kernel, string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var owner = Create(interpreter, kernel, folder);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(StartupDeadline);
        try
        {
            await owner.InitializeAsync(deadline.Token).ConfigureAwait(false);
            return owner;
        }
        catch (Exception exception)
        {
            await owner.DisposeAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested)
            {
                throw new IOException("The selected Jupyter kernel did not start in time.", exception);
            }

            if (exception is JsonException or ArgumentException or InvalidOperationException or Win32Exception)
            {
                throw new IOException("The selected Jupyter kernel could not be started.", exception);
            }

            throw;
        }
    }

    /// <summary>Executes one cell on the same kernel and returns bounded plain text.</summary>
    /// <param name="source">The code to execute.</param>
    /// <param name="token">Stops the execution and its process group.</param>
    /// <returns>The output, execution count and failure state.</returns>
    /// <exception cref="IOException">The kernel is unavailable or returned an invalid response.</exception>
    internal async Task<(string Output, int Count, bool Failed)> RunAsync(string source, CancellationToken token)
    {
        if (source is null || source.Length > MaximumSource)
        {
            throw new IOException("The notebook cell is too large or missing.");
        }

        Enter();
        try
        {
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _closed) != 0)
                {
                    throw new IOException("The notebook kernel is closed.");
                }

                await using var cancel = token.Register(Stop);
                var request = JsonSerializer.Serialize(source, NotebookJson.Default.String);
                await _group.Process.StandardInput.WriteLineAsync(request.AsMemory(), token).ConfigureAwait(false);
                await _group.Process.StandardInput.FlushAsync(token).ConfigureAwait(false);
                using var message = JsonDocument.Parse(await ReadLineAsync(token).ConfigureAwait(false));
                return ReadResult(message.RootElement);
            }
            finally
            {
                _ = _gate.Release();
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException or ObjectDisposedException)
        {
            Stop();
            token.ThrowIfCancellationRequested();
            throw new IOException("The notebook kernel stopped or returned an invalid response.", exception);
        }
        finally
        {
            Leave();
        }
    }

    /// <summary>Starts the isolated client after checking its interpreter, kernel name and working folder.</summary>
    /// <param name="interpreter">The interpreter path.</param>
    /// <param name="kernel">The kernel name.</param>
    /// <param name="folder">The project folder.</param>
    /// <returns>The owned process.</returns>
    /// <exception cref="IOException">The settings are invalid or the process cannot start.</exception>
    private static NotebookKernel Create(string interpreter, string kernel, string folder)
    {
        if (!ValidInterpreter(interpreter) || !ValidWorkingFolder(folder) || !ValidKernelName(kernel))
        {
            throw new IOException("Choose an absolute Python interpreter, an installed kernel and an existing project folder.");
        }

        var start = new ProcessStartInfo(interpreter, ["-I", "-u", "-c", NotebookBridge.Script, kernel])
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        try
        {
            return new(ProcessGroup.Start(start));
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            throw new IOException("The notebook interpreter could not be started.", exception);
        }
    }

    /// <summary>Checks the selected interpreter.</summary>
    /// <param name="path">The interpreter path.</param>
    /// <returns>Whether it names an existing absolute file.</returns>
    private static bool ValidInterpreter(string path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);

    /// <summary>Checks the selected working folder.</summary>
    /// <param name="path">The project folder.</param>
    /// <returns>Whether it names an existing absolute directory.</returns>
    private static bool ValidWorkingFolder(string path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path);

    /// <summary>Finds the local kernel PID in a ready response.</summary>
    /// <param name="message">The bridge response.</param>
    /// <returns>The kernel PID.</returns>
    /// <exception cref="IOException">The response does not report a local ready kernel.</exception>
    private static int ReadKernelId(JsonElement message)
    {
        if (!message.TryGetProperty("ready", out var ready) || ready.ValueKind != JsonValueKind.True
            || !message.TryGetProperty("pid", out var pid) || !pid.TryGetInt32(out var number) || number <= 0)
        {
            throw new IOException("The selected Jupyter kernel did not become ready.");
        }

        return number;
    }

    /// <summary>Validates the result and removes terminal and directional controls.</summary>
    /// <param name="result">The bridge response.</param>
    /// <returns>The bounded execution result.</returns>
    /// <exception cref="IOException">The response is incomplete or invalid.</exception>
    private static (string Output, int Count, bool Failed) ReadResult(JsonElement result)
    {
        var output = ReadOutput(result);
        var number = ReadCount(result);
        var failed = ReadFailure(result);
        var text = output.GetString() ?? string.Empty;
        if (text.Length > MaximumOutput)
        {
            throw new IOException("The notebook bridge returned too much output.");
        }

        var clean = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\n' or '\t' or '\r' || (!char.IsControl(character) && char.GetUnicodeCategory(character) != UnicodeCategory.Format))
            {
                _ = clean.Append(character);
            }
        }

        return (clean.ToString(), number, failed);
    }

    /// <summary>Checks the output field returned by a kernel execution.</summary>
    /// <param name="result">The response.</param>
    /// <returns>The text field.</returns>
    /// <exception cref="IOException">The field is absent or invalid.</exception>
    private static JsonElement ReadOutput(JsonElement result)
    {
        if (!result.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.String)
        {
            throw new IOException(MissingResult);
        }

        return output;
    }

    /// <summary>Checks the count returned by a kernel execution.</summary>
    /// <param name="result">The response.</param>
    /// <returns>The execution count.</returns>
    /// <exception cref="IOException">The field is absent or invalid.</exception>
    private static int ReadCount(JsonElement result)
    {
        if (!result.TryGetProperty("count", out var count) || !count.TryGetInt32(out var number) || number < 0)
        {
            throw new IOException(MissingResult);
        }

        return number;
    }

    /// <summary>Checks whether the execution failed.</summary>
    /// <param name="result">The response.</param>
    /// <returns>The failure state.</returns>
    /// <exception cref="IOException">The field is absent or invalid.</exception>
    private static bool ReadFailure(JsonElement result)
    {
        if (!result.TryGetProperty("failed", out var failed) || failed.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new IOException(MissingResult);
        }

        return failed.GetBoolean();
    }

    /// <summary>Bounds a kernel name and rejects control characters.</summary>
    /// <param name="kernel">The installed kernel name.</param>
    /// <returns>Whether the name can be passed as one argument.</returns>
    private static bool ValidKernelName(string kernel)
    {
        if (string.IsNullOrWhiteSpace(kernel) || kernel.Length > MaximumKernelName)
        {
            return false;
        }

        foreach (var character in kernel)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Continuously discards error output to prevent a full pipe from blocking execution.</summary>
    /// <param name="reader">The bridge error stream.</param>
    /// <returns>The drain operation.</returns>
    private static async Task DrainAsync(StreamReader reader)
    {
        try
        {
            var buffer = new char[BufferSize];
            while (await reader.ReadAsync(buffer).ConfigureAwait(false) is var count && count > 0)
            {
                Array.Clear(buffer, 0, count);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Registers an operation before it can wait on the serialization gate.</summary>
    /// <exception cref="IOException">Disposal has already started.</exception>
    private void Enter()
    {
        lock (_lifecycle)
        {
            if (_closed != 0)
            {
                throw new IOException("The notebook kernel is closed.");
            }

            _users++;
        }
    }

    /// <summary>Releases an operation and wakes disposal when the last operation leaves.</summary>
    private void Leave()
    {
        lock (_lifecycle)
        {
            _users--;
            if (_closed != 0 && _users == 0)
            {
                _ = _drained.TrySetResult();
            }
        }
    }

    /// <summary>Waits for readiness and retains the local kernel identity.</summary>
    /// <param name="token">Stops startup and the process group.</param>
    /// <returns>The initialization operation.</returns>
    private async Task InitializeAsync(CancellationToken token)
    {
        await using var cancel = token.Register(Stop);
        using var message = JsonDocument.Parse(await ReadLineAsync(token).ConfigureAwait(false));
        var id = ReadKernelId(message.RootElement);
        using var kernelProcess = Process.GetProcessById(id);
        _kernelStarted = kernelProcess.StartTime.ToUniversalTime().Ticks;
        Volatile.Write(ref _kernelPid, id);
        token.ThrowIfCancellationRequested();
    }

    /// <summary>Reads one bounded JSON line without accepting an unbounded line allocation.</summary>
    /// <param name="token">Stops the read.</param>
    /// <returns>The response line.</returns>
    /// <exception cref="IOException">The bridge closes or exceeds its response limit.</exception>
    private async Task<string> ReadLineAsync(CancellationToken token)
    {
        var text = new StringBuilder();
        while (true)
        {
            if (_offset == _length)
            {
                _length = await _group.Process.StandardOutput.ReadAsync(_buffer.AsMemory(), token).ConfigureAwait(false);
                _offset = 0;
                if (_length == 0)
                {
                    throw new IOException("The notebook bridge stopped. Check the node interpreter, jupyter_client package and installed kernel name.");
                }
            }

            var character = _buffer[_offset];
            _offset++;
            if (character == '\n')
            {
                return text.ToString();
            }

            if (text.Length >= MaximumLine)
            {
                throw new IOException("The notebook bridge response exceeds its limit.");
            }

            _ = text.Append(character);
        }
    }

    /// <summary>Stops the original local kernel even if it started a separate process session, then stops the bridge group.</summary>
    private void Stop()
    {
        var id = Volatile.Read(ref _kernelPid);
        if (id != 0)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.StartTime.ToUniversalTime().Ticks == _kernelStarted)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception exception) when (exception is ArgumentException or Win32Exception or InvalidOperationException or NotSupportedException)
            {
                System.Diagnostics.Debug.WriteLine(exception.Message);
            }
        }

        _group.Stop();
    }
}
