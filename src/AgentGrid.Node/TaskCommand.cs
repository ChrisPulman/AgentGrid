// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;

namespace AgentGrid.Node;

/// <summary>Runs authenticated task automation with JSON output and separate approval credentials.</summary>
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
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(DeadlineMinutes));
            if (args is ["project" or "environment", ..])
            {
                return await TaskProfiles.RunAsync(args, output, input: input, cancellationToken: timeout.Token).ConfigureAwait(false);
            }

            if (args is ["approval", ..])
            {
                return await TaskApproval.RunAsync(args[1..], output, timeout.Token).ConfigureAwait(false);
            }

            var environment = string.Empty;
            if (args is ["--environment", var name, ..])
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(name);
                environment = name;
                const int prefixLength = 2;
                args = args[prefixLength..];
            }

            return await RemoteAsync(args, environment, input, output, timeout.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "usage", Usage(args)).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return await ErrorAsync(output, Program.Failure, "refused", args is [Memory, ..]
                ? "The memory host refused the request. Check task memory consent, permissions and the current orchestrator. Reconnect there, then run task memory status --id <uuid>."
                : "The host refused the request. Check task ownership and permissions.").ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "usage", "Check the JSON configuration and schema.").ConfigureAwait(false);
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
    /// <param name="path">Explicit owner file.</param>
    /// <returns>The paired endpoint.</returns>
    /// <exception cref="ArgumentException">The configuration is incomplete.</exception>
    internal static async Task<NodeEndpoint> ReadEndpointAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var endpoint = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path).ConfigureAwait(false), TaskJsonContext.Default.NodeEndpoint);
        if (endpoint?.Hosts is not { Length: > 0 } || Array.Exists(endpoint.Hosts, string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("The owner credential file needs host addresses.");
        }

        if (endpoint.Port is < 1 or > MaximumPort || endpoint.RelayPort is < 0 or > MaximumPort || string.IsNullOrWhiteSpace(endpoint.Fingerprint) || string.IsNullOrWhiteSpace(endpoint.Token))
        {
            throw new ArgumentException("The owner credential file needs port, fingerprint and token.");
        }

        return endpoint;
    }

    /// <summary>Reads submission input only for a new request.</summary>
    /// <param name="input">The prompt source.</param>
    /// <returns>The prompt.</returns>
    /// <exception cref="ArgumentException">The prompt is invalid.</exception>
    internal static async Task<string> ReadPromptAsync(TextReader input)
    {
        var buffer = new char[MaximumPrompt + 1];
        var length = await input.ReadBlockAsync(buffer.AsMemory()).ConfigureAwait(false);
        var prompt = new string(buffer, 0, length);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (prompt.Length > MaximumPrompt)
        {
            throw new ArgumentException("The prompt exceeds one million characters.");
        }

        return prompt;
    }

    /// <summary>Dispatches a remote command using only the selected owner profile.</summary>
    /// <param name="args">Command and options.</param>
    /// <param name="environment">Explicit environment alias.</param>
    /// <param name="input">Standard input.</param>
    /// <param name="output">JSON output.</param>
    /// <param name="token">Command deadline.</param>
    /// <returns>Process exit code.</returns>
    /// <exception cref="ArgumentException">Command or options are invalid.</exception>
    private static async Task<int> RemoteAsync(string[] args, string environment, TextReader input, TextWriter output, CancellationToken token)
    {
        if (args is [Memory, ..])
        {
            var memory = MemoryCommand.Parse(args[1..]);
            var host = await LoadEndpointAsync(environment).ConfigureAwait(false);
            return await MemoryCommand.RunAsync(host, memory.Id, memory.Operation, memory.Text, output, token).ConfigureAwait(false);
        }

        if (IsExtended(args))
        {
            var host = await LoadEndpointAsync(environment).ConfigureAwait(false);
            return args switch
            {
                ["catalog"] => await TaskCatalog.RunAsync(host, output, token).ConfigureAwait(false),
                ["browse", ..] => await WorkspaceCatalog.RunAsync(host, args[1..], output, token).ConfigureAwait(false),
                ["thread", ..] => await TaskThread.RunAsync(host, args[1..], output, token).ConfigureAwait(false),
                ["worktree", ..] => await TaskWorktree.RunAsync(host, args[1..], output, token).ConfigureAwait(false),
                ["result", "--id", var value, "--schema", var path] when Guid.TryParse(value, out var id) && id != Guid.Empty =>
                    await TaskResult.RunAsync(host, id, path, output, token).ConfigureAwait(false),
                ["follow-up" or "queue", ..] => await TaskContinuation.RunAsync(host, args, input, output, token).ConfigureAwait(false),
                _ => throw new ArgumentException("Check the command and option order.", nameof(args)),
            };
        }

        var options = TaskOptions.Parse(args, environment);
        var endpoint = await LoadEndpointAsync(options.Environment).ConfigureAwait(false);
        var prompt = options.Action == TaskOptions.Submit ? await ReadPromptAsync(input).ConfigureAwait(false) : string.Empty;
        return await TaskAutomation.RunAsync(endpoint, options, prompt, output, token).ConfigureAwait(false);
    }

    /// <summary>Recognizes commands using their own option grammar.</summary>
    /// <param name="args">Command words.</param>
    /// <returns>Whether an extended handler is needed.</returns>
    private static bool IsExtended(string[] args) => args is ["catalog" or "browse" or "thread" or "worktree" or "result" or "follow-up" or "queue", ..];

    /// <summary>Loads a named or default connection.</summary>
    /// <param name="environment">Connection alias.</param>
    /// <returns>The paired endpoint.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task<NodeEndpoint> LoadEndpointAsync(string environment) => ReadEndpointAsync(TaskProfiles.EndpointPath(environment));

    /// <summary>Points callers to the applicable credential scope.</summary>
    /// <param name="args">Command options.</param>
    /// <returns>Sanitized recovery guidance.</returns>
    private static string Usage(string[] args) => args is ["approval", ..]
        ? "Inspect the current question and sequence and configure a dedicated AGENTGRID_APPROVAL_CONFIG. See docs/cli-approvals.md."
        : "Check task options, stdin and AGENTGRID_TASK_CONFIG. See docs/issue-11.md.";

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
