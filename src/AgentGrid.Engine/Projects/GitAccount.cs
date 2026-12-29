// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Mail;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>The human account used for publication commits.</summary>
/// <param name="Name">The account name.</param>
/// <param name="Email">The account's commit email.</param>
internal sealed record GitAccount(string Name, string Email)
{
    /// <summary>Exact provider and automation account names.</summary>
    private static readonly HashSet<string> _providers =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "agentgrid", "copilot", "codex", "openai", "anthropic", "claude", "chatgpt", "dependabot", "github-actions", "renovate", "gemini", "deepseek", "cursor", "windsurf", "aider",
    ];

    /// <summary>Resolves a signed-in forge identity or explicit local Git identity.</summary>
    /// <param name="root">The repository checkout.</param>
    /// <param name="token">Stops account inspection.</param>
    /// <returns>The validated publication identity.</returns>
    /// <exception cref="InvalidOperationException">No explicit human identity is configured.</exception>
    internal static async Task<GitAccount> ResolveAsync(string root, CancellationToken token)
    {
        var remotes = await Git.ReadAsync(root, ["remote"], token).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(remotes))
        {
            var destination = await ForgeTransport.DestinationAsync(root, token).ConfigureAwait(false);
            if (!IsLocal(destination))
            {
                return await ForgeTransport.ResolveAccountAsync(root, token).ConfigureAwait(false);
            }
        }

        var name = await Git.RunAsync(root, ["config", "--get", "user.name"], token).ConfigureAwait(false);
        var email = await Git.RunAsync(root, ["config", "--get", "user.email"], token).ConfigureAwait(false);
        if (!name.IsSuccess || !email.IsSuccess)
        {
            throw new InvalidOperationException("Configure an explicit human Git user.name and user.email before publishing.");
        }

        return Validate(new(name.Output.TrimEnd('\r', '\n'), email.Output.TrimEnd('\r', '\n')));
    }

    /// <summary>Requires a single human identity without attribution or header injection.</summary>
    /// <param name="account">The proposed identity.</param>
    /// <returns>The validated identity.</returns>
    /// <exception cref="InvalidOperationException">The identity is invalid or belongs to automation.</exception>
    internal static GitAccount Validate(GitAccount account)
    {
        var name = account.Name.Normalize(NormalizationForm.FormKC);
        var email = account.Email.Normalize(NormalizationForm.FormKC);
        var combined = $"{name} {email}";
        if (!ValidName(name) || !ValidEmail(email) || HasUnsafeCharacters(combined) || IsAutomation(name, email))
        {
            throw new InvalidOperationException("Choose a human signed-in account with a valid commit identity before publishing.");
        }

        GitAttribution.Validate(combined);
        return account;
    }

    /// <summary>Checks the bounded display name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether the name is a literal identity.</returns>
    private static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && name == name.Trim()
        && !name.Contains('<', StringComparison.Ordinal) && !name.Contains('>', StringComparison.Ordinal);

    /// <summary>Checks a bare email address.</summary>
    /// <param name="email">The email.</param>
    /// <returns>Whether it is a bounded bare address.</returns>
    private static bool ValidEmail(string email) =>
        email.Length <= 320 && email == email.Trim() && MailAddress.TryCreate(email, out var address) && address.Address == email;

    /// <summary>Rejects control and invisible formatting characters.</summary>
    /// <param name="text">The identity text.</param>
    /// <returns>Whether unsafe characters are present.</returns>
    private static bool HasUnsafeCharacters(string text)
    {
        foreach (var character in text)
        {
            if (char.IsControl(character) || char.GetUnicodeCategory(character) == System.Globalization.UnicodeCategory.Format)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks exact provider identities without matching ordinary human surnames.</summary>
    /// <param name="name">The account name.</param>
    /// <param name="email">The account email.</param>
    /// <returns>Whether the identity is known automation.</returns>
    private static bool IsAutomation(string name, string email)
    {
        if (_providers.Contains(name) || name.Contains("[bot]", StringComparison.OrdinalIgnoreCase) || email.Contains("[bot]", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var separator = email.LastIndexOf('@');
        var domain = email[(separator + 1)..];
        return domain.Equals("openai.com", StringComparison.OrdinalIgnoreCase)
            || domain.Equals("anthropic.com", StringComparison.OrdinalIgnoreCase)
            || _providers.Contains(email[..separator]);
    }

    /// <summary>Recognizes filesystem remotes without accepting network protocols or SCP addresses.</summary>
    /// <param name="destination">The literal origin address.</param>
    /// <returns>Whether the destination is a filesystem address.</returns>
    private static bool IsLocal(string destination) =>
        !string.IsNullOrWhiteSpace(destination)
        && (Path.IsPathRooted(destination)
            || (Uri.TryCreate(destination, UriKind.Absolute, out var uri) && uri.IsFile)
            || (!destination.Contains(':', StringComparison.Ordinal) && !destination.StartsWith("//", StringComparison.Ordinal)));
}
