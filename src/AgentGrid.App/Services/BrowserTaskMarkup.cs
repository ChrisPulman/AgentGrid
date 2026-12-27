// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Services;

/// <summary>Builds escaped snapshots without accepting browser paths or executable markup.</summary>
internal static class BrowserTaskMarkup
{
    /// <summary>The largest steering message.</summary>
    internal const int MaxMessage = 8000;

    /// <summary>The largest individual answer.</summary>
    internal const int MaxAnswer = 4000;

    /// <summary>Distinguishes fresh approval objects even when a host restarts message numbering.</summary>
    private static readonly ConditionalWeakTable<ApprovalViewModel, string> _identities = new();

    /// <summary>Builds a revision that changes with the task, leader, log and local approval decisions.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <returns>The unambiguous in-memory revision.</returns>
    internal static string Revision(ThreadViewModel thread)
    {
        var text = new StringBuilder($"{thread.TaskId}/{thread.HostId}/{thread.Epoch}/{thread.LogId}/{thread.StateText}/");
        foreach (var approval in thread.Approvals)
        {
            var identity = _identities.GetValue(approval, static _ => Guid.NewGuid().ToString("N"));
            _ = text.Append($"{approval.Lane.Key.RunId}/{approval.Number}/{identity}/{approval.IsSent}/");
            foreach (var question in approval.Questions)
            {
                _ = text.Append($"{question.IsAnswered}/{question.IsAllowed}/{question.Own?.Length}/{question.Own}/");
                foreach (var option in question.Options)
                {
                    _ = text.Append(option.IsChosen);
                }
            }
        }

        return text.ToString();
    }

    /// <summary>Renders a small-screen task snapshot and only its permitted forms.</summary>
    /// <param name="thread">The scoped task.</param>
    /// <param name="diff">Its project diff or availability message.</param>
    /// <param name="steering">Whether steering is permitted.</param>
    /// <param name="stopping">Whether stopping is permitted.</param>
    /// <param name="answering">Whether decisions are permitted.</param>
    /// <returns>The escaped markup.</returns>
    internal static string Render(ThreadViewModel thread, string diff, bool steering, bool stopping, bool answering)
    {
        var html = new StringBuilder($"<h2>{Escape(thread.Title)}</h2><p>{Escape(thread.StateText)}</p><pre>{Escape(thread.Main.GetAnswer())}</pre>");
        _ = html.Append($"<h2>Project diff</h2><pre>{Escape(diff)}</pre>");
        if (!thread.IsActive)
        {
            return html.ToString();
        }

        if (steering)
        {
            var contents = $"<label for=\"message\">Steering message</label><textarea id=\"message\" name=\"text\" maxlength=\"{MaxMessage}\" required></textarea>";
            _ = html.Append(Form("steer", "Send steering message", contents));
        }

        if (stopping)
        {
            _ = html.Append(Form("stop", "Stop shared task"));
        }

        AppendApprovals(html, thread, answering);
        return html.ToString();
    }

    /// <summary>Escapes all external content before inserting it into markup.</summary>
    /// <param name="text">The external content.</param>
    /// <returns>The safe text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Escape(string text) => WebUtility.HtmlEncode(text);

    /// <summary>Builds a command form with no browser-selected task or path.</summary>
    /// <param name="action">The fixed action.</param>
    /// <param name="title">The fixed button title.</param>
    /// <param name="contents">Previously escaped fields.</param>
    /// <returns>The form.</returns>
    private static string Form(string action, string title, string contents = "") =>
        $"<form><input type=\"hidden\" name=\"action\" value=\"{action}\">{contents}<button>{title}</button></form>";

    /// <summary>Shows pending requests even in read-only sessions.</summary>
    /// <param name="html">The snapshot.</param>
    /// <param name="thread">The scoped task.</param>
    /// <param name="answering">Whether forms are permitted.</param>
    private static void AppendApprovals(StringBuilder html, ThreadViewModel thread, bool answering)
    {
        foreach (var approval in thread.Approvals)
        {
            if (approval.IsSent)
            {
                continue;
            }

            var key = $"{approval.Lane.Key.RunId}/{approval.Number}";
            var fields = new StringBuilder($"<input type=\"hidden\" name=\"approval\" value=\"{key}\">");
            _ = fields.Append($"<h3>{Escape(approval.Title)}</h3><p>{Escape(approval.Detail)}</p>");
            for (var index = 0; index < approval.Questions.Length; index++)
            {
                AppendQuestion(fields, approval, index, answering);
            }

            _ = html.Append(answering ? Form("allow", "Send answers or allow", fields.ToString()) : fields.ToString());
            if (answering)
            {
                _ = html.Append(Form("deny", "Refuse this request", $"<input type=\"hidden\" name=\"approval\" value=\"{key}\">"));
            }
        }
    }

    /// <summary>Provides accessible unique labels for each requested answer.</summary>
    /// <param name="fields">The request form.</param>
    /// <param name="approval">The request.</param>
    /// <param name="index">The question.</param>
    /// <param name="answering">Whether an input is permitted.</param>
    private static void AppendQuestion(StringBuilder fields, ApprovalViewModel approval, int index, bool answering)
    {
        var question = approval.Questions[index];
        var inputId = $"q{approval.Lane.Key.RunId:N}-{approval.Number}-{index}";
        _ = fields.Append($"<p>{Escape(question.Subject)}</p><p>{Escape(question.Text)}</p>");
        if (!answering || question.IsPermission)
        {
            return;
        }

        var options = new List<string>();
        foreach (var option in question.Options)
        {
            options.Add(option.Label);
        }

        _ = fields.Append($"<p>{Escape(string.Join(" / ", options))}</p><label for=\"{inputId}\">Your answer</label>");
        _ = fields.Append($"<textarea id=\"{inputId}\" name=\"answer{index}\" maxlength=\"{MaxAnswer}\" required></textarea>");
    }
}
