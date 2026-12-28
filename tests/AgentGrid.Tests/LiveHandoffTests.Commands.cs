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

namespace AgentGrid.Tests;

/// <summary>Opt-in native command checks using a disposable project and isolated Master.</summary>
internal sealed partial class LiveHandoffTests
{
    /// <summary>Checks native command selection and completion on installed local accounts.</summary>
    /// <param name="kind">Provider under test.</param>
    /// <returns>The live command.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude)]
    [Arguments(AgentKind.Codex)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeProviderCommands(AgentKind kind) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var project = await TestRepository.CreateAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        const int MaximumCpu = 100;
        var settings = new NodeSettings { Name = "Command test", Port = 0, DefaultFolder = project.Root, Limits = new(1, MaximumCpu, 0, 1, PermissionLevel.ReadOnly) };
        new NodeStore(folder.Path).SaveSettings(settings);
        IAgentDriver driver = kind == AgentKind.Codex ? new CodexDriver() : new ClaudeDriver();
        await using var node = NodeHost.TryStart(folder.Path, [driver], sampler: new FakeSampler())!;
        await using var main = CreateMaster(folder, settings, node, new(folder.Path), themes);
        await Wait.UntilAsync(() => Find(main, kind) is not null, _deadline);
        main.Projects.Open(new(Guid.NewGuid(), "Command check", string.Empty, [new(settings.Id, project.Root)]));
        SelectLeader(main, Find(main, kind)!);
        if (kind == AgentKind.Codex)
        {
            await CompactThroughComposerAsync(main);
            return;
        }

        main.Composer.Prompt = "/context";
        await Assert.That(main.ProviderCommands.Matches).IsNotEmpty();
        await main.SendAsync();
        await Assert.That(main.Error).IsEmpty();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false }, _deadline);
        await Assert.That(main.Selected!.Main.Phase).IsEqualTo(RunPhase.Completed);
        var answer = main.Selected.Main.GetAnswer();
        await Assert.That(answer.Contains("token", StringComparison.OrdinalIgnoreCase)).IsTrue();
    });

    /// <summary>Verifies the native thread and rejects unsupported compaction input before dispatch.</summary>
    /// <param name="main">Test Master.</param>
    /// <returns>The verified turn.</returns>
    private static async Task CompactThroughComposerAsync(MainViewModel main)
    {
        const string Command = "/compact";
        main.Composer.Prompt = Command;
        await main.SendAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo(Command);
        await Assert.That(main.Threads).IsEmpty();
        main.Composer.Prompt = "Remember the word SUNFLOWER in this session. Reply READY without using tools or files.";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false }, _deadline);
        var thread = main.Selected!;
        var session = thread.Session;
        await Assert.That(session.Length > 0).IsTrue();
        main.Composer.Prompt = Command;
        await main.SendAsync();
        await Assert.That(main.Error).IsEmpty();
        await Wait.UntilAsync(() => !thread.IsActive, _deadline);
        await Assert.That(thread.Session == session).IsTrue();
        await Assert.That(thread.Main.GetAnswer().Contains("Codex compacted", StringComparison.Ordinal)).IsTrue();
    }
}
