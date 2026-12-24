// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Owns a running agent that exchanges JSON lines over its standard streams.</summary>
internal sealed class AgentProcess : IAsyncDisposable
{
    /// <summary>The characters of error output to keep.</summary>
    private const int ErrorLimit = 2000;

    /// <summary>How long an agent may take to exit by itself once its input closes.</summary>
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(5);

    /// <summary>The variables that would make an agent think it runs inside another one.</summary>
    private static readonly string[] _inheritedMarkers = ["CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SESSION_ID", "CODEX_THREAD_ID"];

    /// <summary>The agent and everything it has started.</summary>
    private readonly ProcessGroup? _group;

    /// <summary>The agent's input.</summary>
    private readonly Stream _input;

    /// <summary>Splits the output into lines.</summary>
    private readonly LineReader _output;

    /// <summary>Allows one writer at a time.</summary>
    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <summary>The last error output.</summary>
    private readonly StringBuilder _errors = new();

    /// <summary>Reads the error output.</summary>
    private readonly Task _readingErrors;

    /// <summary>Tells whether the work of the agent was stopped.</summary>
    private CancellationToken _stop;

    /// <summary>Initializes a new instance of the <see cref="AgentProcess"/> class for an agent that runs somewhere else.</summary>
    /// <param name="input">The agent's input.</param>
    /// <param name="output">The agent's output.</param>
    internal AgentProcess(Stream input, Stream output)
    {
        _input = input;
        _output = new(output);
        _readingErrors = Task.CompletedTask;
    }

    /// <summary>Initializes a new instance of the <see cref="AgentProcess"/> class.</summary>
    /// <param name="group">The started agent.</param>
    private AgentProcess(ProcessGroup group)
    {
        var process = group.Process;
        _group = group;
        _input = process.StandardInput.BaseStream;
        _output = new(process.StandardOutput.BaseStream);
        _readingErrors = ReadErrorsAsync(process.StandardError);
    }

    /// <summary>Gets the current line of output.</summary>
    public ReadOnlyMemory<byte> Line => _output.Line;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _input.DisposeAsync().ConfigureAwait(false);
            if (_group is not null)
            {
                using var deadline = new CancellationTokenSource(ExitGrace);
                await _group.Process.WaitForExitAsync(deadline.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            Kill();

            // A program that the agent has left behind can keep the error output open for as long as it runs.
            await _readingErrors.WaitAsync(ExitGrace).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        catch (IOException)
        {
            // The agent has already closed its input.
            Kill();
        }

        _output.Dispose();
        _group?.Dispose();
        _writing.Dispose();
    }

    /// <summary>Starts an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The folder to work in.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The running agent.</returns>
    /// <exception cref="InvalidOperationException">The agent could not be started.</exception>
    internal static AgentProcess Start(AgentSpec agent, string folder, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(agent.Path, arguments)
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var name in _inheritedMarkers)
        {
            _ = info.Environment.Remove(name);
        }

        foreach (var (name, value) in agent.Environment)
        {
            info.Environment[name] = value;
        }

        try
        {
            var group = ProcessGroup.Start(info);
            LowerPriority(group.Process);
            return new(group);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"{agent.Name} could not be started: {exception.Message}", exception);
        }
    }

    /// <summary>Reads the next line of output.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the agent closed its output.</returns>
    internal ValueTask<bool> ReadLineAsync(CancellationToken cancellationToken)
    {
        _stop = cancellationToken;
        return _output.ReadAsync(cancellationToken);
    }

    /// <summary>Writes one JSON line.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content inside an object.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the line is sent.</returns>
    internal async Task WriteAsync<TState>(TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        await using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer, state);
            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _input.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
            await _input.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _writing.Release();
        }
    }

    /// <summary>Explains why the agent stopped without finishing.</summary>
    /// <returns>The explanation.</returns>
    internal async Task<string> DescribeExitAsync()
    {
        using var deadline = new CancellationTokenSource(ExitGrace);
        await _readingErrors.WaitAsync(deadline.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (_errors)
        {
            return _errors.Length > 0 ? _errors.ToString().Trim() : "The agent stopped without an answer.";
        }
    }

    /// <summary>Lets the host's own programs go first.</summary>
    /// <param name="process">The agent.</param>
    private static void LowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The agent has already exited or the host does not allow it. The agent works either way.
            Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>
    /// Stops the agent and everything it started. When it has done its work and ended by itself, only the programs that it started directly are stopped.
    /// The others go on, because the user can want them, such as a server.
    /// </summary>
    private void Kill()
    {
        if (_stop.IsCancellationRequested || _group is { Process.HasExited: false })
        {
            _group?.Stop();
            return;
        }

        _group?.StopTree();
    }

    /// <summary>Keeps the end of the error output.</summary>
    /// <param name="errors">The error output.</param>
    /// <returns>A task that ends with the output.</returns>
    private async Task ReadErrorsAsync(StreamReader errors)
    {
        while (await errors.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            lock (_errors)
            {
                _ = _errors.Append(line).Append('\n');
                if (_errors.Length > ErrorLimit)
                {
                    _ = _errors.Remove(0, _errors.Length - ErrorLimit);
                }
            }
        }
    }
}
