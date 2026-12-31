// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace AgentGrid.Tests;

/// <summary>Exercises real phone layouts with the private session transport.</summary>
[NotInParallel]
internal sealed partial class MobilePhoneTests
{
    /// <summary>The immediate follow-up action.</summary>
    private const string SteerAction = "steer";

    /// <summary>Returns to the task list.</summary>
    private const string AllTasksAction = "All tasks";

    /// <summary>The primary message action.</summary>
    private const string SendNow = "Send now";

    /// <summary>Example file in the changes view.</summary>
    private const string ReleaseFile = "src/Release.cs";

    /// <summary>Test pairing code.</summary>
    private const string Ticket = "ticket";

    /// <summary>Paired phone name.</summary>
    private const string PhoneName = "Phone";

    /// <summary>Action on the pairing screen.</summary>
    private const string PairAction = "Pair this device";

    /// <summary>The explicit permission action.</summary>
    private const string AllowAction = "Allow this request";

    /// <summary>A compact phone viewport.</summary>
    private const int Width = 390;

    /// <summary>A portrait phone viewport.</summary>
    private const int Height = 844;

    /// <summary>The minimum interactive touch target.</summary>
    private const int TouchTarget = 52;

    /// <summary>The platform storage key length.</summary>
    private const int KeySize = 32;

    /// <summary>The ordered permission and question answer slots.</summary>
    private const int AnswerCount = 2;

    /// <summary>Answers carry the exact review revision and permission placeholders.</summary>
    /// <returns>The explicit consent interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SendsExplicitRevisionBoundConsent() => HeadlessApp.RunAsync(async () =>
    {
        var folder = Path.Combine(Path.GetTempPath(), $"agentgrid-consent-{Guid.NewGuid():N}");
        var task = new MobileTask(Guid.NewGuid(), "Review release", "Awaiting review", true, true);
        var detail = new MobileDetail(
            task,
            "Ready for your review.",
            "exact-revision",
            [new("Run checks", "Execute checks?", true, []), new("Release name", "Name this release.", false, [])],
            []);
        MobileRequest? submitted = null;
        using var session = Session(folder, task, detail, request => submitted = request);
        await session.PairAsync(Ticket, PhoneName, CancellationToken.None);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            await Assert.That(session.Tasks.Length).IsEqualTo(0);
            view.OpenTask(task.TaskId);
            window.Show();
            window.UpdateLayout();
            await Assert.That(session.Detail?.Task.TaskId).IsEqualTo(task.TaskId);
            await CheckActions(view);
            var allowIcon = (ShapePath)((Grid)FindAction(view, AllowAction).Content!).Children[0];
            var denyIcon = (ShapePath)((Grid)FindAction(view, "Deny this request").Content!).Children[0];
            await Assert.That(allowIcon.Data!.Bounds).IsNotEqualTo(denyIcon.Data!.Bounds);
            foreach (var control in view.GetVisualDescendants())
            {
                if (control is TextBox { PlaceholderText: "Release name" } input)
                {
                    input.Text = "Aurora";
                }
            }

            Click(view, AllowAction);
            await Assert.That(submitted).IsNotNull();
            await Assert.That(submitted!.Revision).IsEqualTo(detail.Revision);
            await Assert.That(submitted.Allow).IsTrue();
            await Assert.That(submitted.Answers.Length).IsEqualTo(AnswerCount);
            await Assert.That(submitted.Answers[0]).IsEqualTo(string.Empty);
            await Assert.That(submitted.Answers[1]).IsEqualTo("Aurora");
            submitted = null;
            Click(view, "Deny this request");
            await Assert.That(submitted!.Allow).IsFalse();
        }
        finally
        {
            window.Close();
            session.Forget();
            Directory.Delete(folder, true);
        }
    });

    /// <summary>Rotation keeps a long ticket and the pairing action in view.</summary>
    /// <returns>The pairing bounds checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PairingFitsLandscape() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var session = new MobileSession(folder.Path, new byte[KeySize]);
        using var view = new PhoneView(session);
        const int shortEdge = 320;
        const int ticketLength = 240;
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            var inputs = new List<TextBox>();
            foreach (var item in view.GetVisualDescendants())
            {
                if (item is TextBox input)
                {
                    inputs.Add(input);
                }
            }

            var ticket = new string('x', ticketLength);
            inputs[1].Text = ticket;
            window.UpdateLayout();
            await Assert.That(inputs[1].Bounds.Top).IsGreaterThan(inputs[0].Bounds.Top);
            window.Width = Height;
            window.Height = shortEdge;
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(static () => { }, Avalonia.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            await Assert.That(window.ClientSize.Width).IsEqualTo(Height);
            await Pictures.SaveAsync(window, "phone-pair-wide");
            await Assert.That(inputs[1].Text).IsEqualTo(ticket);
            await Assert.That(inputs[1].Bounds.Left).IsGreaterThan(inputs[0].Bounds.Right);
            var pair = FindAction(view, PairAction);
            var bottom = pair.TranslatePoint(new(0, pair.Bounds.Height), window)!.Value.Y;
            await Assert.That(bottom).IsLessThanOrEqualTo(window.ClientSize.Height);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Navigation during a list refresh opens the latest tap even when task revisions match.</summary>
    /// <returns>The queued notification checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TapDuringInitialRefresh() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var first = new MobileTask(Guid.NewGuid(), "First alert", "Done", false, false);
        var second = first with { TaskId = Guid.NewGuid(), Title = "Second alert" };
        var initial = new TaskCompletionSource<MobileReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) =>
            {
                var task = request.TaskId == first.TaskId ? first : second;
                return request.Action == "list" ? initial.Task : Task.FromResult(new MobileReply { Detail = new(task, task.Title, string.Empty, [], []) });
            });
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(first.TaskId);
            view.OpenTask(second.TaskId);
            initial.SetResult(new() { Tasks = [first, second] });
            await Wait.UntilAsync(() => session.Detail is not null);
            await Assert.That(session.Detail?.Task.TaskId).IsEqualTo(second.TaskId);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(static () => { }, Avalonia.Threading.DispatcherPriority.Background);
            window.UpdateLayout();
            await Assert.That(view.FindDescendantOfType<SelectableTextBlock>()?.Text).IsEqualTo(second.Title);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Notification navigation cannot send a draft to another task.</summary>
    /// <returns>The two-task editor checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DraftsBelongToTheirTask() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var first = new MobileTask(Guid.NewGuid(), "First", "Ready", true, false);
        var second = first with { TaskId = Guid.NewGuid(), Title = "Second" };
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) => Task.FromResult(new MobileReply { Tasks = [first, second], Detail = new(request.TaskId == first.TaskId ? first : second, string.Empty, "same", [], []) }));
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            view.OpenTask(first.TaskId);
            window.Show();
            window.UpdateLayout();
            TextBox? editor = null;
            foreach (var control in view.GetVisualDescendants())
            {
                if (control is not TextBox input)
                {
                    continue;
                }

                editor = input;
                break;
            }

            await Assert.That(editor).IsNotNull();
            const string Draft = "Only for the first task";
            editor!.Text = Draft;
            view.OpenTask(second.TaskId);
            window.UpdateLayout();
            await Assert.That(editor.Text).IsEqualTo(string.Empty);
            Click(view, AllTasksAction);
            view.OpenTask(first.TaskId);
            window.UpdateLayout();
            await Assert.That(editor.Text).IsEqualTo(Draft);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Live sending is the default again after an explicit queue action.</summary>
    /// <returns>The submitted requests.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SteerUnlessExplicitlyQueued() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Live work", "Working", true, false);
        var messages = new List<MobileRequest>();
        using var session = CachedSession(folder.Path, [task], new(task, "Latest response", "current", [], []), static () => true, messages);
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            window.UpdateLayout();
            var editor = FollowUpEditor(view);
            editor.Text = "Change direction";
            Click(view, SendNow);
            await Assert.That(editor.Text).IsEqualTo(string.Empty);
            editor.Text = "When finished";
            Click(view, "Queue follow-up");
            editor.Text = "Another correction";
            Click(view, SendNow);
            await Assert.That(messages is [{ Action: SteerAction }, { Action: "queue" }, { Action: SteerAction }]).IsTrue();
            foreach (var message in messages)
            {
                await Assert.That(message.TaskId).IsEqualTo(task.TaskId);
                await Assert.That(message.OrderId).IsNotEqualTo(Guid.Empty);
            }

            await Assert.That(session.Pending).IsEqualTo(0);
            await Pictures.SaveAsync(window, "mobile-steer");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Cached summaries can queue offline without copying another task's private detail.</summary>
    /// <param name="cacheDetail">Whether a different task detail was cached before disconnecting.</param>
    /// <returns>The offline editor and reconnect delivery checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QueuesFromCachedSummary(bool cacheDetail) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        var first = new MobileTask(Guid.NewGuid(), "First cached task", "Ready", false, true);
        var second = first with { TaskId = Guid.NewGuid(), Title = "Second cached task" };
        var detail = new MobileDetail(first, "Private first answer", "first-revision", [new("Allow checks", "Run checks?", true, [])], ["private.txt"]);
        var online = true;
        var queued = new List<MobileRequest>();
        using var session = CachedSession(folder.Path, [first, second], detail, () => online, queued);
        await session.PairAsync(Ticket, PhoneName, default);
        await session.RefreshAsync(cacheDetail ? first.TaskId : Guid.Empty, default);
        online = false;
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(second.TaskId);
            window.UpdateLayout();
            await Assert.That(session.Online).IsFalse();
            await Assert.That(session.Detail?.Task.TaskId).IsEqualTo(cacheDetail ? first.TaskId : (Guid?)null);
            await Assert.That(view.FindDescendantOfType<SelectableTextBlock>()).IsNull();
            await CheckSummaryActionsAsync(view);
            var editor = FollowUpEditor(view);
            const string cachedDraft = "Only for the second cached task";
            editor.Text = cachedDraft;
            Click(view, SendNow);
            await Assert.That(session.Pending).IsEqualTo(0);
            await Assert.That(editor.Text).IsEqualTo(cachedDraft);
            Click(view, "Queue follow-up");
            await Assert.That(session.Pending).IsEqualTo(1);
            await Assert.That(editor.Text).IsEqualTo(string.Empty);
            await Assert.That(queued.Count).IsEqualTo(0);
            view.OpenTask(Guid.NewGuid());
            window.UpdateLayout();
            await Assert.That(FollowUpEditor(view)).IsSameReferenceAs(editor);
            online = true;
            await session.RefreshAsync(Guid.Empty, default);
            await Assert.That(session.Pending).IsEqualTo(0);
            await Assert.That(queued.Count).IsEqualTo(1);
            await Assert.That(queued[0].TaskId).IsEqualTo(second.TaskId);
            await Assert.That(queued[0].Text).IsEqualTo(cachedDraft);
            await Assert.That(queued[0].OrderId).IsNotEqualTo(Guid.Empty);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A rejected background push registration removes the visible task, draft and confirmation state.</summary>
    /// <param name="blockDelete">Whether the operating system refuses cache deletion.</param>
    /// <returns>The loss of access and clean re-pairing checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PushRevocationClearsVisibleState(bool blockDelete) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Private task", "Working", true, false);
        var detail = new MobileDetail(task, "Private answer", "revision", [], []);
        using var session = new MobileSession(
            folder.Path,
            new byte[KeySize],
            static (_, _, _) => TestEndpointAsync(),
            (_, request, _) => request.Action == "push"
                ? throw new System.Security.Authentication.AuthenticationException("Revoked")
                : Task.FromResult(new MobileReply { Tasks = [task], Detail = detail }));
        await session.PairAsync(Ticket, "Test device", default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            view.OpenTask(task.TaskId);
            window.Show();
            window.UpdateLayout();
            foreach (var control in view.GetVisualDescendants())
            {
                if (control is TextBox editor)
                {
                    editor.Text = "Private draft";
                }
            }

            Click(view, AllTasksAction);
            Click(view, "Device settings");
            Click(view, "Forget this desktop");
            var path = Path.Combine(folder.Path, "session.bin");
            if (blockDelete)
            {
                File.Delete(path);
                _ = Directory.CreateDirectory(path);
            }

            await Assert.That(async () => await session.SendAsync(new("push"), default)).Throws<System.Security.Authentication.AuthenticationException>();
            view.AlertStatus("Reconnect to register again.");
            window.UpdateLayout();
            await Assert.That(session.Paired).IsFalse();
            await Assert.That(session.Detail).IsNull();
            await Assert.That(session.Status).Contains(blockDelete ? "could not be removed" : "were cleared");
            await Assert.That(FindAction(view, PairAction).IsVisible).IsTrue();
            await CheckRevokedControlsAsync(view);
            if (!blockDelete)
            {
                await CheckNewPairingAsync(session, view, window, task.TaskId);
            }
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks that long answers, compact heights and file navigation keep drafts accessible.</summary>
    /// <returns>The phone layout checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ConversationViewport() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var task = new MobileTask(Guid.NewGuid(), "Release readiness checks", "Waiting for 4 sub-tasks", true, false);
        const int paragraphs = 24;
        const int compactHeight = 300;
        var answer = string.Concat(Enumerable.Repeat("**Verification** is running.\n\nThe Android build passed. See [release checks](https://example.com) for details.\n\n", paragraphs));
        var detail = new MobileDetail(task, answer, "revision", [], [ReleaseFile]);
        using var session = Session(folder.Path, task, detail, static _ => { });
        await session.PairAsync(Ticket, PhoneName, default);
        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            view.OpenTask(task.TaskId);
            window.UpdateLayout();
            var text = view.FindDescendantOfType<SelectableTextBlock>()!;
            var reader = text.FindAncestorOfType<ScrollViewer>()!;
            var editor = FollowUpEditor(view);
            var send = FindAction(view, SendNow);
            await Assert.That(reader.Extent.Height).IsGreaterThan(reader.Viewport.Height);
            await Assert.That(reader.IsVisualAncestorOf(editor)).IsFalse();
            await Assert.That(text.Inlines!.Count).IsGreaterThan(0);
            var position = send.TranslatePoint(default, view);
            await Pictures.SaveAsync(window, "mobile-conversation");
            reader.ScrollToEnd();
            window.UpdateLayout();
            await Assert.That(reader.Offset.Y).IsGreaterThan(0D);
            await Assert.That(send.TranslatePoint(default, view)).IsEqualTo(position);
            editor.Text = "Check the next build.";
            window.Height = compactHeight;
            window.UpdateLayout();
            await Assert.That(send.TranslatePoint(default, view)!.Value.Y + send.Bounds.Height).IsLessThanOrEqualTo(view.Bounds.Height);
            await Pictures.SaveAsync(window, "mobile-compact");
            Click(view, "Files and changes");
            window.UpdateLayout();
            await Assert.That(editor.IsEffectivelyVisible).IsFalse();
            await Assert.That(FindAction(view, ReleaseFile).IsEffectivelyVisible).IsTrue();
            Click(view, "Back to conversation");
            window.UpdateLayout();
            await Assert.That(FollowUpEditor(view).Text).IsEqualTo("Check the next build.");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Captures the pairing and task review screens at phone dimensions.</summary>
    /// <param name="paired">Whether to display a paired device.</param>
    /// <returns>The headless interaction.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PhoneScreens(bool paired) => HeadlessApp.RunAsync(async () =>
    {
        var folder = Path.Combine(Path.GetTempPath(), $"agentgrid-phone-{Guid.NewGuid():N}");
        var task = new MobileTask(Guid.NewGuid(), "Polish the release experience", "Awaiting review", true, true);
        var detail = new MobileDetail(
            task,
            "The release workflow is ready. Review the changes and approve the next step.",
            "review-1",
            [new("Run verification", "Allow the agent to run the release checks?", true, [])],
            [ReleaseFile]);
        using var session = Session(folder, task, detail, static _ => { });
        if (paired)
        {
            await session.PairAsync(Ticket, "My phone", CancellationToken.None);
            await session.RefreshAsync(Guid.Empty, CancellationToken.None);
        }

        using var view = new PhoneView(session);
        var window = new Window { Width = Width, Height = Height, Content = view };
        try
        {
            window.Show();
            window.UpdateLayout();
            await Pictures.SaveAsync(window, paired ? "mobile-tasks-phone" : "mobile-pair-phone");
            await Assert.That(view.Bounds.Width).IsEqualTo((double)Width);
            await CheckActions(view);
            foreach (var control in view.GetVisualDescendants())
            {
                if (control is Button button)
                {
                    await Assert.That(button.MinHeight).IsGreaterThanOrEqualTo(TouchTarget);
                }
            }

            view.OpenTask(Guid.NewGuid());
            await Assert.That(session.Detail).IsNull();
            if (paired)
            {
                view.OpenTask(task.TaskId);
                window.UpdateLayout();
                await CheckActions(view);
                await Pictures.SaveAsync(window, "mobile-review-phone");
                await Assert.That(session.Detail?.Task.TaskId).IsEqualTo(task.TaskId);
            }
        }
        finally
        {
            window.Close();
            session.Forget();
            Directory.Delete(folder, true);
        }
    });

    /// <summary>Checks that a summary does not expose review actions from another cached detail.</summary>
    /// <param name="view">The summary screen.</param>
    /// <returns>The action checks.</returns>
    private static async Task CheckSummaryActionsAsync(PhoneView view)
    {
        foreach (var control in view.GetVisualDescendants())
        {
            if (control is not Button button)
            {
                continue;
            }

            await Assert.That(AutomationProperties.GetName(button)).IsNotEqualTo(AllowAction);
            await Assert.That(AutomationProperties.GetName(button)).IsNotEqualTo("View changes");
        }
    }

    /// <summary>Finds the follow-up editor without relying on task detail controls.</summary>
    /// <param name="view">The summary screen.</param>
    /// <returns>The follow-up editor.</returns>
    /// <exception cref="InvalidOperationException">The editor is missing.</exception>
    private static TextBox FollowUpEditor(PhoneView view)
    {
        foreach (var control in view.GetVisualDescendants())
        {
            if (control is TextBox { PlaceholderText: "What should happen next?" } input)
            {
                return input;
            }
        }

        throw new InvalidOperationException("Missing follow-up editor.");
    }

    /// <summary>Creates an initially online session with cached summaries and optional task detail.</summary>
    /// <param name="folder">Private storage.</param>
    /// <param name="tasks">Task summaries.</param>
    /// <param name="detail">The first task detail.</param>
    /// <param name="online">Current simulated connectivity.</param>
    /// <param name="queued">Accepted follow-ups.</param>
    /// <returns>The isolated session.</returns>
    private static MobileSession CachedSession(string folder, MobileTask[] tasks, MobileDetail detail, Func<bool> online, List<MobileRequest> queued) => new(
        folder,
        new byte[KeySize],
        static (_, _, _) => TestEndpointAsync(),
        (_, request, _) =>
        {
            if (!online())
            {
                throw new IOException("Offline");
            }

            if (request.Action is "queue" or SteerAction)
            {
                queued.Add(request);
            }

            return Task.FromResult(new MobileReply { Tasks = tasks, Detail = request.Action == "task" ? detail : null });
        });

    /// <summary>Ensures old content is no longer attached to the visual tree.</summary>
    /// <param name="view">The unpaired phone screen.</param>
    /// <returns>The rendered text checks.</returns>
    private static async Task CheckRevokedControlsAsync(PhoneView view)
    {
        foreach (var control in view.GetVisualDescendants())
        {
            var text = control switch { TextBox input => input.Text, TextBlock label => label.Text, _ => null };
            await Assert.That(text?.Contains("Private", StringComparison.Ordinal) == true).IsFalse();
        }
    }

    /// <summary>Checks that the next device starts with a new confirmation and draft.</summary>
    /// <param name="session">The cleared session.</param>
    /// <param name="view">The phone view.</param>
    /// <param name="window">The test window.</param>
    /// <param name="id">Task to reopen.</param>
    /// <returns>The re-pairing checks.</returns>
    private static async Task CheckNewPairingAsync(MobileSession session, PhoneView view, Window window, Guid id)
    {
        await session.PairAsync(Ticket, "New device", default);
        view.OpenTask(id);
        window.UpdateLayout();
        await Assert.That(FollowUpEditor(view).Text).IsEqualTo(string.Empty);
        Click(view, AllTasksAction);
        Click(view, "Device settings");
        await Assert.That(FindAction(view, "Forget this desktop").IsVisible).IsTrue();
        foreach (var control in view.GetVisualDescendants())
        {
            if (control is TextBox input)
            {
                await Assert.That(string.IsNullOrEmpty(input.Text)).IsTrue();
            }
        }
    }

    /// <summary>Invokes the explicitly named touch action through its routed event.</summary>
    /// <param name="view">The phone screen.</param>
    /// <param name="label">The action label.</param>
    /// <exception cref="InvalidOperationException">The expected action is absent.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Click(PhoneView view, string label) => FindAction(view, label).RaiseEvent(new(Button.ClickEvent));

    /// <summary>Finds an action by the name exposed to assistive technology.</summary>
    /// <param name="view">The phone screen.</param>
    /// <param name="label">The accessible action name.</param>
    /// <returns>The matching button.</returns>
    /// <exception cref="InvalidOperationException">The expected action is absent.</exception>
    private static Button FindAction(PhoneView view, string label)
    {
        foreach (var control in view.GetVisualDescendants())
        {
            if (control is not Button button || AutomationProperties.GetName(button) != label)
            {
                continue;
            }

            return button;
        }

        throw new InvalidOperationException($"Missing phone action: {label}");
    }

    /// <summary>Checks that each visible action retains its label, tooltip and icon.</summary>
    /// <param name="view">The phone screen.</param>
    /// <returns>The completed assertions.</returns>
    private static async Task CheckActions(PhoneView view)
    {
        var count = 0;
        foreach (var control in view.GetVisualDescendants())
        {
            // Scrollbar repeat buttons belong to the Avalonia theme.
            if (control is not Button button || button is RepeatButton)
            {
                continue;
            }

            count++;
            var name = AutomationProperties.GetName(button);
            await Assert.That(string.IsNullOrWhiteSpace(name)).IsFalse();
            await Assert.That(ToolTip.GetTip(button) as string).IsEqualTo(name);
            var content = button.Content as Grid;
            await Assert.That(content).IsNotNull();
            await Assert.That(content!.Children[0] is ShapePath { Data: not null }).IsTrue();
            await Assert.That((content.Children[1] as TextBlock)?.Text).IsEqualTo(name);
        }

        await Assert.That(count).IsGreaterThan(0);
    }

    /// <summary>Creates an isolated endpoint for a simulated ticket exchange.</summary>
    /// <returns>The paired phone credentials.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<MobileEndpoint> TestEndpointAsync() => Task.FromResult(new MobileEndpoint("localhost", 1, "pin", Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize)), "phone"));

    /// <summary>Creates a private phone session with a deterministic desktop response.</summary>
    /// <param name="folder">The temporary encrypted storage directory.</param>
    /// <param name="task">The paired task.</param>
    /// <param name="detail">The revision to review.</param>
    /// <param name="answer">The live answer observer.</param>
    /// <returns>The isolated phone session.</returns>
    private static MobileSession Session(string folder, MobileTask task, MobileDetail detail, Action<MobileRequest> answer) => new(
        folder,
        new byte[KeySize],
        static (_, _, _) => TestEndpointAsync(),
        (_, request, _) =>
        {
            if (request.Action == "answer")
            {
                answer(request);
            }

            return Task.FromResult(new MobileReply { Tasks = [task], Detail = request.Action == "task" ? detail : null });
        });
}
