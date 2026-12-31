// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises explicit provider selection using real CLI accounts and an isolated Master.</summary>
[NotInParallel]
internal sealed partial class LiveHandoffTests
{
    /// <summary>Time allowed for discovery or an individual provider turn.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromMinutes(3);

    /// <summary>Checks native continuation followed by a portable transfer without sharing provider session IDs.</summary>
    /// <returns>The live turns.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SwitchBetweenLocalProviders() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var project = await TestRepository.CreateAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        const int maximumCpu = 100;
        var settings = new NodeSettings { Name = "Handoff computer", Port = 0, DefaultFolder = project.Root, Limits = new(1, maximumCpu, 0, 1, PermissionLevel.ReadOnly) };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var node = NodeHost.TryStart(folder.Path, [new ClaudeDriver(), new CodexDriver()], sampler: new FakeSampler())!;
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => Find(main, AgentKind.Claude) is not null && Find(main, AgentKind.Codex) is not null, _deadline);
        main.Projects.Open(new(Guid.NewGuid(), "Disposable project", string.Empty, [new(settings.Id, project.Root)]));
        var claude = Find(main, AgentKind.Claude)!;
        var codex = Find(main, AgentKind.Codex)!;
        foreach (var candidate in main.Hosts[0].Nodes)
        {
            candidate.Permission = PermissionLevel.ReadOnly;
            candidate.IsWorker = false;
        }

        if (!claude.IsOrchestrator)
        {
            main.ToggleOrchestrator(claude);
        }

        if (!codex.IsOrchestrator)
        {
            main.ToggleOrchestrator(codex);
        }

        await ExerciseAsync(main, claude, codex);
    });

    /// <summary>Finds a ready local account.</summary>
    /// <param name="main">The isolated Master.</param>
    /// <param name="kind">The requested agent.</param>
    /// <returns>The first matching account.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static NodeViewModel? Find(MainViewModel main, AgentKind kind) =>
        Array.Find([.. main.Hosts[0].Nodes], node => node.Agent.Kind == kind && node.IsReady);

    /// <summary>Checks the selected account, native session and visible facts at each step.</summary>
    /// <param name="main">The isolated Master.</param>
    /// <param name="claude">The Claude account.</param>
    /// <param name="codex">The Codex account.</param>
    /// <returns>The assertions.</returns>
    private static async Task ExerciseAsync(MainViewModel main, NodeViewModel claude, NodeViewModel codex)
    {
        var marker = Guid.NewGuid().ToString("N");
        main.Composer.Prompt = $"Remember the test word {marker} in this conversation only. Reply READY. Do not call tools or use files.";
        await main.SendAsync();
        var source = main.Selected!;
        await Wait.UntilAsync(() => !source.IsActive, _deadline);
        const string fact = "The observatory panels use cobalt ceramic insulation.";
        main.Memory.Fact = fact;
        main.Memory.ApprovesFact = true;
        await main.Memory.RememberAsync();
        await Assert.That(main.Memory.ApprovesFact).IsFalse();
        main.Memory.Search = "observatory panels";
        await main.Memory.SearchAsync();
        await Assert.That(main.Memory.Result).Contains(fact);
        await CheckContinuationAsync(main, source, claude, codex, marker, sharedMemory: true);
        main.Memory.Search = "observatory panels";
        await main.Memory.SearchAsync();
        await Assert.That(main.Memory.Result).Contains(fact);
    }

    /// <summary>Exercises native and portable continuation on the selected conversation.</summary>
    /// <param name="main">The Master after any restart.</param>
    /// <param name="source">The retained thread.</param>
    /// <param name="claude">The Claude account.</param>
    /// <param name="codex">The Codex account.</param>
    /// <param name="marker">The original word, omitted from both follow-ups.</param>
    /// <param name="sharedMemory">The local memory choice made when starting the task.</param>
    /// <returns>The assertions.</returns>
    private static async Task CheckContinuationAsync(MainViewModel main, ThreadViewModel source, NodeViewModel claude, NodeViewModel codex, string marker, bool sharedMemory)
    {
        var leader = source.Leader!;
        var first = Array.Find([.. main.Orchestrators], node => node.HostId == leader.HostId && node.InstallationId == leader.InstallationId);
        await Assert.That(first).IsNotNull();
        var other = first!.Agent.Kind == AgentKind.Claude ? codex : claude;
        var native = source.Session;
        await Assert.That(native.Length).IsGreaterThan(0);
        var form = source.Branching;
        form.Open(handoff: true);
        await Assert.That(source.SharedMemory).IsEqualTo(sharedMemory);
        await Assert.That(source.AllowCloudMemory).IsFalse();
        await Assert.That(form.SharedMemory).IsEqualTo(sharedMemory);
        await Assert.That(form.AllowCloudMemory).IsFalse();
        await Assert.That(source.HostId).IsEqualTo(first.HostId);
        form.Destination = first;
        await Assert.That(form.UsesNative).IsTrue();
        form.Prompt = "Reply with only the original test word. Do not call tools or use files.";
        await form.StartAsync();
        await Assert.That(form.Message).IsEmpty();
        await Wait.UntilAsync(() => !source.IsActive, _deadline);
        await Assert.That(source.Main.GetAnswer().Contains(marker, StringComparison.OrdinalIgnoreCase)).IsTrue();
        var summary = Guid.NewGuid().ToString("N");
        form.Open(handoff: true);
        form.Destination = other;
        await Assert.That(form.SharedMemory).IsEqualTo(sharedMemory);
        await Assert.That(form.AllowCloudMemory).IsFalse();
        form.Summary = $"The additional review word is {summary}.";
        await Assert.That(form.UsesNative).IsFalse();
        await Assert.That(form.Preview.Contains(native, StringComparison.Ordinal)).IsFalse();
        form.Prompt = "Reply with the original test word and the additional review word. Do not call tools or use files.";
        await form.StartAsync();
        await Assert.That(form.Message).IsEmpty();
        await Wait.UntilAsync(() => !source.IsActive, _deadline);
        await Assert.That(main.Selected).IsEqualTo(source);
        await Assert.That(source.Leader!.InstallationId).IsEqualTo(other.InstallationId);
        await Assert.That(source.SharedMemory).IsEqualTo(sharedMemory);
        await Assert.That(source.AllowCloudMemory).IsFalse();
        await Assert.That(source.Main.GetAnswer().Contains(marker, StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(source.Main.GetAnswer().Contains(summary, StringComparison.OrdinalIgnoreCase)).IsTrue();
    }
}
