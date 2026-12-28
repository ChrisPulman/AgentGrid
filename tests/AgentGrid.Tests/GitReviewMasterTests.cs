// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs the Master review against an isolated checkout and local bare remote.</summary>
internal sealed class GitReviewMasterTests
{
    /// <summary>The Sections test identifier.</summary>
    private const string TabName = "Sections";

    /// <summary>The branch reviewed for a rewritten push.</summary>
    private const string Topic = "feature/review";

    /// <summary>The tracked HTML sample.</summary>
    private const string Page = "release.html";

    /// <summary>Enough unchanged lines to separate both text hunks.</summary>
    private const string Middle = "\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n";

    /// <summary>The working file's first change.</summary>
    private const string First = "first reviewed change";

    /// <summary>The working file's second change.</summary>
    private const string Last = "later unstaged change";

    /// <summary>Compares retained state, reviews a push and commits a single staged edit.</summary>
    /// <returns>The Master workflow.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewWorkflow() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        var host = node.Settings.Id;
        await PrepareAsync(repository, host);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Desktop", repository.Remote, [new(host, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, host, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0] is { IsOnline: true, AllowsLocalEdits: true } && main.Projects.Selected.HasChanges);
            var model = main.ReviewGit(main.Projects.Selected);
            var review = new GitReviewWindow(model);
            review.Show(window);
            try
            {
                await Wait.UntilAsync(() => !model.Busy);
                await Assert.That(model.Graph).Contains(Topic).Because(model.Status);
                await CompareAsync(model, review);
                await PushAsync(model, review);
                await StageAsync(model, review, main.Projects.Selected, repository);
                await AttributionAsync(model, review, repository);
            }
            finally
            {
                review.Close();
            }
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks collection consent, real worker and human evidence and combined filters.</summary>
    /// <param name="model">Live review.</param>
    /// <param name="window">Review dialog.</param>
    /// <param name="repo">Real checkout.</param>
    /// <returns>Attribution assertions.</returns>
    private static async Task AttributionAsync(GitReviewManager model, GitReviewWindow window, TestRepository repo)
    {
        const int attributionTab = 4;
        const string path = "worker.md";
        const string content = "Release checklist\n";
        const string worker = "Codex";
        window.FindControl<TabControl>(TabName)!.SelectedIndex = attributionTab;
        await Assert.That(model.CollectOrigins).IsFalse();
        model.ToggleOrigins();
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.CollectOrigins).IsTrue().Because(model.Status);
        var start = await Snapshot.RecordAsync(repo.Root, string.Empty, CancellationToken.None);
        repo.Write(path, content);
        var result = await Snapshot.RecordAsync(repo.Root, start, CancellationToken.None);
        File.Delete(Path.Combine(repo.Root, path));
        var actor = new OriginActor(Guid.NewGuid(), Guid.NewGuid(), $"{worker} · Studio PC · Release notes");
        _ = await Merging.MergeAsync(repo.Root, "origin-review", start, result, CancellationToken.None, actor);
        await WorkspaceFiles.SaveAsync(repo.Root, path, content, $"{content}Approved\n", CancellationToken.None);
        await model.RefreshAsync();
        await Pictures.SaveAsync(window, "git-attribution");
        model.OriginWorker = worker;
        model.OriginTask = actor.TaskId.ToString("D");
        await Assert.That(model.Origins).HasSingleItem().Because(model.OriginSummary);
        await Assert.That(model.Origins[0].Kind).IsEqualTo("Worker");
        model.OriginTask = Guid.NewGuid().ToString("D");
        await Assert.That(model.Origins).IsEmpty();
        model.OriginTask = string.Empty;
        model.OriginWorker = string.Empty;
        model.OriginKind = Array.IndexOf(model.OriginKinds, "Human");
        await Assert.That(model.Origins).HasSingleItem();
        await Assert.That(model.Origins[0].Path).IsEqualTo(path);
        model.OriginKind = Array.IndexOf(model.OriginKinds, "Unknown");
        await Assert.That(model.Origins).IsNotEmpty();
        model.ToggleOrigins();
        model.Confirm.Cancel();
        await Assert.That(model.CollectOrigins).IsTrue();
        model.ToggleOrigins();
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.CollectOrigins).IsFalse();
        await Assert.That(await OriginStore.ReadAsync(repo.Root, CancellationToken.None)).IsEmpty();
    }

    /// <summary>Prepares a rewritten topic, a retained turn and unrelated index changes.</summary>
    /// <param name="repo">The local checkout.</param>
    /// <param name="host">The real node identity.</param>
    /// <returns>The fixtures.</returns>
    private static async Task PrepareAsync(TestRepository repo, Guid host)
    {
        _ = await repo.GitAsync("switch", "-c", Topic);
        repo.Write(TestRepository.FileName, $"one{Middle}end\n");
        repo.Write(Page, "<h1>Release notes</h1><p>Initial draft</p>");
        _ = await repo.CommitAsync("First draft", TestRepository.FileName, Page);
        _ = await repo.GitAsync("push", "--set-upstream", "origin", Topic);
        _ = await repo.GitAsync("commit", "--amend", "-m", "Prepare release notes");
        var checkpoint = await TurnCheckpoints.BeginAsync(repo.Root, Guid.NewGuid(), string.Empty, CancellationToken.None, host);
        repo.Write(Page, "<h1>Release notes</h1><p>Reviewed version</p>");
        await TurnCheckpoints.CompleteAsync(repo.Root, checkpoint, CancellationToken.None);
        _ = await repo.GitAsync("add", Page);
        repo.Write(TestRepository.FileName, $"{First}{Middle}{Last}\n");
    }

    /// <summary>Exercises the two comparison sources and visual snapshots.</summary>
    /// <param name="model">The live review.</param>
    /// <param name="window">The review window.</param>
    /// <returns>The comparison checks.</returns>
    private static async Task CompareAsync(GitReviewManager model, GitReviewWindow window)
    {
        await model.CompareAsync();
        await Assert.That(model.Paths).Contains(Page).Because(model.Status);
        await Pictures.SaveAsync(window, "git-comparison");
        model.IgnoreWhitespace = true;
        await Assert.That(model.Lines).IsEmpty();
        model.UseTurn = true;
        await model.CompareAsync();
        await Assert.That(model.ComparePath).IsEqualTo(Page).Because(model.Status);
        await Assert.That(model.Lines).IsNotEmpty();
        var pair = window.FindControl<ReviewPairView>("Pair")!;
        await model.ShowPairAsync(pair.ShowPair);
        await Assert.That(model.Visual).IsTrue().Because(model.Status);
        await Pictures.SaveAsync(window, "git-visual");
        model.ShowText();
        window.FindControl<TabControl>(TabName)!.SelectedIndex = 1;
        await Pictures.SaveAsync(window, "git-history");
    }

    /// <summary>Checks that inspection and cancellation leave the remote untouched.</summary>
    /// <param name="model">The current review.</param>
    /// <param name="window">The review dialog.</param>
    /// <returns>The confirmation checks.</returns>
    private static async Task PushAsync(GitReviewManager model, GitReviewWindow window)
    {
        const int pushTab = 3;
        window.FindControl<TabControl>(TabName)!.SelectedIndex = pushTab;
        await model.InspectLeaseAsync();
        await Assert.That(model.LeaseDetails).Contains(Topic).Because(model.Status);
        model.Confirmation = "main";
        model.Push();
        await Assert.That(model.Confirm.IsOpen).IsFalse();
        model.Confirmation = Topic;
        await Assert.That(model.Status).Contains("Branch confirmed");
        await Assert.That(model.LeaseDetails).Contains("First draft");
        await Pictures.SaveAsync(window, "git-lease");
        model.Push();
        await Assert.That(model.Confirm.IsOpen).IsTrue();
        model.Confirm.Cancel();
        model.Push();
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.Status).Contains("Updated origin").Because(model.Status);
        await Assert.That(model.CanPush).IsFalse();
    }

    /// <summary>Stages and commits only the first hunk while preserving the second and the staged HTML file.</summary>
    /// <param name="model">The review.</param>
    /// <param name="window">The dialog.</param>
    /// <param name="project">The original project review.</param>
    /// <param name="repo">The checkout.</param>
    /// <returns>The partial commit assertions.</returns>
    private static async Task StageAsync(GitReviewManager model, GitReviewWindow window, ProjectViewModel project, TestRepository repo)
    {
        const int stageTab = 2;
        const int expectedHunks = 2;
        window.FindControl<TabControl>(TabName)!.SelectedIndex = stageTab;
        var comments = project.Review;
        comments.Show(TestRepository.FileName, [new(First)]);
        comments.Draft = "Keep this wording";
        comments.Add();
        await Assert.That(comments.Comments).HasSingleItem();
        model.File = TestRepository.FileName;
        await model.LoadHunksAsync();
        await Assert.That(model.Hunks.Length).IsEqualTo(expectedHunks).Because(model.Status);
        await Pictures.SaveAsync(window, "git-hunks");
        model.ApplyHunk();
        await Assert.That(model.Confirm.Text).Contains(First).And.DoesNotContain(Last);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(comments.Comments[0].IsOutdated).IsTrue().Because(model.Status);
        model.Staged = true;
        await model.LoadHunksAsync();
        await Assert.That(model.Hunks).HasSingleItem().Because(model.Status);
        model.Message = "fix: clarify first change";
        await model.PreviewCommitAsync();
        await Assert.That(model.Confirm.IsOpen).IsTrue().Because(model.Status);
        await Assert.That(model.Confirm.Text).Contains(First).And.DoesNotContain(Last);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        var committed = await repo.GitAsync("show", $"HEAD:{TestRepository.FileName}");
        await Assert.That(committed).Contains(First).And.DoesNotContain(Last).Because(model.Status);
        await Assert.That(repo.Read(TestRepository.FileName)).Contains(Last);
        await Assert.That(await repo.GitAsync("diff", "--cached", "--name-only")).IsEqualTo(Page);
    }
}
