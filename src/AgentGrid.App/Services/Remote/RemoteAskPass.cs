// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Avalonia;

namespace AgentGrid.App.Services.Remote;

/// <summary>Routes OpenSSH password requests into a separate, short-lived masked dialog.</summary>
internal static class RemoteAskPass
{
    /// <summary>The largest accepted OpenSSH prompt.</summary>
    private const int MaximumPrompt = 8192;

    /// <summary>Marks only the child OpenSSH authentication helper.</summary>
    private const string Marker = "AGENTGRID_SSH_ASKPASS";

    /// <summary>The profile shown in the authentication dialog.</summary>
    private const string Profile = "AGENTGRID_SSH_PROFILE";

    /// <summary>Enables interactive authentication for a reviewed SSH process.</summary>
    /// <param name="start">The exact SSH child process.</param>
    /// <param name="alias">The selected profile name.</param>
    /// <exception cref="IOException">The desktop apphost is unavailable.</exception>
    internal static void Configure(ProcessStartInfo start, string alias)
    {
        var executable = Environment.ProcessPath;
        if (executable is null || Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "AgentGrid.exe" : "AgentGrid");
        }

        if (!File.Exists(executable))
        {
            throw new IOException("Start the AgentGrid desktop executable to use interactive SSH authentication.");
        }

        start.Environment["SSH_ASKPASS"] = executable;
        start.Environment["SSH_ASKPASS_REQUIRE"] = "force";
        start.Environment[Marker] = "1";
        start.Environment[Profile] = Sanitize(alias);
    }

    /// <summary>Consumes the private child marker before any Master or node can start.</summary>
    /// <param name="args">The SSH prompt.</param>
    /// <param name="code">Zero only when a response has been written.</param>
    /// <returns>Whether this process was launched as an authentication helper.</returns>
    internal static bool TryRun(string[] args, out int code)
    {
        var marker = Environment.GetEnvironmentVariable(Marker);
        var profile = Environment.GetEnvironmentVariable(Profile);
        var mode = Environment.GetEnvironmentVariable("SSH_ASKPASS_PROMPT");
        Environment.SetEnvironmentVariable(Marker, null);
        Environment.SetEnvironmentVariable(Profile, null);
        code = 1;
        if (marker != "1")
        {
            return false;
        }

        if (args is not [var prompt] || !CanAnswer(prompt, mode))
        {
            return true;
        }

        try
        {
            RemoteAskPassApp? app = null;
            _ = AppBuilder.Configure(() => app = new(Sanitize(profile ?? "SSH profile"), Sanitize(prompt)))
                .UsePlatformDetect()
                .WithInterFont()
                .StartWithClassicDesktopLifetime([]);
            if (app?.Answer is { } answer && !answer.Contains('\n') && !answer.Contains('\r'))
            {
                using var writer = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { NewLine = "\n" };
                writer.WriteLine(answer);
                writer.Flush();
                code = 0;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // SSH receives failure. Authentication prompts and answers never enter logs.
            code = 1;
        }

        return true;
    }

    /// <summary>Rejects host-trust confirmation and unsolicited noninteractive requests.</summary>
    /// <param name="prompt">The raw OpenSSH prompt.</param>
    /// <param name="mode">The OpenSSH askpass mode.</param>
    /// <returns>Whether a secret may be requested.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CanAnswer(string prompt, string? mode) =>
        prompt.Length is > 0 and <= MaximumPrompt && mode is not ("confirm" or "none")
        && !prompt.Contains("yes/no", StringComparison.OrdinalIgnoreCase)
        && !prompt.Contains("continue connecting", StringComparison.OrdinalIgnoreCase)
        && !prompt.Contains("authenticity of host", StringComparison.OrdinalIgnoreCase)
        && !prompt.Contains("fingerprint", StringComparison.OrdinalIgnoreCase);

    /// <summary>Removes terminal controls, directional formatting and excessive prompt content.</summary>
    /// <param name="text">Untrusted profile or prompt text.</param>
    /// <returns>A bounded single-line display string.</returns>
    internal static string Sanitize(string text)
    {
        const int limit = 400;
        var clean = new StringBuilder(Math.Min(text.Length, limit));
        foreach (var character in text)
        {
            if (char.IsControl(character) || char.GetUnicodeCategory(character) == UnicodeCategory.Format)
            {
                continue;
            }

            _ = clean.Append(character);
            if (clean.Length == limit)
            {
                break;
            }
        }

        return clean.ToString();
    }
}
