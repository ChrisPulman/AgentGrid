// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Owns a running agent that exchanges JSON lines over its standard streams.</summary>
internal sealed class AgentProcess : IAsyncDisposable
{
    /// <summary>The variable that tells Windows with which rights to start programs.</summary>
    internal const string RightsVariable = "__COMPAT_LAYER";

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

    /// <summary>The credential redactor for this child.</summary>
    private readonly SecretShield? _shield;

    /// <summary>The last error output.</summary>
    private readonly StringBuilder _errors = new();

    /// <summary>Reads the error output.</summary>
    private readonly Task _readingErrors;

    /// <summary>Tells whether the work of the agent was stopped.</summary>
    private CancellationToken _stop;

    /// <summary>Initializes a new instance of the <see cref="AgentProcess"/> class for an agent that runs somewhere else.</summary>
    /// <param name="input">The agent's input.</param>
    /// <param name="output">The agent's output.</param>
    /// <param name="shield">The credential redactor.</param>
    /// <param name="errors">Optional error output for a remote agent.</param>
    internal AgentProcess(Stream input, Stream output, SecretShield? shield = null, StreamReader? errors = null)
    {
        _shield = shield;
        _input = input;
        _output = new(output);
        _readingErrors = errors is null ? Task.CompletedTask : ReadErrorsAsync(errors);
    }

    /// <summary>Initializes a new instance of the <see cref="AgentProcess"/> class.</summary>
    /// <param name="group">The started agent.</param>
    /// <param name="shield">The credential redactor.</param>
    private AgentProcess(ProcessGroup group, SecretShield? shield)
    {
        _shield = shield;
        var process = group.Process;
        _group = group;
        _input = process.StandardInput.BaseStream;
        _output = new(process.StandardOutput.BaseStream);
        _readingErrors = ReadErrorsAsync(process.StandardError);
    }

    /// <summary>Gets the current line of output.</summary>
    public ReadOnlyMemory<byte> Line => _shield is null ? _output.Line : Encoding.UTF8.GetBytes(_shield.ScrubMessage(Encoding.UTF8.GetString(_output.Line.Span)));

    /// <summary>Gets a value indicating whether the current line is a message and not a note for people.</summary>
    public bool IsMessage => Line.Span.TrimStart(" \t\r"u8).StartsWith("{"u8);

    /// <summary>Gets what stands before the length of a text.</summary>
    private static ReadOnlySpan<byte> LengthHeader => "Content-Length:"u8;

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

        _ = info.Environment.Remove("AGENTGRID_TEST_DEVICE");

        AvoidPrompts(info);
        foreach (var (name, value) in agent.Environment)
        {
            info.Environment[name] = value;
        }

        foreach (var key in new List<string>(info.Environment.Keys))
        {
            if (IsPrivateVariable(key))
            {
                _ = info.Environment.Remove(key);
            }
        }

        try
        {
            agent.Shield?.Apply(info);
            GitInteraction.Configure(info, agent.IsCatalogCheck);
            if (!agent.IsCatalogCheck)
            {
                GitPublication.Apply(info, agent.PublicationAccount);
            }

            var group = ProcessGroup.Start(info);
            LowerPriority(group.Process);
            return new(group, agent.Shield);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"{agent.Name} could not be started: {exception.Message}", exception);
        }
    }

    /// <summary>Identifies host-only credentials and connection settings.</summary>
    /// <param name="name">The environment name.</param>
    /// <returns>Whether the child must not inherit it.</returns>
    internal static bool IsPrivateVariable(string name) =>
        name.StartsWith("AGENTGRID_MCP_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("AGENTGRID_SECRET_", StringComparison.OrdinalIgnoreCase)
        || name.Equals("OP_SERVICE_ACCOUNT_TOKEN", StringComparison.OrdinalIgnoreCase)
        || name.Equals("AWS_SECRET_ACCESS_KEY", StringComparison.OrdinalIgnoreCase)
        || name.Equals("AWS_SESSION_TOKEN", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lets a program and those that it starts run without a question of Windows for the rights of an administrator, which nobody may see.</summary>
    /// <param name="info">The program.</param>
    internal static void AvoidPrompts(ProcessStartInfo info)
    {
        if (OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
        {
            // A program that would ask starts without these rights. The agent then reads an error instead of waiting for a click.
            _ = info.Environment.TryAdd(RightsVariable, "RunAsInvoker");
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

    /// <summary>Reads the next line of output, but does not wait for ever.</summary>
    /// <param name="patience">How long to wait, or <see langword="null"/> to wait until the agent stops.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the agent closed its output or was silent for too long.</returns>
    internal async ValueTask<bool> ReadLineAsync(TimeSpan? patience, CancellationToken cancellationToken)
    {
        if (patience is not { } time)
        {
            return await ReadLineAsync(cancellationToken).ConfigureAwait(false);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(time);
        try
        {
            _stop = cancellationToken;
            return await _output.ReadAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Reads up to the next message. An agent can also write notes for people, such as a warning of its runtime.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the agent closed its output.</returns>
    internal async ValueTask<bool> ReadMessageAsync(CancellationToken cancellationToken)
    {
        while (await ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            if (IsMessage)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads the next text of an agent that announces the length of each one.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the agent closed its output.</returns>
    internal async ValueTask<bool> ReadFrameAsync(CancellationToken cancellationToken)
    {
        var length = 0;
        while (await ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            var header = _output.Line.Span.Trim(" \r"u8);
            if (header.IsEmpty && length > 0)
            {
                return await _output.ReadAsync(length, cancellationToken).ConfigureAwait(false);
            }

            if (header.StartsWith(LengthHeader) && Utf8Parser.TryParse(header[LengthHeader.Length..].TrimStart(" "u8), out int announced, out _))
            {
                length = announced;
            }
        }

        return false;
    }

    /// <summary>Writes one JSON text after its length.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content inside an object.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the text is sent.</returns>
    internal async Task WriteFrameAsync<TState>(TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        var content = Format(state, write);
        var frame = new ArrayBufferWriter<byte>();
        frame.Write(LengthHeader);
        frame.Write(Encoding.ASCII.GetBytes($" {content.WrittenCount}\r\n\r\n"));
        frame.Write(content.WrittenSpan);
        await SendAsync(frame.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes one JSON line.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content inside an object.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the line is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WriteAsync<TState>(TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken) =>
        SendAsync(Format(state, write).WrittenMemory, cancellationToken);

    /// <summary>Writes a text for people and ends the input.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the text is sent.</returns>
    internal async Task WriteTextAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(Encoding.UTF8.GetBytes(text), cancellationToken).ConfigureAwait(false);
            await _input.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException exception)
        {
            // The agent ended before it read everything. What it says then tells more.
            Debug.WriteLine(exception.Message);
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

    /// <summary>Creates one JSON text that ends with a new line.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content inside an object.</param>
    /// <returns>The text.</returns>
    private static ArrayBufferWriter<byte> Format<TState>(TState state, Action<Utf8JsonWriter, TState> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            write(writer, state);
            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        return buffer;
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

    /// <summary>Sends a text without mixing it with another one.</summary>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the text is sent.</returns>
    private async Task SendAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _input.WriteAsync(text, cancellationToken).ConfigureAwait(false);
            await _input.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _writing.Release();
        }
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
                _ = _errors.Append(_shield?.ScrubMessage(line) ?? line).Append('\n');
                if (_errors.Length > ErrorLimit)
                {
                    _ = _errors.Remove(0, _errors.Length - ErrorLimit);
                }
            }
        }
    }
}
