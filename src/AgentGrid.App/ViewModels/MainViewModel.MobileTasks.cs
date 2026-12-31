// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Mobile;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes paired mobile requests through the existing desktop task commands.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Lists retained conversations without exposing prompts or paths.</summary>
    /// <returns>The task summaries.</returns>
    internal MobileTask[] MobileTasks()
    {
        var tasks = new MobileTask[Threads.Count];
        for (var index = 0; index < tasks.Length; index++)
        {
            tasks[index] = MobileSummary(Threads[index]);
        }

        return tasks;
    }

    /// <summary>Handles a request on the desktop dispatcher.</summary>
    /// <param name="device">The current paired-device grants.</param>
    /// <param name="request">The bounded request.</param>
    /// <param name="token">Cancels remote reads.</param>
    /// <returns>A safe reply.</returns>
    internal async Task<MobileReply> HandleMobileAsync(MobileDevice device, MobileRequest request, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (request.Action == "list")
            {
                return new() { Tasks = MobileTasks() };
            }

            var thread = FindMobileTask(request.TaskId);
            return thread is null ? new() { Error = "Task unavailable. Refresh the task list." } : request.Action switch
            {
                "task" => await MobileDetailAsync(thread, device.MayReview && !request.SkipFiles, token),
                "file" or "diff" when device.MayReview => await MobileFileAsync(thread, request, token),
                "answer" when device.MayAnswer => AnswerMobile(thread, request),
                "queue" when device.MayQueue => QueueMobile(thread, request),
                "steer" when device.MayQueue => await SteerMobileAsync(thread, request),
                _ => new() { Error = "This action is not permitted." },
            };
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            return new() { Error = "Request unavailable. Reconnect and refresh." };
        }
    }

    /// <summary>Bounds one supplied answer before changing any approval drafts.</summary>
    /// <param name="answer">The supplied answer.</param>
    /// <returns>Whether the answer is present and bounded.</returns>
    private static bool IsMobileAnswer(string? answer) => answer is not null && answer.Length <= BrowserTaskMarkup.MaxAnswer;

    /// <summary>Builds the public task summary.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The summary.</returns>
    private static MobileTask MobileSummary(ThreadViewModel thread) =>
        new(thread.TaskId, thread.Title, thread.StateText, thread.IsActive, FirstMobileApproval(thread) is not null);

    /// <summary>Finds the first unresolved request in display order.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The request, if any.</returns>
    private static ApprovalViewModel? FirstMobileApproval(ThreadViewModel thread)
    {
        foreach (var approval in thread.Approvals)
        {
            if (!approval.IsSent)
            {
                return approval;
            }
        }

        return null;
    }

    /// <summary>Finds exactly the currently listed task.</summary>
    /// <param name="id">The task identifier.</param>
    /// <returns>The retained conversation.</returns>
    private ThreadViewModel? FindMobileTask(Guid id)
    {
        foreach (var thread in Threads)
        {
            if (thread.TaskId == id)
            {
                return thread;
            }
        }

        return null;
    }

    /// <summary>Hashes the complete server revision instead of returning draft answer text.</summary>
    /// <param name="thread">The task.</param>
    /// <returns>The opaque revision.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string MobileRevision(ThreadViewModel thread) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(BrowserRevision(thread))));

    /// <summary>Validates all fields before sending the first pending approval.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="request">The answer.</param>
    /// <returns>The delivery result.</returns>
    private MobileReply AnswerMobile(ThreadViewModel thread, MobileRequest request)
    {
        var approval = FirstMobileApproval(thread);
        if (!thread.IsActive || FindHost(thread.HostId) is not { IsOnline: true } || approval is null || request.Revision != MobileRevision(thread))
        {
            return new() { Error = "The question changed or the host is offline. Refresh before answering." };
        }

        if (request.Answers.Length != approval.Questions.Length)
        {
            return new() { Error = "Answer every displayed question." };
        }

        var fields = new Dictionary<string, string> { ["action"] = request.Allow ? "allow" : "deny", ["approval"] = $"{approval.Lane.Key.RunId}/{approval.Number}" };
        for (var index = 0; index < request.Answers.Length; index++)
        {
            if (!IsMobileAnswer(request.Answers[index]))
            {
                return new() { Error = "An answer is invalid or too long." };
            }

            fields[$"answer{index}"] = request.Answers[index];
        }

        return AnswerBrowser(thread, fields) ? new() : new() { Error = "Answer every displayed question." };
    }

    /// <summary>Steers the live orchestrator or immediately starts a completed conversation's next turn.</summary>
    /// <param name="thread">The exact target conversation.</param>
    /// <param name="request">The bounded, stable follow-up.</param>
    /// <returns>The confirmed delivery result, without falling back to a queue.</returns>
    private async Task<MobileReply> SteerMobileAsync(ThreadViewModel thread, MobileRequest request)
    {
        if (request.OrderId == Guid.Empty || string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > BrowserTaskMarkup.MaxMessage)
        {
            return new() { Error = "Provide a stable order identifier and a bounded follow-up." };
        }

        if (IsSending || FindHost(thread.HostId) is not { IsOnline: true } || FirstMobileApproval(thread) is not null)
        {
            return new() { Error = "The task is busy, needs an approval or its host is offline. Refresh before sending." };
        }

        return thread.IsActive ? await SendMobileSteerAsync(thread, request.Text) : StartMobileFollowup(thread, request);
    }

    /// <summary>Sends message-only steering and preserves ambiguous delivery for safe replay.</summary>
    /// <param name="thread">The running conversation.</param>
    /// <param name="text">The bounded message.</param>
    /// <returns>The confirmed or uncertain delivery result.</returns>
    private async Task<MobileReply> SendMobileSteerAsync(ThreadViewModel thread, string text)
    {
        try
        {
            return await TellAsync(thread, text, [], includeAnswers: false, reportTimeout: true)
                ? new() { Text = "Steering message accepted." }
                : new() { Error = "The steering message was not accepted. Refresh before sending again." };
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or InvalidOperationException)
        {
            return new() { Error = "Delivery is uncertain. Check the task on the desktop before sending another follow-up.", DeliveryUncertain = true };
        }
    }

    /// <summary>Immediately starts a completed conversation's next turn without bypassing queued work.</summary>
    /// <param name="thread">The completed conversation.</param>
    /// <param name="request">The validated follow-up.</param>
    /// <returns>The immediate start result.</returns>
    private MobileReply StartMobileFollowup(ThreadViewModel thread, MobileRequest request)
    {
        if (thread.Queue.HasItems || FindPlace(thread) is not { } place)
        {
            return new() { Error = "The conversation has queued work or its project is unavailable. Review it on the desktop." };
        }

        var line = _line.Keep(_line.List(place), thread);
        if (line.Length == 0)
        {
            return new() { Error = "The conversation's orchestrator is unavailable. Refresh before sending." };
        }

        var task = new QueuedTask(thread.TaskId, request.Text)
        {
            Id = request.OrderId,
            Budget = Composer.Budget.Read(),
            SharedMemory = thread.SharedMemory,
            AllowCloudMemory = thread.SharedMemory && thread.AllowCloudMemory,
        };
        return Start(task, line, thread, place) is not null
            ? new() { Text = "Follow-up started." }
            : new() { Error = "The follow-up could not be started. Refresh before sending again." };
    }

    /// <summary>Queues a bounded follow-up with the desktop budget and conversation consent.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="request">The order.</param>
    /// <returns>The queue result.</returns>
    private MobileReply QueueMobile(ThreadViewModel thread, MobileRequest request)
    {
        if (request.OrderId == Guid.Empty || string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > BrowserTaskMarkup.MaxMessage)
        {
            return new() { Error = "Provide a stable order identifier and a bounded follow-up." };
        }

        foreach (var existing in Threads)
        {
            if (existing.CarriesOut(request.OrderId))
            {
                return new();
            }

            foreach (var item in existing.Queue.Items)
            {
                if (item.Task.Id == request.OrderId)
                {
                    return new();
                }
            }
        }

        thread.Queue.Add(new(thread.TaskId, request.Text)
        {
            Id = request.OrderId,
            Budget = Composer.Budget.Read(),
            SharedMemory = thread.SharedMemory,
            AllowCloudMemory = thread.SharedMemory && thread.AllowCloudMemory,
        });
        SaveQueues();
        Advance(thread);
        return new();
    }
}
