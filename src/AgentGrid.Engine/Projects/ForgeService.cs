// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Revalidates the selected node's account, origin and live inspection before applying a decision.</summary>
/// <param name="resolve">Resolves the active account and Git routing.</param>
/// <param name="adapter">Chooses a client for the validated destination.</param>
internal sealed class ForgeService(Func<string, CancellationToken, Task<ForgeTarget>> resolve, Func<ForgeTarget, IForgeAdapter> adapter)
{
    /// <summary>Explanation for an outdated confirmation.</summary>
    private const string Stale = "This review changed. Refresh and inspect it again before continuing.";

    /// <summary>Gets the node's normal command line clients.</summary>
    internal static ForgeService Default { get; } = new(
        static (root, token) => ForgeTransport.ResolveAsync(root, token),
        static target => target.GitLab ? new GitLabForge(ForgeTransport.RunAsync) : new GitHubForge(ForgeTransport.RunAsync));

    /// <summary>Handles an explicit review command in a repository.</summary>
    /// <param name="root">Validated repository root.</param>
    /// <param name="command">Requested action and reviewed evidence.</param>
    /// <param name="token">Stops external commands.</param>
    /// <returns>New evidence or the completed action.</returns>
    /// <exception cref="InvalidOperationException">The destination changed or the request is unsupported.</exception>
    internal async Task<ProjectAnswer> RunAsync(string root, ProjectCommand command, CancellationToken token)
    {
        var target = await resolve(root, token).ConfigureAwait(false);
        if (command.Action != ProjectAction.ForgeList && target != command.Forge)
        {
            throw new InvalidOperationException("The repository or signed-in account changed. Refresh before continuing.");
        }

        var client = adapter(target);
        var answer = new ProjectAnswer { Folder = root, Forge = target };
        return command.Action switch
        {
            ProjectAction.ForgeList => answer with { Changes = await client.ListAsync(target, token).ConfigureAwait(false) },
            ProjectAction.ForgeRead when command.Number > 0 => answer with { Inspection = await client.ReadAsync(target, command.Number, token).ConfigureAwait(false) },
            ProjectAction.ForgeGenerate => answer with { Publication = await ForgeBranches.GenerateAsync(root, target, command.Target, token).ConfigureAwait(false) },
            ProjectAction.ForgePublish => answer with { Text = await PublishAsync(root, client, target, command.Publication, token).ConfigureAwait(false) },
            ProjectAction.ForgeMerge or ProjectAction.ForgeCheckout => answer with { Text = await ApplyAsync(root, client, target, command, token).ConfigureAwait(false) },
            _ => throw new InvalidOperationException("Select an available review action."),
        };
    }

    /// <summary>Checks both branch tips, the change, checks and discussions.</summary>
    /// <param name="root">Project root.</param>
    /// <param name="client">Authenticated client.</param>
    /// <param name="target">Validated account.</param>
    /// <param name="command">Confirmed action.</param>
    /// <param name="token">Stops the operation.</param>
    /// <returns>The completed operation.</returns>
    /// <exception cref="InvalidOperationException">The inspection has expired or the forge blocks merging.</exception>
    private static async Task<string> ApplyAsync(string root, IForgeAdapter client, ForgeTarget target, ProjectCommand command, CancellationToken token)
    {
        var previous = command.Inspection ?? throw new InvalidOperationException(Stale);
        var current = await client.ReadAsync(target, previous.Change.Number, token).ConfigureAwait(false);
        if (current.Change != previous.Change || current.Base != previous.Base || current.Gate != previous.Gate || !current.Signals.AsSpan().SequenceEqual(previous.Signals))
        {
            throw new InvalidOperationException(Stale);
        }

        if (command.Action == ProjectAction.ForgeCheckout)
        {
            await ForgeBranches.CheckoutAsync(root, target, current.Change, token).ConfigureAwait(false);
            return $"Checked out {current.Change.Branch}.";
        }

        RequireMerge(current, command.Target);
        await GitPublication.VerifyAsync(root, current.Base, current.Change.Head, token).ConfigureAwait(false);
        await client.MergeAsync(target, current, command.Target, token).ConfigureAwait(false);
        return $"Merged #{current.Change.Number} into {current.Change.Target}.";
    }

    /// <summary>Rejects unsafe or incomplete merge requests independently of the UI.</summary>
    /// <param name="review">Current server state.</param>
    /// <param name="method">Reviewed strategy.</param>
    /// <exception cref="InvalidOperationException">The change cannot merge.</exception>
    private static void RequireMerge(ForgeReview review, string method)
    {
        if (review.Gate.Length != 0)
        {
            throw new InvalidOperationException(review.Gate);
        }

        if (review.Change.Draft || review.Change.Fork || review.Change.Head.Length == 0 || review.Base.Length == 0 || method is not ("merge" or "squash" or "rebase"))
        {
            throw new InvalidOperationException("The branch, review state or merge strategy does not permit this merge.");
        }

        if (Array.Exists(review.Signals, static item => item.Failed && item.State != "optional"))
        {
            throw new InvalidOperationException("Resolve the outstanding review findings first.");
        }
    }

    /// <summary>Pushes only the reviewed commit and then requests its publication.</summary>
    /// <param name="root">Local checkout.</param>
    /// <param name="client">Validated client.</param>
    /// <param name="target">Selected account.</param>
    /// <param name="draft">User-edited publication.</param>
    /// <param name="token">Stops the operation.</param>
    /// <returns>Published change URL.</returns>
    /// <exception cref="InvalidOperationException">The preview is incomplete or the second operation failed.</exception>
    private async Task<string> PublishAsync(string root, IForgeAdapter client, ForgeTarget target, ForgeDraft? draft, CancellationToken token)
    {
        const int titleLimit = 240;
        const int bodyLimit = 12_000;
        if (draft is null || string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Length > titleLimit || draft.Body.Length > bodyLimit)
        {
            throw new InvalidOperationException("Generate a preview with a title up to 240 characters and details up to 12,000 characters.");
        }

        GitAttribution.Validate(draft.Title);
        GitAttribution.Validate(draft.Body);
        await ForgeBranches.PushAsync(root, target, draft, token).ConfigureAwait(false);
        try
        {
            if (await resolve(root, token).ConfigureAwait(false) != target)
            {
                throw new InvalidOperationException(Stale);
            }

            return await client.PublishAsync(target, draft.Branch, draft.Head, draft.Target, draft.Title, draft.Body, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new InvalidOperationException($"The branch was pushed. Refresh to check whether a request opened before retrying. {error.Message}", error);
        }
    }
}
