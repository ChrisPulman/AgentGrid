// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks anchored feedback, explicit consent and recovery.</summary>
[NotInParallel]
internal sealed class ReviewCommentsTests
{
    /// <summary>The anchored host path.</summary>
    private const string FileName = "host/project/service.cs";

    /// <summary>The requested change.</summary>
    private const string Feedback = "Handle the timeout";

    /// <summary>The sample displayed comparison.</summary>
    private const string Diff = "@@ -1 +1 @@\n-old\n+new";

    /// <summary>A second reviewed file.</summary>
    private const string OtherFile = "other.cs";

    /// <summary>The guide window width.</summary>
    private const int PictureWidth = 900;

    /// <summary>The guide window height.</summary>
    private const int PictureHeight = 550;

    /// <summary>Only the confirmed snapshot reaches the captured task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConfirmationSendsSnapshot()
    {
        var task = Guid.NewGuid();
        var sent = new List<string>();
        var model = Create(() => task, (_, text) =>
        {
            sent.Add(text);
            return Task.FromResult(true);
        });
        model.Add();
        await model.ConfirmAsync();
        await Assert.That(sent).IsEmpty();
        model.Prepare();
        await Assert.That(sent).IsEmpty();
        var preview = model.Preview;
        model.Comments[0].IsSelected = false;
        await model.ConfirmAsync();
        await Assert.That(sent).HasSingleItem();
        await Assert.That(sent[0]).IsEqualTo(preview).And.Contains(FileName).And.Contains(Feedback).And.Contains("+new");
        await Assert.That(model.Comments[0].IsResolved).IsFalse();
        await model.ConfirmAsync();
        await Assert.That(sent).HasSingleItem();
    }

    /// <summary>Invalid ranges, outdated revisions and a changed target cannot send.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidAnchorsAndChangedTask()
    {
        var task = Guid.NewGuid();
        var calls = 0;
        var model = Create(() => task, (_, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });
        model.Last = "500";
        model.Add();
        await Assert.That(model.Comments).IsEmpty();
        model.Last = "3";
        model.Add();
        model.Prepare();
        task = Guid.NewGuid();
        await model.ConfirmAsync();
        await Assert.That(calls).IsEqualTo(0);
        model.Show(FileName, DiffLine.Split($"{Diff} changed"));
        await Assert.That(model.Comments[0].IsOutdated).IsTrue();
        model.Prepare();
        await Assert.That(model.Preview).IsEmpty();
        model.Show(FileName, DiffLine.Split(Diff));
        await Assert.That(model.Comments[0].IsOutdated).IsFalse();
        model.Comments[0].IsResolved = true;
        model.Prepare();
        await Assert.That(model.Preview).IsEmpty();
        model.Comments[0].IsResolved = false;
        model.Prepare();
        await Assert.That(model.Preview).Contains(Feedback);
        model.Invalidate();
        await model.ConfirmAsync();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>A missing task and cancelled confirmation never reach the transport.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingTaskAndCancellation()
    {
        Guid? task = null;
        var calls = 0;
        var model = Create(() => task, (_, _) =>
        {
            calls++;
            return Task.FromResult(true);
        });
        model.Add();
        model.Prepare();
        await Assert.That(model.Preview).IsEmpty();
        task = Guid.NewGuid();
        model.Prepare();
        await Assert.That(model.Preview).IsNotEmpty();
        model.CancelRequest();
        await model.ConfirmAsync();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(model.Comments).HasSingleItem();
    }

    /// <summary>Changing displayed files allows a single request covering several current anchors.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SeveralFilesRemainReviewable()
    {
        var task = Guid.NewGuid();
        var model = Create(() => task, static (_, _) => Task.FromResult(true));
        model.Add();
        model.CloseFile();
        model.Show(OtherFile, DiffLine.Split(Diff));
        model.Draft = "Second feedback";
        model.Add();
        model.Prepare();
        await Assert.That(model.Preview).Contains(FileName).And.Contains(OtherFile);
        model.Invalidate();
        model.Show(FileName, DiffLine.Split(Diff));
        model.CloseFile();
        model.Show(OtherFile, DiffLine.Split(Diff));
        model.Prepare();
        await Assert.That(model.Preview).Contains(FileName).And.Contains(OtherFile);
    }

    /// <summary>Rejected and failed sends retain draft feedback for retry.</summary>
    /// <param name="throws">Whether the transport throws.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task SendFailureKeepsComments(bool throws)
    {
        var task = Guid.NewGuid();
        var model = Create(() => task, (_, _) => throws ? throw new IOException("Disconnected") : Task.FromResult(false));
        model.Add();
        model.Prepare();
        await model.ConfirmAsync();
        await Assert.That(model.Comments).HasSingleItem();
        await Assert.That(model.Status).Contains("not");
        await Assert.That(model.IsSending).IsFalse();
    }

    /// <summary>Both themes expose keyboard editable anchors and feedback.</summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeyboardReview(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var task = Guid.NewGuid();
        var model = Create(() => task, static (_, _) => Task.FromResult(true));
        var view = new ReviewCommentsView { DataContext = model };
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        var first = view.FindControl<TextBox>("ReviewFirst")!;
        var last = view.FindControl<TextBox>("ReviewLast")!;
        var draft = view.FindControl<TextBox>("ReviewDraft")!;
        await Assert.That(AutomationProperties.GetName(first)).IsEqualTo("First diff row");
        await Assert.That(AutomationProperties.GetName(last)).IsEqualTo("Last diff row");
        await Assert.That(AutomationProperties.GetName(draft)).IsEqualTo("Review feedback");
        _ = first.Focus();
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(last.IsFocused).IsTrue();
        _ = draft.Focus();
        draft.SelectAll();
        window.KeyTextInput(Feedback);
        _ = view.FindControl<Button>("ReviewAdd")!.Focus();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        await Wait.UntilAsync(() => model.Comments.Count == 1);
        _ = view.FindControl<Button>("ReviewPrepare")!.Focus();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        await Wait.UntilAsync(() => model.Preview.Length > 0);
        await Assert.That(model.Comments).HasSingleItem();
        await Pictures.SaveAsync(window, $"issue-5-review-{theme}");
        window.Close();
    });

    /// <summary>Task revisions preserve a separate composer and remain in the same conversation.</summary>
    /// <param name="active">Whether the original task is still running.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ContinuesTaskWithoutConsumingComposer(bool active) => HeadlessApp.RunAsync(async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode("Review host");
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, "Review host", node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var finder = main.Projects.Finder;
        finder.Open();
        await Wait.UntilAsync(() => finder.Entries.Length > 0 && !finder.IsBusy);
        finder.Folder = repository.Root;
        await finder.UseFolderAsync();
        var project = main.Projects.Selected;
        await Wait.UntilAsync(() => project.IsRepository);
        node.Driver.IsStuck = active;
        main.Composer.Prompt = "Review the project";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is not null && node.Driver.Requests.Count == 1);
        var thread = main.Selected!;
        await Wait.UntilAsync(() => thread.IsActive == active);
        main.Composer.Prompt = "Unrelated draft";
        var attachment = Path.Combine(folder.Path, "draft.txt");
        await File.WriteAllTextAsync(attachment, "Unrelated attachment");
        main.Composer.AddFile(attachment);
        var review = project.Review;
        review.Show(FileName, DiffLine.Split(Diff));
        (review.First, review.Last, review.Draft) = ("2", "3", Feedback);
        review.Add();
        review.Prepare();
        await review.ConfirmAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 2);
        await Assert.That(main.Threads).HasSingleItem();
        await Assert.That(main.Selected).IsSameReferenceAs(thread);
        await Assert.That(main.Composer.Prompt).IsEqualTo("Unrelated draft");
        await Assert.That(main.Composer.HasAttachments).IsTrue();
        await Assert.That(node.Driver.Requests.ToArray()[1].Prompt).Contains(Feedback);
        await Assert.That(node.Driver.Requests.ToArray()[1].Attachments).IsEmpty();
        main.Stop();
        await Wait.UntilAsync(() => !thread.IsActive);
    });

    /// <summary>Creates a review session with one valid draft.</summary>
    /// <param name="target">Gets the target task.</param>
    /// <param name="send">Sends the confirmed request.</param>
    /// <returns>The review session.</returns>
    private static ReviewCommentsViewModel Create(Func<Guid?> target, Func<Guid, string, Task<bool>> send)
    {
        var model = new ReviewCommentsViewModel(target, send) { First = "2", Last = "3", Draft = Feedback };
        model.Show(FileName, DiffLine.Split(Diff));
        return model;
    }
}
