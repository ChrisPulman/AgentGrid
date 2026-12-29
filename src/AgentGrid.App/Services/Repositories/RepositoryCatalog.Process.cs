// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.Services.Repositories;

/// <summary>Runs provider CLIs without a shell or published command diagnostics.</summary>
internal static partial class RepositoryCatalog
{
    /// <summary>The clone deadline in minutes.</summary>
    private const int CloneMinutes = 30;

    /// <summary>The CLI deadline in minutes.</summary>
    private const int CliMinutes = 2;

    /// <summary>The maximum page response size.</summary>
    private const int OutputLimit = 8_388_608;

    /// <summary>Runs Azure CLI, including the bundled Python entry point used by Windows installations.</summary>
    /// <param name="arguments">Individual argument values.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Captured standard output.</returns>
    /// <exception cref="InvalidOperationException">The CLI operation is unavailable or invalid.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string> RunAzAsync(string[] arguments, CancellationToken token) => RunAsync("az", arguments, token);

    /// <summary>Runs a GitHub API call with JSON over private standard input.</summary>
    /// <param name="arguments">API arguments.</param>
    /// <param name="body">Optional JSON input.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The bounded response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string> GitHubApiAsync(string[] arguments, string? body, CancellationToken token) => RunAsync("gh", arguments, token, input: body);

    /// <summary>Builds a CLI start configuration from individual arguments.</summary>
    /// <param name="command">The allowed command name.</param>
    /// <param name="arguments">Individual argument values.</param>
    /// <returns>The no-shell configuration.</returns>
    /// <exception cref="InvalidOperationException">The CLI operation is unavailable or invalid.</exception>
    /// <exception cref="ArgumentException">The command is unsupported.</exception>
    internal static ProcessStartInfo CreateStart(string command, string[] arguments)
    {
        if (command is not "gh" and not "az" and not "git")
        {
            throw new ArgumentException("Unsupported repository command.", nameof(command));
        }

        var executable = FindExecutable(command);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.WorkingDirectory = Path.GetTempPath();
        start.StandardInputEncoding = new UTF8Encoding(false);
        start.StandardOutputEncoding = Encoding.UTF8;
        if (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            var folder = Path.GetDirectoryName(executable)!;
            var python = Path.GetFullPath(Path.Combine(folder, "..", "python.exe"));
            if (!File.Exists(python))
            {
                throw new InvalidOperationException("This Azure CLI installation has no supported executable entry point.");
            }

            start.FileName = python;
            start.ArgumentList.Add("-Im");
            start.ArgumentList.Add("azure.cli");
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var remove = new List<string>();
        foreach (var key in start.Environment.Keys)
        {
            if (SensitiveEnvironment(key))
            {
                remove.Add(key);
            }
        }

        foreach (var key in remove)
        {
            _ = start.Environment.Remove(key);
        }

        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["AZURE_CORE_COLLECT_TELEMETRY"] = "no";
        start.Environment["AZURE_CORE_DISABLE_CONFIRM_PROMPT"] = "yes";
        start.Environment["AZURE_EXTENSION_USE_DYNAMIC_INSTALL"] = "no";
        return start;
    }

    /// <summary>Finds a CLI in an absolute PATH entry.</summary>
    /// <param name="command">The command name.</param>
    /// <returns>The executable path.</returns>
    /// <exception cref="InvalidOperationException">The CLI operation is unavailable or invalid.</exception>
    private static string FindExecutable(string command)
    {
        string[] names = [command];
        if (OperatingSystem.IsWindows())
        {
            names = command == "az" ? ["az.exe", "az.cmd"] : [$"{command}.exe"];
        }

        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            foreach (var name in names)
            {
                var executable = Path.Combine(folder, name);
                if (File.Exists(executable))
                {
                    return executable;
                }
            }
        }

        throw new InvalidOperationException("Install and sign in to the required provider CLI and Git first.");
    }

    /// <summary>Runs one bounded CLI operation and discards diagnostic output.</summary>
    /// <param name="command">The command.</param>
    /// <param name="arguments">The separate arguments.</param>
    /// <param name="token">Cancellation.</param>
    /// <param name="environment">Optional ephemeral authentication configuration.</param>
    /// <param name="input">Optional JSON input.</param>
    /// <returns>Bounded standard output.</returns>
    /// <exception cref="InvalidOperationException">The CLI operation is unavailable or invalid.</exception>
    private static async Task<string> RunAsync(string command, string[] arguments, CancellationToken token, Dictionary<string, string>? environment = null, string? input = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(command == "git" ? TimeSpan.FromMinutes(CloneMinutes) : TimeSpan.FromMinutes(CliMinutes));
        var start = CreateStart(command, arguments);
        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                start.Environment[pair.Key] = pair.Value;
            }
        }

        using var process = new Process { StartInfo = start };
        try
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (!process.Start())
            {
                throw new InvalidOperationException("The provider CLI could not start.");
            }

            await using var cancellation = deadline.Token.UnsafeRegister(static state => Stop((Process)state!), process);
            var output = ReadAsync(process.StandardOutput, true, deadline.Token);
            var errors = ReadAsync(process.StandardError, false, deadline.Token);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), deadline.Token).ConfigureAwait(false);
            }

            process.StandardInput.Close();
            var exit = process.WaitForExitStatusAsync(deadline.Token);
            await Task.WhenAll(output, errors, exit).ConfigureAwait(false);
            if (await exit.ConfigureAwait(false) is not { ExitCode: 0, Signal: null })
            {
                throw new InvalidOperationException("The repository operation failed. Check CLI sign-in and repository access.");
            }

            return await output.ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("The provider CLI could not start.");
        }
        finally
        {
            Stop(process);
        }
    }

    /// <summary>Drains a process stream while limiting retained output.</summary>
    /// <param name="reader">The stream reader.</param>
    /// <param name="capture">Whether to retain output.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The captured output or an empty string.</returns>
    /// <exception cref="InvalidOperationException">The CLI operation is unavailable or invalid.</exception>
    private static async Task<string> ReadAsync(StreamReader reader, bool capture, CancellationToken token)
    {
        var output = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
        {
            if (!capture)
            {
                continue;
            }

            if (output.Length + count > OutputLimit)
            {
                throw new InvalidOperationException("The provider response exceeded the supported page size.");
            }

            _ = output.Append(buffer, 0, count);
        }

        return output.ToString();
    }

    /// <summary>Checks environment overrides which may change identity or expose authentication.</summary>
    /// <param name="key">The environment key.</param>
    /// <returns>Whether it must be removed.</returns>
    private static bool SensitiveEnvironment(string key) => (key.StartsWith("GH_", StringComparison.OrdinalIgnoreCase) && !key.Equals("GH_CONFIG_DIR", StringComparison.OrdinalIgnoreCase))
        || key.StartsWith("GITHUB_", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("GIT_CONFIG_", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("GIT_TRACE", StringComparison.OrdinalIgnoreCase)
        || key is "GIT_DIR" or "GIT_WORK_TREE" or "GIT_CURL_VERBOSE" or "GIT_SSL_NO_VERIFY" or "AZURE_DEVOPS_EXT_PAT";

    /// <summary>Terminates a canceled or timed-out process tree.</summary>
    /// <param name="process">The process.</param>
    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // A process which already exited needs no cleanup.
        }
    }
}
