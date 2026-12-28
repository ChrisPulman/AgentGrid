// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Remote;

/// <summary>Runs one foreground node through a user-selected distribution or verified OpenSSH alias.</summary>
internal static class RemoteLaunch
{
    /// <summary>Wire version returned only by compatible remote commands.</summary>
    private const string Protocol = "AGENTGRID-REMOTE-1";

    /// <summary>Constructs arguments without interpolating user names or file paths into shell code.</summary>
    /// <param name="host">Approved route.</param>
    /// <param name="create">Whether to initialize the profile.</param>
    /// <param name="interactive">Whether to allow authentication prompts.</param>
    /// <param name="length">Byte count for an optional fresh install.</param>
    /// <returns>The child process configuration.</returns>
    /// <exception cref="IOException">The selected executable, transport or identity is unavailable or invalid.</exception>
    internal static ProcessStartInfo Build(SavedHost host, bool create, bool interactive, long length)
    {
        const int firstPort = 1024;
        if (host.RemoteProfile == Guid.Empty || host.Port is < firstPort or > ushort.MaxValue
            || !(host.RemoteWsl ? RemoteDiscovery.IsDistribution(host.RemoteName) : RemoteDiscovery.IsSafeName(host.RemoteName)))
        {
            throw new IOException("Select a valid distribution or SSH alias and an unprivileged port.");
        }

        var start = new ProcessStartInfo(host.RemoteWsl ? "wsl.exe" : "ssh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        var command = Script(host, create, length);
        if (host.RemoteWsl)
        {
            foreach (var arg in new[] { "--distribution", host.RemoteName, "--exec", "sh", "-c", command })
            {
                start.ArgumentList.Add(arg);
            }
        }
        else
        {
            ConfigureSsh(start, host, interactive);
            start.ArgumentList.Add(command);
        }

        return start;
    }

    /// <summary>Starts the approved service and checks the identity before exposing the route.</summary>
    /// <param name="host">Profile and transport.</param>
    /// <param name="binary">Optional local executable to upload.</param>
    /// <param name="interactive">Whether this operation is user initiated.</param>
    /// <param name="token">Cancellation and startup deadline.</param>
    /// <returns>The running service, identity and initial ticket.</returns>
    /// <exception cref="IOException">The selected executable, transport or identity is unavailable or invalid.</exception>
    internal static async Task<(Process Child, Guid Id, PairingTicket? Ticket)> StartAsync(SavedHost host, string binary, bool interactive, CancellationToken token)
    {
        var create = host.Id == Guid.Empty;
        await using var source = Open(binary);
        var start = Build(host, create, interactive, source?.Length ?? 0);
        var child = Process.Start(start) ?? throw new IOException("Cannot start the selected transport.");
        try
        {
            var reason = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            child.ErrorDataReceived += (_, line) =>
            {
                if (Explain(line.Data) is { } detail)
                {
                    _ = reason.TrySetResult(detail);
                }
            };
            child.BeginErrorReadLine();
            if (source is not null)
            {
                await source.CopyToAsync(child.StandardInput.BaseStream, token).ConfigureAwait(false);
                await child.StandardInput.BaseStream.FlushAsync(token).ConfigureAwait(false);
            }

            var response = await child.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
            if (response is null)
            {
                await child.WaitForExitAsync(token).ConfigureAwait(false);
                throw new IOException(reason.Task.IsCompletedSuccessfully
                    ? await reason.Task.ConfigureAwait(false)
                    : "The remote service stopped before it was ready. Check the selected executable, SSH profile and port.");
            }

            var (id, ticket) = Parse(host, response);
            return (child, id, ticket);
        }
        catch
        {
            await EndAsync(child).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Validates the service handshake without echoing the single-use secret.</summary>
    /// <param name="host">Requested route.</param>
    /// <param name="response">First line from the service.</param>
    /// <returns>The node identity and optional ticket.</returns>
    /// <exception cref="IOException">The selected executable, transport or identity is unavailable or invalid.</exception>
    internal static (Guid Id, PairingTicket? Ticket) Parse(SavedHost host, string? response)
    {
        if (response?.Split(' ') is [Protocol, var identity, var value] && Guid.TryParseExact(identity, "N", out var id) && id != Guid.Empty)
        {
            if (host.Id == id && value == "-")
            {
                return (id, null);
            }

            if (host.Id == Guid.Empty && PairingTicket.TryParse(value, out var ticket) && ticket.Port == ServicePort(host))
            {
                return (id, ticket with { Host = "127.0.0.1", Port = host.Port, Code = ticket.Code.Split(',')[0] });
            }
        }

        throw new IOException("The node did not confirm its identity. Check SSH authentication and known hosts, localhost forwarding and the remote AgentGrid version.");
    }

    /// <summary>Classifies known problems without showing remote output or credentials.</summary>
    /// <param name="line">An error line from the launcher.</param>
    /// <returns>A safe explanation when recognized.</returns>
    internal static string? Explain(string? line)
    {
        if (line is null)
        {
            return null;
        }

        if (line.Contains("host key verification failed", StringComparison.OrdinalIgnoreCase) || line.Contains("HOST IDENTIFICATION HAS CHANGED", StringComparison.Ordinal))
        {
            return "Verify the SSH host key independently and confirm the known hosts entry before connecting.";
        }

        if (line.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            return "Access denied. Check the SSH account, key or passphrase and permission to execute the selected program.";
        }

        if (line.Contains("forwarding failed", StringComparison.OrdinalIgnoreCase) || line.Contains("Address already in use", StringComparison.OrdinalIgnoreCase))
        {
            return "The local forward is unavailable. Check the port and SSH forwarding permissions.";
        }

        if (line.Contains("install or update .NET", StringComparison.OrdinalIgnoreCase))
        {
            return "The target lacks the required .NET runtime. Choose a standalone node executable for that computer.";
        }

        return line.Contains("agentgrid-node", StringComparison.OrdinalIgnoreCase) && line.Contains("not found", StringComparison.OrdinalIgnoreCase)
            ? "The remote shell cannot find agentgrid-node. Choose a standalone executable to install."
            : null;
    }

    /// <summary>Closes the session input so the remote process can release the profile.</summary>
    /// <param name="child">Only the process owned by this session.</param>
    /// <returns>Completion of transport shutdown.</returns>
    internal static Task EndAsync(Process child)
    {
        try
        {
            child.StandardInput.Close();
        }
        catch (IOException)
        {
            // The peer has already disconnected.
        }

        return ReapAsync(child);
    }

    /// <summary>Waits for a graceful exit before stopping a stuck local transport.</summary>
    /// <param name="child">The foreground transport.</param>
    /// <returns>The cleanup.</returns>
    private static async Task ReapAsync(Process child)
    {
        const int seconds = 5;
        using (child)
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds)))
        {
            try
            {
                await child.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                }
            }
        }
    }

    /// <summary>Opens the executable locally. Its name is never sent to the target.</summary>
    /// <param name="binary">A trusted executable or an empty string.</param>
    /// <returns>The optional payload.</returns>
    /// <exception cref="IOException">The selected executable, transport or identity is unavailable or invalid.</exception>
    private static FileStream? Open(string binary)
    {
        if (binary.Length == 0)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(binary))
        {
            throw new IOException("Select an absolute path to the target executable.");
        }

        return File.OpenRead(binary);
    }

    /// <summary>Produces the POSIX launch command using only typed identifiers and numbers.</summary>
    /// <param name="host">The isolated route.</param>
    /// <param name="create">Whether the service must initialize a profile.</param>
    /// <param name="length">Optional install size.</param>
    /// <returns>The literal command.</returns>
    /// <exception cref="IOException">The selected executable, transport or identity is unavailable or invalid.</exception>
    private static string Script(SavedHost host, bool create, long length)
    {
        var profile = host.RemoteProfile.ToString("N");
        var prefix = "set -eu; umask 077; cd \"$HOME\"; ";
        var program = "agentgrid-node";
        if (host.RemoteStaged)
        {
            prefix += $"d=\"$HOME/.agentgrid-remote-{profile}\"; ";
            program = "\"$d/agentgrid-node\"";
            if (create)
            {
                if (length <= 0)
                {
                    throw new IOException("The selected executable is empty.");
                }

                var count = length.ToString(CultureInfo.InvariantCulture);
                prefix += $"mkdir \"$d\"; head -c {count} > \"$d/upload\"; test \"$(wc -c < \"$d/upload\")\" -eq {count}; chmod 700 \"$d/upload\"; mv \"$d/upload\" {program}; ";
            }
        }

        return prefix + string.Create(CultureInfo.InvariantCulture, $"exec {program} remote {profile} {ServicePort(host)} {(create ? "create" : "resume")}");
    }

    /// <summary>Separates SSH service and listener ports even when the alias points back to this machine.</summary>
    /// <param name="host">The managed route.</param>
    /// <returns>The port on the remote loopback interface.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static int ServicePort(SavedHost host)
    {
        if (host.RemoteWsl)
        {
            return host.Port;
        }

        return host.Port == ushort.MaxValue ? host.Port - 1 : host.Port + 1;
    }

    /// <summary>Requires a known key and a loopback-only forward without sharing other SSH sessions.</summary>
    /// <param name="start">OpenSSH invocation.</param>
    /// <param name="host">Approved alias and port.</param>
    /// <param name="interactive">Whether to prompt.</param>
    private static void ConfigureSsh(ProcessStartInfo start, SavedHost host, bool interactive)
    {
        var route = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{host.Port}:127.0.0.1:{ServicePort(host)}");
        string[] args = ["-T", "-S", "none", "-o", "StrictHostKeyChecking=yes", "-o", "ExitOnForwardFailure=yes",
            "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=2", "-o", "ForwardAgent=no",
            "-o", "PermitLocalCommand=no", "-o", "RemoteCommand=none", "-o", "UpdateHostKeys=no",
            "-o", interactive ? "BatchMode=no" : "BatchMode=yes", "-L", route, "--", host.RemoteName];
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        if (interactive)
        {
            RemoteAskPass.Configure(start, host.RemoteName);
        }
    }
}
