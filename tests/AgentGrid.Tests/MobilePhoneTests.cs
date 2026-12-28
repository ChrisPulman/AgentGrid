// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace AgentGrid.Tests;

/// <summary>Exercises real phone layouts with the private session transport.</summary>
[NotInParallel]
internal sealed class MobilePhoneTests
{
    /// <summary>Test pairing code.</summary>
    private const string Ticket = "ticket";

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
        await session.PairAsync(Ticket, "Phone", CancellationToken.None);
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
            var allowIcon = (ShapePath)((Grid)FindAction(view, "Allow this request").Content!).Children[0];
            var denyIcon = (ShapePath)((Grid)FindAction(view, "Deny this request").Content!).Children[0];
            await Assert.That(allowIcon.Data!.Bounds).IsNotEqualTo(denyIcon.Data!.Bounds);
            foreach (var control in view.GetVisualDescendants())
            {
                if (control is TextBox { PlaceholderText: "Release name" } input)
                {
                    input.Text = "Aurora";
                }
            }

            Click(view, "Allow this request");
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
            static (_, _, _) => Task.FromResult(new MobileEndpoint("localhost", 1, "pin", Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize)), "phone")),
            (_, request, _) => Task.FromResult(new MobileReply { Tasks = [first, second], Detail = new(request.TaskId == first.TaskId ? first : second, string.Empty, "same", [], []) }));
        await session.PairAsync(Ticket, "Phone", default);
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
            Click(view, "All tasks");
            view.OpenTask(first.TaskId);
            window.UpdateLayout();
            await Assert.That(editor.Text).IsEqualTo(Draft);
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
            ["src/Release.cs"]);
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

    /// <summary>Creates a private phone session with a deterministic desktop response.</summary>
    /// <param name="folder">The temporary encrypted storage directory.</param>
    /// <param name="task">The paired task.</param>
    /// <param name="detail">The revision to review.</param>
    /// <param name="answer">The live answer observer.</param>
    /// <returns>The isolated phone session.</returns>
    private static MobileSession Session(string folder, MobileTask task, MobileDetail detail, Action<MobileRequest> answer) => new(
        folder,
        new byte[KeySize],
        static (_, _, _) => Task.FromResult(new MobileEndpoint("localhost", 1, "pin", Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize)), "phone")),
        (_, request, _) =>
        {
            if (request.Action == "answer")
            {
                answer(request);
            }

            return Task.FromResult(new MobileReply { Tasks = [task], Detail = request.Action == "task" ? detail : null });
        });
}
