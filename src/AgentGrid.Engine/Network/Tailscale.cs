// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Network;

/// <summary>Uses Tailscale. Its account and its other settings stay as they are.</summary>
internal sealed class Tailscale : ITailnet
{
    /// <summary>Where its maker explains the installation for each system.</summary>
    internal const string Page = "https://tailscale.com/download";

    /// <summary>The start of the address of a sign-in page.</summary>
    private const string LinkStart = "https://";

    /// <summary>The package for Windows.</summary>
    private const string WingetId = "Tailscale.Tailscale";

    /// <summary>The words for a tool that is missing.</summary>
    private const string NotThere = "Tailscale is not installed.";

    /// <inheritdoc/>
    public bool CanInstall => OperatingSystem.IsWindows();

    /// <inheritdoc/>
    public bool CanConnect => !OperatingSystem.IsLinux() || Environment.IsPrivilegedProcess;

    /// <inheritdoc/>
    public async Task<TailnetStatus> ReadAsync(CancellationToken cancellationToken)
    {
        if (FindProgram() is not { } program)
        {
            return new(TailnetState.Missing, string.Empty, string.Empty, default);
        }

        try
        {
            var result = await ToolProcess.RunAsync(CreateStart(program, "status", "--json"), cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? Read(System.Text.Encoding.UTF8.GetBytes(result.Output)) : new(TailnetState.Stopped, string.Empty, string.Empty, default);
        }
        catch (Exception exception) when (exception is Win32Exception or System.Text.Json.JsonException)
        {
            Debug.WriteLine(exception.Message);
            return new(TailnetState.Stopped, string.Empty, string.Empty, default);
        }
    }

    /// <inheritdoc/>
    public Task InstallAsync(CancellationToken cancellationToken) =>
        CanInstall ? PackageInstaller.RunAsync(PackageInstaller.CreatePackageStart(WingetId), string.Empty, cancellationToken) : throw new IOException($"Install Tailscale from {Page}");

    /// <inheritdoc/>
    public async Task ConnectAsync(Action<Uri> showLink, CancellationToken cancellationToken)
    {
        var program = FindProgram() ?? throw new IOException(NotThere);
        try
        {
            using var group = ProcessGroup.Start(CreateStart(program, "up"));
            await using var stop = cancellationToken.UnsafeRegister(static state => ((ProcessGroup)state!).Stop(), group).ConfigureAwait(false);
            var process = group.Process;
            var output = FindLinkAsync(process.StandardOutput, showLink);
            var words = await FindLinkAsync(process.StandardError, showLink).ConfigureAwait(false);
            _ = await output.ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (status.ExitCode != 0)
            {
                throw new IOException($"Tailscale did not connect. {words}");
            }
        }
        catch (Win32Exception exception)
        {
            throw new IOException($"Tailscale does not start. {exception.Message}", exception);
        }

        if (OperatingSystem.IsWindows())
        {
            // Without this, Windows is only reachable while its user is signed in.
            _ = await ToolProcess.RunAsync(CreateStart(program, "set", "--unattended"), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the state as Tailscale describes it.</summary>
    /// <param name="content">The description.</param>
    /// <returns>The state.</returns>
    internal static TailnetStatus Read(ReadOnlySpan<byte> content)
    {
        var status = new JsonCursor(content);
        var self = status["Self"u8];
        var state = status["BackendState"u8].GetString() switch
        {
            "Running" => TailnetState.Connected,
            "NeedsMachineAuth" => TailnetState.WaitsForApproval,
            _ => TailnetState.Disconnected,
        };
        var address = string.Empty;
        var addresses = self["TailscaleIPs"u8];
        while (address.Length == 0 && addresses.MoveNext(out var item))
        {
            address = item.GetString() is var text && text.Contains('.', StringComparison.Ordinal) ? text : string.Empty;
        }

        _ = DateTimeOffset.TryParse(self["KeyExpiry"u8].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiry);
        return new(state, self["DNSName"u8].GetString().TrimEnd('.'), address, expiry);
    }

    /// <summary>Finds the program that controls Tailscale.</summary>
    /// <returns>The program, or <see langword="null"/> when it is not installed.</returns>
    internal static string? FindProgram()
    {
        if (AgentLocator.FindProgram("tailscale") is { } found)
        {
            return found;
        }

        var usual = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe")
            : "/Applications/Tailscale.app/Contents/MacOS/Tailscale";
        return File.Exists(usual) ? usual : null;
    }

    /// <summary>Describes how to run a command of Tailscale.</summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">The command.</param>
    /// <returns>The program and its arguments.</returns>
    private static ProcessStartInfo CreateStart(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments) { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };

        // On a Mac, the application and the command are one program.
        start.Environment["TAILSCALE_BE_CLI"] = "1";
        return start;
    }

    /// <summary>Reads what Tailscale says and looks for the sign-in page.</summary>
    /// <param name="reader">What it says.</param>
    /// <param name="showLink">Receives the address of the page.</param>
    /// <returns>The last line.</returns>
    private static async Task<string> FindLinkAsync(StreamReader reader, Action<Uri> showLink)
    {
        var last = string.Empty;
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            var text = line.Trim();
            last = text.Length > 0 ? text : last;
            if (text.StartsWith(LinkStart, StringComparison.Ordinal) && Uri.TryCreate(text, UriKind.Absolute, out var link))
            {
                showLink(link);
            }
        }

        return last;
    }
}
