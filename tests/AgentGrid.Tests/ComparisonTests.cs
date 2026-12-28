// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises explicit comparison through the Master and a real local host.</summary>
[NotInParallel]
internal sealed class ComparisonTests
{
    /// <summary>The identical request given to both candidates.</summary>
    private const string Prompt = "Suggest an independent implementation of the reviewed request.";

    /// <summary>The accepted candidate's file content.</summary>
    private const string Chosen = "chosen implementation\n";

    /// <summary>The sibling candidate's file content.</summary>
    private const string Alternative = "alternative implementation\n";

    /// <summary>The number of independent installations on this computer.</summary>
    private const int CandidateCount = 2;

    /// <summary>The screenshot window width.</summary>
    private const int PictureWidth = 1100;

    /// <summary>The screenshot window height.</summary>
    private const int PictureHeight = 780;

    /// <summary>Dispatches identical prompts to selected installations and applies only the reviewed worktree.</summary>
    /// <returns>The dispatch, rendering and Git assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RunsAndAppliesIndependentCandidates() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var claude = new FakeDriver { Kind = AgentKind.Claude };
        var codex = new FakeDriver { Kind = AgentKind.Codex };
        const int maximumCpu = 100;
        var settings = new NodeSettings
        {
            Name = "Comparison computer",
            Port = 0,
            DefaultFolder = repository.Root,
            Limits = new(CandidateCount, maximumCpu, 0, 1, PermissionLevel.AutoEdit),
            Agents =
            [
                new() { Kind = AgentKind.Claude, Name = "Comparison Claude", Path = "fake-claude" },
                new() { Kind = AgentKind.Codex, Name = "Comparison Codex", Path = "fake-codex" },
            ],
        };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var node = NodeHost.TryStart(folder.Path, [claude, codex], sampler: new FakeSampler())!;
        var project = new ProjectInfo(Guid.NewGuid(), "Comparison project", repository.Remote, [new(settings.Id, repository.Root)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, node.Endpoint);
        Guid sourceId;
        await using (var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance))
        {
            await Wait.UntilAsync(() => main.Hosts.Count == 1 && main.Hosts[0].Nodes.Count == CandidateCount
                && Array.TrueForAll([.. main.Hosts[0].Nodes], static candidate => candidate.IsReady));
            foreach (var candidate in main.Hosts[0].Nodes)
            {
                candidate.Permission = PermissionLevel.AutoEdit;
                candidate.IsWorker = false;
                if (!candidate.IsOrchestrator)
                {
                    main.ToggleOrchestrator(candidate);
                }
            }

            await Assert.That(main.Orchestrators.Count).IsEqualTo(CandidateCount);
            main.Composer.Prompt = "Review the original implementation.";
            await main.SendAsync();
            var source = main.Selected!;
            await Wait.UntilAsync(() => !source.IsActive);
            await VerifyFailureAsync(source, claude, codex);
            await ExerciseAsync(repository, source, claude, codex);
            await Assert.That(main.Threads.Contains(source)).IsTrue();
            sourceId = source.TaskId;
        }

        await using var restored = new MainViewModel(store, store.Load(), themes, new(null, folder.Path, settings.Id, settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        await VerifyRestoredAsync(restored, sourceId);
    });

    /// <summary>Checks that restarting the Master retains candidates and requires fresh approval.</summary>
    /// <param name="main">The reopened Master.</param>
    /// <param name="sourceId">The original conversation.</param>
    /// <returns>The keyboard, persistence and selection checks.</returns>
    private static async Task VerifyRestoredAsync(MainViewModel main, Guid sourceId)
    {
        await Wait.UntilAsync(() => main.Orchestrators.Count == CandidateCount);
        var source = Array.Find([.. main.Threads], thread => thread.TaskId == sourceId)!;
        main.Open(source);
        var model = source.Branching.Comparison;
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            window.UpdateLayout();
            var action = window.FindDescendantOfType<BranchView>()!.FindControl<Button>("CompareAgents")!;
            await Assert.That(action.Focus()).IsTrue();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(model.IsOpen).IsTrue();
            await Assert.That(model.HasRun).IsTrue();
            await Assert.That(model.Candidates.Length).IsEqualTo(CandidateCount);
            await Assert.That(Array.TrueForAll(model.Candidates, static item => item.HasThread && !item.CanApply && Directory.Exists(item.Folder))).IsTrue();
            await model.Candidates[0].RefreshAsync();
            await model.Candidates[1].RefreshAsync();
            await Assert.That(model.Candidates[0].Diff).Contains(Chosen.TrimEnd());
            await Assert.That(model.Candidates[1].Diff).Contains(Alternative.TrimEnd());
            await Assert.That(model.Candidates[1].Message).Contains("local changes");
            await Assert.That(model.Candidates[1].CanApply).IsFalse();
            await Pictures.SaveAsync(window, "comparison-restored");
            model.NewComparison();
            await Assert.That(model.HasRun).IsFalse();
            await model.StartAsync();
            await Assert.That(model.Message).Contains("at least two");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>A provider refusal leaves the other provider's changes reviewable.</summary>
    /// <param name="source">The original conversation.</param>
    /// <param name="claude">The provider that refuses.</param>
    /// <param name="codex">The provider that succeeds.</param>
    /// <returns>The partial failure assertions.</returns>
    private static async Task VerifyFailureAsync(ThreadViewModel source, FakeDriver claude, FakeDriver codex)
    {
        var model = source.Branching.Comparison;
        model.Toggle();
        foreach (var item in model.Candidates)
        {
            item.Selected = true;
        }

        model.Prompt = "Show a partial result.";
        claude.Failure = RunFailure.Refused;
        Configure(codex, Alternative);
        await model.StartAsync();
        await Wait.UntilAsync(() => Array.TrueForAll(model.Candidates, static item => item.Thread is { IsActive: false }));
        var failed = Array.Find(model.Candidates, static item => item.Thread!.Main.Phase == RunPhase.Failed)!;
        var completed = Array.Find(model.Candidates, static item => item.Thread!.Main.Phase == RunPhase.Completed)!;
        await Assert.That(failed).IsNotNull();
        await Assert.That(completed).IsNotNull();
        await completed.RefreshAsync();
        await Assert.That(completed.Diff).Contains(Alternative.TrimEnd());
        await Assert.That(completed.CanApply).IsTrue();
        await Assert.That(Directory.Exists(failed.Folder)).IsTrue();
        claude.Failure = RunFailure.None;
        model.NewComparison();
        model.Toggle();
        await Assert.That(Directory.Exists(completed.Folder)).IsTrue();
    }

    /// <summary>Runs the two choices and checks the delivered requests.</summary>
    /// <param name="repository">The comparison source.</param>
    /// <param name="source">The original task.</param>
    /// <param name="claude">The first provider.</param>
    /// <param name="codex">The second provider.</param>
    /// <returns>The routing assertions.</returns>
    private static async Task ExerciseAsync(TestRepository repository, ThreadViewModel source, FakeDriver claude, FakeDriver codex)
    {
        var original = repository.Read(TestRepository.FileName);
        var model = source.Branching.Comparison;
        model.Toggle();
        await Assert.That(model.Candidates.Length).IsEqualTo(CandidateCount);
        foreach (var candidate in model.Candidates)
        {
            candidate.Selected = true;
        }

        var firstIsClaude = model.Candidates[0].Profile!.Name == "Comparison Claude";
        Configure(claude, firstIsClaude ? Chosen : Alternative);
        Configure(codex, firstIsClaude ? Alternative : Chosen);
        model.Prompt = Prompt;
        await model.StartAsync();
        var first = model.Candidates[0];
        var second = model.Candidates[1];
        await Assert.That(first.Thread).IsNotNull();
        await Assert.That(second.Thread).IsNotNull();
        var firstThread = first.Thread!;
        var secondThread = second.Thread!;
        await Wait.UntilAsync(() => !firstThread.IsActive && !secondThread.IsActive);
        await Assert.That(first.Folder).IsNotEqualTo(second.Folder);
        await Assert.That(first.Folder).IsNotEqualTo(repository.Root);
        await Assert.That(second.Folder).IsNotEqualTo(repository.Root);
        await Assert.That(firstThread.TaskId).IsNotEqualTo(secondThread.TaskId);
        await Assert.That(firstThread.TaskId).IsNotEqualTo(source.TaskId);
        var firstRequests = Array.FindAll(claude.Requests.ToArray(), static request => request.Prompt.Contains(Prompt, StringComparison.Ordinal));
        var secondRequests = Array.FindAll(codex.Requests.ToArray(), static request => request.Prompt.Contains(Prompt, StringComparison.Ordinal));
        await Assert.That(firstRequests.Length).IsEqualTo(1);
        await Assert.That(secondRequests.Length).IsEqualTo(1);
        await Assert.That(firstRequests[0].InstallationId).IsNotEqualTo(secondRequests[0].InstallationId);
        await Assert.That(firstRequests[0].WorkingDirectory).IsNotEqualTo(secondRequests[0].WorkingDirectory);
        await Assert.That(new[] { first.Folder, second.Folder }).Contains(firstRequests[0].WorkingDirectory).And.Contains(secondRequests[0].WorkingDirectory);
        await Assert.That(firstRequests[0].SessionId).IsEmpty();
        await Assert.That(secondRequests[0].SessionId).IsEmpty();
        await Assert.That(firstThread.Prompt).IsEqualTo(Prompt);
        await Assert.That(secondThread.Prompt).IsEqualTo(Prompt);
        await first.RefreshAsync();
        await second.RefreshAsync();
        await Assert.That(first.Diff).Contains(Chosen.TrimEnd()).And.DoesNotContain(Alternative.TrimEnd());
        await Assert.That(second.Diff).Contains(Alternative.TrimEnd()).And.DoesNotContain(Chosen.TrimEnd());
        await Assert.That(first.CanApply).IsTrue();
        await Assert.That(second.CanApply).IsTrue();
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(original);
        await Assert.That(await repository.GitAsync("status", "--porcelain")).IsEmpty();
        await ReviewAsync(repository, source);
    }

    /// <summary>Writes the proposed implementation inside the provider's own turn.</summary>
    /// <param name="driver">The installed provider.</param>
    /// <param name="proposal">The candidate change.</param>
    private static void Configure(FakeDriver driver, string proposal)
    {
        driver.UsageReport = new(1, 1);
        driver.Respond = request =>
        {
            File.WriteAllText(Path.Combine(request.WorkingDirectory, TestRepository.FileName), proposal);
            return "Updated the example file.";
        };
    }

    /// <summary>Renders the comparison and approves a single result.</summary>
    /// <param name="repository">The original repository.</param>
    /// <param name="source">The source conversation.</param>
    /// <returns>The rendered comparison and approval assertions.</returns>
    private static async Task ReviewAsync(TestRepository repository, ThreadViewModel source)
    {
        var model = source.Branching.Comparison;
        var first = model.Candidates[0];
        var second = model.Candidates[1];
        var window = new Window { Content = new ThreadView { DataContext = source }, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "comparison-candidates");
        }
        finally
        {
            window.Close();
        }

        await first.ApplyAsync();
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(Chosen);
        await Assert.That(await repository.GitAsync("diff", "--cached")).Contains(Chosen.TrimEnd()).And.DoesNotContain(Alternative.TrimEnd());
        await Assert.That(await repository.GitAsync("diff")).IsEmpty();
        await Assert.That(Directory.Exists(first.Folder)).IsTrue();
        await Assert.That(Directory.Exists(second.Folder)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(second.Folder, TestRepository.FileName))).IsEqualTo(Alternative);
    }
}
