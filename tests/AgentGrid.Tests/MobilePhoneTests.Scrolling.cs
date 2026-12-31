// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Checks live answer retention and the reader's scroll preference.</summary>
internal sealed partial class MobilePhoneTests
{
    /// <summary>Displayed consent text.</summary>
    private const string PublicationQuestion = "Allow publication?";

    /// <summary>New answers follow the bottom until the reader scrolls into earlier history.</summary>
    /// <returns>The scrolling and retained-control checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ConversationFollowsLatestWithoutStealingHistory() => HeadlessApp.RunAsync(static async () =>
    {
        const int paragraphs = 100;
        const int keyboardHeight = 400;
        const int smallerKeyboardHeight = 360;
        const int historyOffset = 120;
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Live conversation", "Working", true, false);
        var answer = string.Concat(Enumerable.Repeat("A completed step with a detailed result.\n\n", paragraphs));
        var detail = new MobileDetail(task, answer, "first", [], []);
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) => Task.FromResult(new MobileReply { Grants = new(true, true, true, false), Tasks = [task], Detail = request.Action == "task" ? detail : null }));
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            var text = view.FindDescendantOfType<SelectableTextBlock>()!;
            var reader = text.FindAncestorOfType<ScrollViewer>()!;
            await Assert.That(reader.Offset.Y).IsGreaterThan(0D);
            await AssertConversationAtEnd(reader);
            detail = detail with { Answer = answer + answer, Revision = "second" };
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(view.FindDescendantOfType<SelectableTextBlock>()).IsSameReferenceAs(text);
            await AssertConversationAtEnd(reader);

            // A smaller viewport exercises the same layout path as a docked keyboard.
            window.Height = keyboardHeight;
            SettleConversation(window);
            await AssertConversationAtEnd(reader);
            reader.Offset = new(0, historyOffset);
            SettleConversation(window);
            var history = reader.Offset.Y;
            detail = detail with { Answer = answer + answer + answer, Revision = "third" };
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(reader.Offset.Y).IsEqualTo(history);
            window.Height = smallerKeyboardHeight;
            SettleConversation(window);
            await Assert.That(reader.Offset.Y).IsEqualTo(history);

            reader.ScrollToEnd();
            SettleConversation(window);
            detail = detail with { Answer = detail.Answer + answer, Revision = "fourth" };
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await AssertConversationAtEnd(reader);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Access changes invalidate retained controls even when the task has not changed.</summary>
    /// <returns>The rendered permission checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PairingControls() => HeadlessApp.RunAsync(static async () =>
    {
        const int narrow = 320;
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Release checks", "Needs you", true, true);
        var detail = new MobileDetail(task, "Ready for review.", "approval", [new("Publish", PublicationQuestion, true, [])], []);
        var grants = new MobileGrants(false, false, false, false);
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) => Task.FromResult(new MobileReply { Grants = grants, Tasks = [task], Detail = request.Action == "task" ? detail : null }));
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = narrow, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(FindAction(view, "Send now").IsEffectivelyVisible).IsFalse();
            await Assert.That(FindAction(view, "Queue follow-up").IsEffectivelyVisible).IsFalse();
            var actions = new List<string?>();
            var questionVisible = false;
            foreach (var item in view.GetVisualDescendants())
            {
                if (item is Button button)
                {
                    actions.Add(Avalonia.Automation.AutomationProperties.GetName(button));
                }

                questionVisible |= item is TextBlock { Text: PublicationQuestion, IsEffectivelyVisible: true };
            }

            await Assert.That(actions).DoesNotContain(AllowAction);
            await Assert.That(actions).DoesNotContain("Files and changes");
            await Assert.That(questionVisible).IsTrue();
            await Assert.That(async () => await session.SaveFollowUpAsync(task.TaskId, "Test", default)).Throws<InvalidOperationException>();
            await Assert.That(session.Pending).IsEqualTo(0);
            await Pictures.SaveAsync(window, "mobile-read-access");
            grants = new(true, true, true, false);
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(FindAction(view, "Send now").IsEffectivelyVisible).IsTrue();
            await Assert.That(FindAction(view, AllowAction).IsEffectivelyVisible).IsTrue();
            await Assert.That(FindAction(view, "Files and changes").IsEffectivelyVisible).IsTrue();
            Click(view, AllTasksAction);
            Click(view, "Device settings");
            SettleConversation(window);
            await Pictures.SaveAsync(window, "mobile-grants");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Review and return shortcuts keep the same consent controls as new text arrives.</summary>
    /// <returns>The measured conversation and approval checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewWithoutLosingLatestReply() => HeadlessApp.RunAsync(static async () =>
    {
        const int steps = 40;
        const int compact = 414;
        const int narrow = 320;
        const string review = "Review";
        const string latest = "Latest reply";
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Release checks", "Needs you", true, true);
        var answer = string.Concat(Enumerable.Repeat("**Build** completed successfully.\n\n", steps));
        var detail = new MobileDetail(task, $"{answer}Ready for review.", "approval", [new("Publish", PublicationQuestion, true, [])], []);
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) => Task.FromResult(new MobileReply { Tasks = [task], Detail = request.Action == "task" ? detail : null }));
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = narrow, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            var reader = view.FindDescendantOfType<SelectableTextBlock>()!.FindAncestorOfType<ScrollViewer>()!;
            await AssertConversationAtEnd(reader);
            await Assert.That(FindAction(view, review).IsEffectivelyVisible).IsTrue();
            await Pictures.SaveAsync(window, "mobile-review-jump");
            Click(view, review);
            SettleConversation(window);
            var allow = FindAction(view, AllowAction);
            await Assert.That(reader.Offset.Y).IsEqualTo(0D);
            await Assert.That(FindAction(view, latest).IsEffectivelyVisible).IsTrue();
            detail = detail with { Answer = $"{answer}Verification finished." };
            window.Height = compact;
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(FindAction(view, AllowAction)).IsSameReferenceAs(allow);
            await Assert.That(reader.Offset.Y).IsEqualTo(0D);
            await Pictures.SaveAsync(window, "mobile-review-top");
            Click(view, latest);
            SettleConversation(window);
            await AssertConversationAtEnd(reader);
            detail = detail with { Questions = [] };
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            await Assert.That(FindAction(view, review).IsVisible).IsFalse();
            await Assert.That(view.IsVisualAncestorOf(allow)).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Short answers sit at the bottom of the reading area beside the prompt.</summary>
    /// <returns>The short-answer alignment check.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShortConversationStaysBesidePrompt() => HeadlessApp.RunAsync(static async () =>
    {
        const double maximumGap = 24;
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Short conversation", "Working", true, false);
        var detail = new MobileDetail(task, "Latest answer.", "first", [], []);
        using var session = Session(folder.Path, task, detail, static _ => { });
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            SettleConversation(window);
            var text = view.FindDescendantOfType<SelectableTextBlock>()!;
            var reader = text.FindAncestorOfType<ScrollViewer>()!;
            var bottom = text.TranslatePoint(new(0, text.Bounds.Height), reader)!.Value.Y;
            await Assert.That(reader.Viewport.Height - bottom).IsLessThanOrEqualTo(maximumGap);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Processes deferred bottom following after each layout pass.</summary>
    /// <param name="window">The phone host.</param>
    private static void SettleConversation(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>Checks the measured reading position against the latest content.</summary>
    /// <param name="reader">The conversation viewport.</param>
    /// <returns>The bottom-position assertion.</returns>
    private static async Task AssertConversationAtEnd(ScrollViewer reader) => await Assert.That(Math.Abs(reader.Extent.Height - reader.Viewport.Height - reader.Offset.Y)).IsLessThanOrEqualTo(1D);
}
