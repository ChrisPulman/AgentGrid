// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace AgentGrid.Core.Contracts;

/// <summary>Describes the operating system running a provider, independently of its registration computer.</summary>
internal static class ExecutionPlatform
{
    /// <summary>Windows desktop or runner.</summary>
    internal const string Windows = "Windows";

    /// <summary>Linux, including a WSL distribution.</summary>
    internal const string Linux = "Linux";

    /// <summary>Apple desktop operating system.</summary>
    internal const string Mac = "macOS";

    /// <summary>No trustworthy platform information is available.</summary>
    internal const string Unknown = "Unknown";

    /// <summary>Gets the local process platform.</summary>
    internal static string Current => Resolve(RuntimeInformation.RuntimeIdentifier);

    /// <summary>Maps an advertised runtime identifier to a fixed, safe display name.</summary>
    /// <param name="platform">The operating system or runtime identifier from the host handshake.</param>
    /// <returns>The platform family.</returns>
    internal static string Resolve(string platform)
    {
        var family = platform.AsSpan().Trim();
        var separator = family.IndexOf('-');
        if (separator >= 0)
        {
            family = family[..separator];
        }

        return family.ToString().ToLowerInvariant() switch
        {
            "win" or "windows" or "win10" => Windows,
            "linux" or "ubuntu" => Linux,
            "osx" or "macos" or "darwin" => Mac,
            _ => Unknown,
        };
    }

    /// <summary>Resolves an installation without applying the registration host's OS to hosted work.</summary>
    /// <param name="platform">Authenticated host platform.</param>
    /// <param name="agent">Execution provider.</param>
    /// <param name="cloudPlatform">Explicit Copilot runner choice or an empty default.</param>
    /// <returns>The reported local OS or the expected cloud OS.</returns>
    internal static string Resolve(string platform, AgentInstallation agent, string cloudPlatform = "") => !agent.IsHosted
        ? Resolve(platform)
        : agent.Kind switch
        {
            AgentKind.Codex => Linux,
            AgentKind.Copilot when string.IsNullOrEmpty(cloudPlatform) => Linux,
            AgentKind.Copilot when cloudPlatform is Windows or Linux => cloudPlatform,
            _ => Unknown,
        };
}
