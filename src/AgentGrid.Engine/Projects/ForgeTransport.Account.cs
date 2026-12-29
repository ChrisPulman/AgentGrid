// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Resolves publication identity from the active authenticated CLI account.</summary>
internal static partial class ForgeTransport
{
    /// <summary>Reads the authenticated account from the explicitly selected forge.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="token">Stops inspection.</param>
    /// <param name="call">Optional isolated API runner.</param>
    /// <returns>The canonical human commit identity.</returns>
    internal static async Task<GitAccount> ResolveAccountAsync(string root, CancellationToken token, ForgeCall? call = null)
    {
        var target = Parse(await DestinationAsync(root, token).ConfigureAwait(false));
        var json = await (call ?? RawAsync)(target, ["api", HostOption, target.Host, "user"], token).ConfigureAwait(false);
        return ReadPublicationAccount(target, json);
    }

    /// <summary>Uses canonical account fields and refuses missing or bot identities.</summary>
    /// <param name="target">The validated destination.</param>
    /// <param name="json">The account API response.</param>
    /// <returns>The commit identity.</returns>
    /// <exception cref="InvalidOperationException">The account is invalid or belongs to automation.</exception>
    internal static GitAccount ReadPublicationAccount(ForgeTarget target, string json)
    {
        var login = ReadAccount(target, json);
        try
        {
            using var document = JsonDocument.Parse(json);
            var user = document.RootElement;
            if (IsBotAccount(user) || !ValidLogin(login))
            {
                throw new InvalidOperationException("Choose a human forge account before publishing.");
            }

            var gitLabEmail = user.TryGetProperty("commit_email", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
            var email = target.GitLab ? gitLabEmail : GitHubCommitEmail(user, login);
            return GitAccount.Validate(new(login, email));
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Sign in to the forge CLI with a valid human account before publishing.");
        }
    }

    /// <summary>Checks explicit forge automation flags.</summary>
    /// <param name="user">The API account.</param>
    /// <returns>Whether the account is marked as automation.</returns>
    private static bool IsBotAccount(JsonElement user) =>
        (user.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && string.Equals(type.GetString(), "Bot", StringComparison.OrdinalIgnoreCase))
        || (user.TryGetProperty("bot", out var bot) && bot.ValueKind == JsonValueKind.True);

    /// <summary>Checks literal forge login characters.</summary>
    /// <param name="login">The API login.</param>
    /// <returns>Whether the login is suitable for a commit address.</returns>
    private static bool ValidLogin(string login)
    {
        foreach (var character in login)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds the canonical private GitHub commit address.</summary>
    /// <param name="user">The API account.</param>
    /// <param name="login">The API login.</param>
    /// <returns>The canonical private email.</returns>
    /// <exception cref="InvalidOperationException">The account has no valid numeric identity.</exception>
    private static string GitHubCommitEmail(JsonElement user, string login)
    {
        if (!user.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var number) || number <= 0)
        {
            throw new InvalidOperationException("The signed-in GitHub account has no valid canonical identity.");
        }

        return $"{number.ToString(System.Globalization.CultureInfo.InvariantCulture)}+{login}@users.noreply.github.com";
    }
}
