// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Connects the consented browser capability to existing task commands.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Weakly tracks connection generations without retaining disposed hosts.</summary>
    private static readonly ConditionalWeakTable<HostViewModel, BrowserConnectionRevision> _browserConnections = new();

    /// <summary>The timeout for reading a remote project diff.</summary>
    private static readonly TimeSpan _browserDiffTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The optional companion, created without starting any listener.</summary>
    private BrowserSharingViewModel? _browser;

    /// <summary>Gets the explicitly enabled browser companion.</summary>
    public BrowserSharingViewModel Browser => _browser ??= new(() => Selected, ReadBrowserAsync, BrowserRevision, ApplyBrowserAsync)
    {
        Guests = new(() => Selected, Threads.Contains, DeliverGuestAsync),
    };

    /// <summary>Creates the profile-scoped owner browser for this desktop.</summary>
    /// <returns>The new browser controller.</returns>
    internal WorkspaceBrowserViewModel CreateWorkspaceBrowser() =>
        new(_store.Folder) { ControlNodes = OnlineNodes() };

    /// <summary>Snapshots the online endpoints for explicit grants.</summary>
    /// <returns>Display names and pinned connections.</returns>
    internal Dictionary<string, NodeEndpoint> OnlineNodes()
    {
        const int prefix = 8;
        var nodes = new Dictionary<string, NodeEndpoint>();
        foreach (var host in Hosts)
        {
            if (host.IsOnline)
            {
                nodes.Add($"{host.Name} · {host.Saved.Id.ToString("N")[..prefix]}", host.Saved.ToEndpoint());
            }
        }

        return nodes;
    }

    /// <summary>Validates every required answer before changing any desktop state.</summary>
    /// <param name="approval">The pending request.</param>
    /// <param name="fields">The answer form.</param>
    /// <returns>Whether all answers are complete and bounded.</returns>
    private static bool HasBrowserAnswers(ApprovalViewModel approval, Dictionary<string, string> fields)
    {
        for (var index = 0; index < approval.Questions.Length; index++)
        {
            if (!approval.Questions[index].IsPermission
                && (!fields.TryGetValue($"answer{index}", out var answer) || string.IsNullOrWhiteSpace(answer) || answer.Length > BrowserTaskMarkup.MaxAnswer))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Replaces local draft choices only after the displayed revision has been validated.</summary>
    /// <param name="approval">The pending request.</param>
    /// <param name="fields">The answer form.</param>
    /// <param name="allowed">Whether the request is accepted.</param>
    private static void SetBrowserAnswers(ApprovalViewModel approval, Dictionary<string, string> fields, bool allowed)
    {
        for (var index = 0; index < approval.Questions.Length; index++)
        {
            var question = approval.Questions[index];
            if (allowed && !question.IsPermission)
            {
                foreach (var option in question.Options)
                {
                    option.IsChosen = false;
                }

                question.Own = fields[$"answer{index}"];
            }

            question.Decide(allowed);
        }
    }

    /// <summary>Includes the connection generation in the displayed task revision.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <returns>The current revision.</returns>
    private string BrowserRevision(ThreadViewModel thread)
    {
        var connection = FindHost(thread.HostId) is { } host ? _browserConnections.GetValue(host, static source => new(source)).Value : -1;
        return $"{BrowserTaskMarkup.Revision(thread)}/{connection}";
    }

    /// <summary>Reads only the consented task and its project.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="steering">Whether steering was granted.</param>
    /// <param name="stopping">Whether stopping was granted.</param>
    /// <param name="answering">Whether answering was granted.</param>
    /// <returns>The safe markup.</returns>
    private async Task<string> ReadBrowserAsync(ThreadViewModel thread, bool steering, bool stopping, bool answering) =>
        BrowserTaskMarkup.Render(thread, await ReadBrowserDiffAsync(thread), steering, stopping, answering);

    /// <summary>Reads the diff through the same authenticated node channel as the desktop.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <returns>The project diff or recovery message.</returns>
    private async Task<string> ReadBrowserDiffAsync(ThreadViewModel thread)
    {
        var path = thread.Project?.FindFolder(thread.HostId);
        if (string.IsNullOrEmpty(path) || FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            return "No project diff is available.";
        }

        try
        {
            using var timeout = new CancellationTokenSource(_browserDiffTimeout);
            var answer = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.ShowChanges, path), timeout.Token);
            return answer.Problem.Length > 0 ? answer.Problem : answer.Text;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException)
        {
            return "Diff unavailable. Reconnect and refresh.";
        }
    }

    /// <summary>Uses existing task commands after the companion checks its grant and ticket.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <param name="fields">The bounded command form.</param>
    /// <returns>Whether the node accepted the command for delivery.</returns>
    private async Task<bool> ApplyBrowserAsync(ThreadViewModel thread, Dictionary<string, string> fields)
    {
        if (FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            return false;
        }

        switch (fields["action"])
        {
            case "stop":
                {
                    host.Link.CancelRun(thread.TaskId);
                    return true;
                }

            case "steer":
                {
                    if (IsSending || !fields.TryGetValue("text", out var text) || string.IsNullOrWhiteSpace(text) || text.Length > BrowserTaskMarkup.MaxMessage)
                    {
                        return false;
                    }

                    return await TellAsync(thread, text, [], includeAnswers: false);
                }

            case "allow" or "deny":
                {
                    return AnswerBrowser(thread, fields);
                }

            default:
                return false;
        }
    }

    /// <summary>Finds only an outstanding approval on the consented task.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <param name="fields">The bounded answer form.</param>
    /// <returns>Whether it was sent.</returns>
    private bool AnswerBrowser(ThreadViewModel thread, Dictionary<string, string> fields)
    {
        if (!fields.TryGetValue("approval", out var key))
        {
            return false;
        }

        foreach (var approval in thread.Approvals)
        {
            if (approval.IsSent || $"{approval.Lane.Key.RunId}/{approval.Number}" != key)
            {
                continue;
            }

            var allowed = fields["action"] == "allow";
            if (allowed && !HasBrowserAnswers(approval, fields))
            {
                return false;
            }

            SetBrowserAnswers(approval, fields, allowed);
            approval.IsSent = true;
            Answer(thread, approval);
            return true;
        }

        return false;
    }
}
