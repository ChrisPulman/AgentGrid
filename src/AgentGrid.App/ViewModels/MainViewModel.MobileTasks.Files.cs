// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Mobile;

namespace AgentGrid.App.ViewModels;

/// <summary>Reads changed project files through the authenticated workspace service.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Rejects rooted and unbounded paths before inspecting components.</summary>
    /// <param name="path">The supplied path.</param>
    /// <returns>Whether a relative path can be inspected.</returns>
    private static bool HasMobilePathPrefix(string path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length <= 1024 && path[0] is not ('/' or '\\') && !path.Contains(':', StringComparison.Ordinal);

    /// <summary>Allows only a changed, relative, non-traversing project path.</summary>
    /// <param name="path">The supplied path.</param>
    /// <returns>Whether its syntax is bounded to the workspace.</returns>
    private static bool IsMobilePath(string path)
    {
        if (!HasMobilePathPrefix(path))
        {
            return false;
        }

        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part is "" or "." or ".." || part.Contains('\0'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads a task snapshot and its changed-file list.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="review">Whether changed-file review was granted.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The snapshot.</returns>
    private async Task<MobileReply> MobileDetailAsync(ThreadViewModel thread, bool review, CancellationToken token)
    {
        // Complete the asynchronous read before taking a single dispatcher snapshot of the questions and their consent revision.
        var files = review ? await MobileFilesAsync(thread, token) : [];
        var questions = new List<MobileQuestion>();
        if (FirstMobileApproval(thread) is { } approval)
        {
            foreach (var question in approval.Questions)
            {
                var options = new List<string>();
                foreach (var option in question.Options)
                {
                    options.Add(option.Label);
                }

                questions.Add(new(question.Subject, question.Text, question.IsPermission, [.. options]));
            }
        }

        return new() { Detail = new(MobileSummary(thread), thread.Main.GetAnswer(), MobileRevision(thread), [.. questions], files) };
    }

    /// <summary>Reads a changed-file allowlist from the task's own workspace.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The safe relative file names.</returns>
    private async Task<string[]> MobileFilesAsync(ThreadViewModel thread, CancellationToken token)
    {
        var answer = await MobileProjectAsync(thread, ProjectAction.Read, string.Empty, token);
        var files = new List<string>();
        if (answer.Problem.Length == 0 && answer.State is { } state)
        {
            foreach (var file in state.Files)
            {
                if (IsMobilePath(file.Path))
                {
                    files.Add(file.Path);
                }
            }
        }

        return [.. files];
    }

    /// <summary>Reads only an explicitly listed changed file.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="request">The path and read action.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The safe read result.</returns>
    private async Task<MobileReply> MobileFileAsync(ThreadViewModel thread, MobileRequest request, CancellationToken token)
    {
        if (!IsMobilePath(request.Path))
        {
            return new() { Error = "Choose a changed file from this task." };
        }

        var files = await MobileFilesAsync(thread, token);
        if (Array.IndexOf(files, request.Path) < 0)
        {
            return new() { Error = "Choose a changed file from this task." };
        }

        var answer = await MobileProjectAsync(thread, ProjectAction.ReadReference, request.Path, token);
        if (request.Action == "diff" && answer.Problem.Length == 0)
        {
            answer = await MobileProjectAsync(thread, ProjectAction.ShowChanges, request.Path, token);
        }

        return answer.Problem.Length == 0 ? new() { Text = answer.Text } : new() { Error = "File unavailable. Refresh and try again." };
    }

    /// <summary>Uses the task's project folder and connected host exclusively.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="action">The read operation.</param>
    /// <param name="path">The validated relative path.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The workspace result.</returns>
    private async Task<ProjectAnswer> MobileProjectAsync(ThreadViewModel thread, ProjectAction action, string path, CancellationToken token)
    {
        var folder = thread.Project?.FindFolder(thread.HostId);
        if (string.IsNullOrEmpty(folder) || FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            return new() { Problem = "Workspace unavailable." };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(_browserDiffTimeout);
        return await HostCalls.RunProjectAsync(host.Link, new(action, folder) { Name = path, Paths = path.Length == 0 ? [] : [path] }, timeout.Token);
    }
}
