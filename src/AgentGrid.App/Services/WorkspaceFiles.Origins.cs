// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Records explicit editor replacements only when local attribution collection is enabled.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>Bounds attribution publication after a successful file replacement.</summary>
    private static readonly TimeSpan _originTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Captures raw Git blob identities before publishing a human editor save.</summary>
    /// <param name="root">The selected project directory.</param>
    /// <param name="path">The existing validated file.</param>
    /// <param name="temporary">The prepared replacement.</param>
    /// <param name="token">Stops preparation before saving.</param>
    /// <returns>The optional checkout and exact byte evidence.</returns>
    private static async Task<(string Root, OriginEvent Event)?> PrepareOriginAsync(string root, string path, string temporary, CancellationToken token)
    {
        try
        {
            var repository = await Repository.FindRootAsync(root, token).ConfigureAwait(false);
            if (repository.Length == 0 || !await OriginStore.EnabledAsync(repository, token).ConfigureAwait(false))
            {
                return null;
            }

            var before = await Git.ReadAsync(repository, ["hash-object", "--no-filters", "--", path], token).ConfigureAwait(false);
            var after = await Git.ReadAsync(repository, ["hash-object", "--no-filters", "--", temporary], token).ConfigureAwait(false);
            if (before == after)
            {
                return null;
            }

            var head = await Git.ReadAsync(repository, ["rev-parse", "--verify", "HEAD"], token).ConfigureAwait(false);
            var relative = Path.GetRelativePath(repository, path).Replace(Path.DirectorySeparatorChar, '/');
            return (repository, new(relative, before, after, head, Guid.Empty, Guid.Empty, string.Empty, false, TimeProvider.System.GetUtcNow()));
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceWarning("Editor attribution could not be prepared. {0}", exception.Message);
            return null;
        }
    }

    /// <summary>Appends evidence only after the editor atomically replaced its target.</summary>
    /// <param name="origin">The prepared evidence, or none when disabled or unchanged.</param>
    /// <returns>The bounded publication attempt.</returns>
    private static async Task PublishOriginAsync((string Root, OriginEvent Event)? origin)
    {
        if (origin is not { } capture)
        {
            return;
        }

        using var source = new CancellationTokenSource(_originTimeout);
        try
        {
            await OriginStore.AppendAsync(capture.Root, [capture.Event], source.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            Trace.TraceWarning("The file was saved, but editor attribution could not be recorded. {0}", exception.Message);
        }
    }
}
