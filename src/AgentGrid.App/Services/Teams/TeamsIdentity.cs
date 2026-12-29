// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.Services.Teams;

/// <summary>Optionally reads the current Azure CLI identity without starting authentication.</summary>
internal static class TeamsIdentity
{
    /// <summary>The total deadline for both read-only queries.</summary>
    private const int TimeoutSeconds = 15;

    /// <summary>The maximum captured characters per process stream.</summary>
    private const int OutputLimit = 4096;

    /// <summary>Reads the existing signed-in tenant and user, if available.</summary>
    /// <param name="token">Cancels the optional lookup.</param>
    /// <returns>The existing tenant and user or empty identifiers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<(Guid Tenant, Guid User)> ReadAsync(CancellationToken token) => ReadAsync(QueryAsync, token);

    /// <summary>Runs two fixed queries with a single bounded lifetime.</summary>
    /// <param name="query">The read-only query implementation.</param>
    /// <param name="token">Cancels the lookup.</param>
    /// <returns>Only a complete pair of valid identifiers.</returns>
    internal static async Task<(Guid Tenant, Guid User)> ReadAsync(Func<bool, CancellationToken, Task<string>> query, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            var tenant = await query(false, deadline.Token).ConfigureAwait(false);
            if (!Guid.TryParse(tenant.Trim(), out var tenantId) || tenantId == Guid.Empty)
            {
                return default;
            }

            var user = await query(true, deadline.Token).ConfigureAwait(false);
            return Guid.TryParse(user.Trim(), out var userId) && userId != Guid.Empty ? (tenantId, userId) : default;
        }
        catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException or OperationCanceledException or ArgumentException or NotSupportedException)
        {
            // Optional discovery never publishes command output, paths, or authentication diagnostics.
            return default;
        }
    }

    /// <summary>Builds commands exclusively from trusted operation literals.</summary>
    /// <param name="executable">The resolved Azure CLI executable.</param>
    /// <param name="user">Whether to query the signed-in user.</param>
    /// <returns>The noninteractive process configuration.</returns>
    internal static ProcessStartInfo CreateStart(string executable, bool user)
    {
        var arguments = user ? "ad signed-in-user show --query id --output tsv --only-show-errors" : "account show --query tenantId --output tsv --only-show-errors";
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            start.WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty;
            start.ArgumentList.Add("/d");
            start.ArgumentList.Add("/s");
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add(user ? @".\az.cmd ad signed-in-user show --query id --output tsv --only-show-errors" : @".\az.cmd account show --query tenantId --output tsv --only-show-errors");
        }
        else
        {
            foreach (var argument in arguments.Split(' '))
            {
                start.ArgumentList.Add(argument);
            }
        }

        start.Environment["AZURE_CORE_COLLECT_TELEMETRY"] = "no";
        start.Environment["AZURE_CORE_DISABLE_CONFIRM_PROMPT"] = "yes";
        start.Environment["AZURE_EXTENSION_USE_DYNAMIC_INSTALL"] = "no";
        return start;
    }

    /// <summary>Finds Azure CLI only in absolute PATH entries.</summary>
    /// <returns>The executable or an empty string.</returns>
    private static string FindCli()
    {
        string[] names = OperatingSystem.IsWindows() ? ["az.exe", "az.cmd"] : ["az"];
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            foreach (var name in names)
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }

        return string.Empty;
    }

    /// <summary>Executes one bounded query and discards all diagnostics.</summary>
    /// <param name="user">Whether to query the user.</param>
    /// <param name="token">The shared deadline.</param>
    /// <returns>The bounded TSV output.</returns>
    /// <exception cref="IOException">CLI unavailable or query failed.</exception>
    private static async Task<string> QueryAsync(bool user, CancellationToken token)
    {
        var executable = FindCli();
        if (executable.Length == 0)
        {
            throw new IOException("Azure CLI unavailable.");
        }

        using var process = Process.Start(CreateStart(executable, user)) ?? throw new IOException("Azure CLI unavailable.");
        process.StandardInput.Close();
        await using var cancellation = token.UnsafeRegister(static state => Stop((Process)state!), process);
        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, token);
            var error = ReadBoundedAsync(process.StandardError, token);
            var exit = process.WaitForExitStatusAsync(token);
            await Task.WhenAll(output, error, exit).ConfigureAwait(false);
            return (await exit.ConfigureAwait(false)).ExitCode == 0 ? await output.ConfigureAwait(false) : string.Empty;
        }
        finally
        {
            Stop(process);
        }
    }

    /// <summary>Reads finite stream output without retaining unlimited diagnostics.</summary>
    /// <param name="reader">The redirected stream.</param>
    /// <param name="token">The shared deadline.</param>
    /// <returns>The bounded text.</returns>
    /// <exception cref="IOException">Output exceeds its finite bound.</exception>
    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken token)
    {
        const int BufferLength = 512;
        var buffer = new char[BufferLength];
        var result = new StringBuilder();
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (result.Length + count > OutputLimit)
            {
                throw new IOException("Azure CLI output unavailable.");
            }

            _ = result.Append(buffer, 0, count);
        }

        return result.ToString();
    }

    /// <summary>Stops only the process tree owned by this lookup.</summary>
    /// <param name="process">The owned CLI process.</param>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // The child may already have exited.
        }
    }
}
