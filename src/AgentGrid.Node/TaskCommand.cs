// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;

namespace AgentGrid.Node;

/// <summary>Runs authenticated task automation with JSON output and no approval resolution.</summary>
internal static class TaskCommand
{
    /// <summary>The task memory command.</summary>
    private const string Memory = "memory";

    /// <summary>The largest accepted prompt.</summary>
    private const int MaximumPrompt = 1_000_000;

    /// <summary>The maximum command duration in minutes.</summary>
    private const int DeadlineMinutes = 5;

    /// <summary>The greatest TCP port.</summary>
    private const int MaximumPort = 65_535;

    /// <summary>Runs the CLI using a separate owner credential file.</summary>
    /// <param name="args">The command words.</param>
    /// <param name="input">The prompt source.</param>
    /// <param name="output">The JSON destination.</param>
    /// <returns>The stable exit code.</returns>
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output)
    {
        try
        {
            if (args is ["catalog"])
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(DeadlineMinutes));
                return await TaskCatalog.RunAsync(await LoadEndpointAsync().ConfigureAwait(false), output, deadline.Token).ConfigureAwait(false);
            }

            if (args is [Memory, ..])
            {
                var memory = MemoryCommand.Parse(args[1..]);
                using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(DeadlineMinutes));
                return await MemoryCommand.RunAsync(await LoadEndpointAsync().ConfigureAwait(false), memory.Id, memory.Operation, memory.Text, output, deadline.Token).ConfigureAwait(false);
            }

            var options = TaskOptions.Parse(args);
            var endpoint = await LoadEndpointAsync().ConfigureAwait(false);
            var prompt = await ReadPromptAsync(options, input).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(DeadlineMinutes));
            return await TaskAutomation.RunAsync(endpoint, options, prompt, output, timeout.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "usage", "Check task options, stdin and AGENTGRID_TASK_CONFIG. See docs/issue-11.md.").ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return await ErrorAsync(output, Program.Failure, "refused", args is [Memory, ..]
                ? "The memory host refused the request. Check task memory consent, permissions and the current orchestrator. Reconnect there, then run task memory status --id <uuid>."
                : "The host refused the request. Check task memory consent and permissions.").ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "usage", "The owner credential file is not valid JSON.").ConfigureAwait(false);
        }
        catch (System.Security.Authentication.AuthenticationException)
        {
            return await ErrorAsync(output, TaskExit.Authentication, "authentication", "The host certificate or owner credentials were rejected.").ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException or OperationCanceledException or UnauthorizedAccessException)
        {
            return await ErrorAsync(output, TaskExit.Transport, "transport", args is [Memory, ..]
                ? "Reconnect the current orchestrator and run task memory status --id <uuid> before retrying. Check network access and private cache permissions for automatic setup."
                : "The operation could not be confirmed. Retry with the same task identifier.").ConfigureAwait(false);
        }
    }

    /// <summary>Loads credentials without using desktop settings.</summary>
    /// <returns>The paired endpoint.</returns>
    /// <exception cref="ArgumentException">The configuration is incomplete.</exception>
    private static async Task<NodeEndpoint> LoadEndpointAsync()
    {
        var path = Environment.GetEnvironmentVariable("AGENTGRID_TASK_CONFIG");
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var endpoint = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path).ConfigureAwait(false), TaskJsonContext.Default.NodeEndpoint);
        if (endpoint?.Hosts is not { Length: > 0 } || Array.Exists(endpoint.Hosts, string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("The owner credential file needs host addresses.");
        }

        if (endpoint.Port is < 1 or > MaximumPort || string.IsNullOrWhiteSpace(endpoint.Fingerprint) || string.IsNullOrWhiteSpace(endpoint.Token))
        {
            throw new ArgumentException("The owner credential file needs port, fingerprint and token.");
        }

        return endpoint;
    }

    /// <summary>Reads submission input only for a new request.</summary>
    /// <param name="options">The operation.</param>
    /// <param name="input">The prompt source.</param>
    /// <returns>The prompt.</returns>
    /// <exception cref="ArgumentException">The prompt is invalid.</exception>
    private static async Task<string> ReadPromptAsync(TaskOptions options, TextReader input)
    {
        if (options.Action != TaskOptions.Submit)
        {
            return string.Empty;
        }

        var prompt = await input.ReadToEndAsync().ConfigureAwait(false);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (prompt.Length > MaximumPrompt)
        {
            throw new ArgumentException("The prompt exceeds one million characters.");
        }

        return prompt;
    }

    /// <summary>Writes a sanitized error without leaking credentials.</summary>
    /// <param name="output">The JSON destination.</param>
    /// <param name="code">The exit code.</param>
    /// <param name="error">The error category.</param>
    /// <param name="message">The recovery guidance.</param>
    /// <returns>The supplied process result.</returns>
    private static async Task<int> ErrorAsync(TextWriter output, int code, string error, string message)
    {
        await TaskOutput.WriteAsync(output, new(Guid.Empty, error, message), CancellationToken.None).ConfigureAwait(false);
        return code;
    }
}
