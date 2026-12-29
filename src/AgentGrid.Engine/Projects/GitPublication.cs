// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Projects;

/// <summary>Scopes account and hook settings to child processes. Repository and user configuration stay untouched.</summary>
internal static class GitPublication
{
    /// <summary>Git configuration inherited by nested Git commands.</summary>
    private const string Count = "GIT_CONFIG_COUNT";

    /// <summary>One private set of hook dispatchers per process.</summary>
    private static readonly Lazy<string> _directory = new(CreateHooks);

    /// <summary>Locks a managed operation to the verified account.</summary>
    /// <param name="start">Unstarted Git operation.</param>
    /// <param name="root">User repository.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Completion of the identity check.</returns>
    internal static async Task ConfigureAsync(ProcessStartInfo start, string root, CancellationToken token) =>
        Apply(start, await GitAccount.ResolveAsync(root, token).ConfigureAwait(false));

    /// <summary>Allows work to proceed if Git is unavailable, with publication disabled.</summary>
    /// <param name="agent">Local provider.</param>
    /// <param name="root">Task directory.</param>
    /// <param name="token">Turn lifetime.</param>
    /// <returns>Private runtime specification.</returns>
    internal static async Task<AgentSpec> PrepareAsync(AgentSpec agent, string root, CancellationToken token)
    {
        try
        {
            var account = await GitAccount.ResolveAsync(root, token).ConfigureAwait(false);
            return agent with { PublicationAccount = account };
        }
        catch (InvalidOperationException)
        {
            return agent with { PublicationAccount = null };
        }
    }

    /// <summary>Validates all commits in a reviewed range, including those outside the summary preview.</summary>
    /// <param name="root">Checkout.</param>
    /// <param name="basis">Reviewed base object.</param>
    /// <param name="head">Reviewed source object.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Completion of the check.</returns>
    /// <exception cref="InvalidOperationException">Publication cannot be verified or safely configured.</exception>
    internal static async Task VerifyAsync(string root, string basis, string head, CancellationToken token)
    {
        var account = await GitAccount.ResolveAsync(root, token).ConfigureAwait(false);
        var output = await Git.ReadAsync(
            root,
            ["--no-replace-objects", "log", "-z", "--no-notes", "--format=%an%x00%ae%x00%cn%x00%ce%x00%B", "--end-of-options", $"{basis}..{head}", "--"],
            token).ConfigureAwait(false);
        var fields = output.Split('\0');
        const int width = 5;
        const int committer = 2;
        const int email = 3;
        const int message = 4;
        if (fields.Length <= width || fields.Length % width != 1 || fields[^1].Length != 0)
        {
            throw new InvalidOperationException("Fetch the reviewed commits before publishing. The complete commit range could not be verified.");
        }

        for (var i = 0; i < fields.Length - 1; i += width)
        {
            if (fields[i] != account.Name || fields[i + 1] != account.Email || fields[i + committer] != account.Name || fields[i + email] != account.Email)
            {
                throw new InvalidOperationException("Publication stopped. All outgoing authors and committers must match the signed-in account.");
            }

            GitAttribution.ValidateCommit(fields[i + message], account);
        }
    }

    /// <summary>Protects local commits and pushes, including ordinary Git invocations by child processes.</summary>
    /// <param name="start">Unstarted process.</param>
    /// <param name="account">Verified identity, or null to deny publication.</param>
    /// <exception cref="InvalidOperationException">Publication cannot be verified or safely configured.</exception>
    internal static void Apply(ProcessStartInfo start, GitAccount? account)
    {
        var environment = start.Environment;
        foreach (var role in new[] { "GIT_AUTHOR_", "GIT_COMMITTER_" })
        {
            environment[$"{role}NAME"] = account?.Name ?? string.Empty;
            environment[$"{role}EMAIL"] = account?.Email ?? string.Empty;
        }

        environment["AGENTGRID_GIT_IDENT"] = account is null ? string.Empty : $"{account.Name} <{account.Email}>";
        var existing = environment.TryGetValue(Count, out var count) ? count : "0";
        if (!ushort.TryParse(existing, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            throw new InvalidOperationException("Cannot apply the AgentGrid Git publication policy to an invalid Git configuration.");
        }

        environment["AGENTGRID_CONFIG_BASE"] = existing;
        environment[$"GIT_CONFIG_KEY_{index}"] = "core.hooksPath";
        environment[$"GIT_CONFIG_VALUE_{index}"] = _directory.Value;
        environment[Count] = (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Materializes a private, process-only hook dispatcher, including pass-through hooks.</summary>
    /// <returns>Absolute directory understood by Git.</returns>
    /// <exception cref="InvalidOperationException">Publication cannot be verified or safely configured.</exception>
    private static string CreateHooks()
    {
        using var stream = typeof(GitPublication).Assembly.GetManifestResourceStream("AgentGrid.PublicationHook")
            ?? throw new InvalidOperationException("Missing Git publication policy.");
        using var reader = new StreamReader(stream);
        var script = reader.ReadToEnd().ReplaceLineEndings("\n");
        var folder = Directory.CreateTempSubdirectory("agentgrid-git-");
        string[] names =
        [
            "prepare-commit-msg", "commit-msg", "pre-push", "applypatch-msg", "pre-applypatch", "post-applypatch", "pre-commit", "pre-merge-commit", "post-commit",
            "pre-rebase", "post-checkout", "post-merge", "post-rewrite", "pre-auto-gc", "reference-transaction", "proc-receive", "pre-receive", "update", "post-receive",
            "post-update", "push-to-checkout", "sendemail-validate", "p4-changelist", "p4-prepare-changelist", "p4-post-changelist", "p4-pre-submit", "post-index-change",
        ];
        foreach (var name in names)
        {
            var path = Path.Combine(folder.FullName, name);
            File.WriteAllText(path, script);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
        }

        return folder.FullName.Replace('\\', '/');
    }
}
