// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Lists how agents are installed. The list is fixed, so nobody can make a host run anything else.</summary>
internal static class AgentPackages
{
    /// <summary>The word that some agents have for an update.</summary>
    private const string Upgrade = "upgrade";

    /// <summary>Gets the packages, as their makers describe them.</summary>
    public static ImmutableArray<AgentPackage> All { get; } =
    [
        new(
            AgentKind.Claude,
            "Claude Code",
            "https://code.claude.com/docs/en/setup",
            "claude auth login",
            "Anthropic.ClaudeCode",
            string.Empty,
            "https://claude.ai/install.sh") { NpmName = "@anthropic-ai/claude-code", LatestPage = "https://registry.npmjs.org/@anthropic-ai/claude-code/latest" },
        new(
            AgentKind.Codex,
            "OpenAI Codex",
            "https://github.com/openai/codex",
            "codex login",
            "OpenAI.Codex",
            string.Empty,
            "https://chatgpt.com/codex/install.sh") { NpmName = "@openai/codex", LatestPage = "https://registry.npmjs.org/@openai/codex/latest" },
        new(
            AgentKind.Copilot,
            "GitHub Copilot",
            "https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/install-copilot-cli",
            "copilot login",
            "GitHub.Copilot",
            string.Empty,
            "https://gh.io/copilot-install") { NpmName = "@github/copilot", LatestPage = "https://registry.npmjs.org/@github/copilot/latest" },
        new(
            AgentKind.Grok,
            "Grok Build",
            "https://docs.grok.com/build/overview",
            "grok login",
            string.Empty,
            "https://x.ai/cli/unified/install.ps1",
            "https://x.ai/cli/unified/install.sh") { LatestPage = "https://x.ai/cli/unified/latest" },
        new(
            AgentKind.OpenCode,
            "OpenCode",
            "https://opencode.ai/docs/",
            "opencode auth login",
            string.Empty,
            string.Empty,
            "https://opencode.ai/v2/install") { LatestPage = "https://opencode.ai/update/api/latest/cli/npm", UpdateWord = Upgrade },
        new(
            AgentKind.Antigravity,
            "Google Antigravity",
            "https://antigravity.google/docs",
            "agy login",
            string.Empty,
            "https://antigravity.google/cli/install.ps1",
            "https://antigravity.google/cli/install.sh") { LatestPage = "https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/linux_amd64.json" },
        new(
            AgentKind.Muse,
            "Muse Code",
            "https://dev.meta.ai/docs/muse-code",
            "muse, then /login",
            string.Empty,
            "https://dev.meta.ai/install.ps1",
            "https://dev.meta.ai/install.sh"),
        new(
            AgentKind.Pi,
            "Pi",
            "https://pi.dev",
            "pi, then /login",
            string.Empty,
            "https://pi.dev/install.ps1",
            "https://pi.dev/install.sh") { LatestPage = "https://registry.npmjs.org/@earendil-works/pi-coding-agent/latest" },
        new(
            AgentKind.Fx,
            "fx",
            "https://fx.sh/docs/getting-started/installation",
            "fx login",
            string.Empty,
            string.Empty,
            "https://fx.sh/setup.sh") { LatestPage = "https://releases.fx.sh/latest.txt", UpdateWord = Upgrade },
        new(
            AgentKind.Kiro,
            "Kiro",
            "https://kiro.dev/docs/getting-started/installation/",
            "kiro-cli login",
            string.Empty,
            string.Empty,
            "https://cli.kiro.dev/install") { LatestPage = "https://prod.download.cli.kiro.dev/stable/latest/manifest.json" },
    ];

    /// <summary>Finds how a product is installed.</summary>
    /// <param name="kind">The product.</param>
    /// <returns>The package, or null when AgentGrid does not know one.</returns>
    internal static AgentPackage? Find(AgentKind kind)
    {
        foreach (var package in All)
        {
            if (package.Kind == kind)
            {
                return package;
            }
        }

        return null;
    }
}
