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

/// <summary>Opt-in verification of native child reporting through an isolated Master.</summary>
internal sealed partial class LiveHandoffTests
{
    /// <summary>Asks one signed-in provider for a single native child without grid workers.</summary>
    /// <param name="kind">The local provider under test.</param>
    /// <returns>The live provider turn.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Claude)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LocalNativeChild(AgentKind kind) => ExerciseChildAsync(kind, false);

    /// <summary>Exercises targeted control without cancelling the parent.</summary>
    /// <param name="kind">Local provider.</param>
    /// <returns>The live control checks.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Claude)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ControlLocalChild(AgentKind kind) => ExerciseChildAsync(kind, true);

    /// <summary>Drives an isolated task through a read-only provider.</summary>
    /// <param name="kind">Provider to select.</param>
    /// <param name="control">Whether to challenge child controls.</param>
    /// <returns>Live checks.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task ExerciseChildAsync(AgentKind kind, bool control) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var project = await TestRepository.CreateAsync();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        const int MaximumCpu = 100;
        var settings = new NodeSettings { Name = "Child test", Port = 0, DefaultFolder = project.Root, Limits = new(1, MaximumCpu, 0, 1, PermissionLevel.ReadOnly) };
        new NodeStore(folder.Path).SaveSettings(settings);
        IAgentDriver driver = kind == AgentKind.Codex ? new CodexDriver() : new ClaudeDriver();
        await using var node = NodeHost.TryStart(folder.Path, [driver], sampler: new FakeSampler())!;
        await using var main = CreateMaster(folder, settings, node, new(folder.Path), themes);
        await Wait.UntilAsync(() => Find(main, kind) is not null, _deadline);
        main.Projects.Open(new(Guid.NewGuid(), "Native child test", string.Empty, [new(settings.Id, project.Root)]));
        SelectLeader(main, Find(main, kind)!);
        var task = control
            ? "Ask the child to write 50 short sentences about orchids with no tools. Wait up to 10 seconds for a reply. Do not retry. Reply ORCHID after that even if the child was stopped. "
            : "Ask the child to reply ORCHID without any tools. Wait for the child, then reply with its word. ";
        const string Request = "Use your provider's own Agent or spawn_agent tool to create exactly one native child. ";
        main.Composer.Prompt = $"{Request}{task}Do not use grid workers, files, commands, network or any other tools.";
        await main.SendAsync();
        var thread = main.Selected!;
        if (control)
        {
            await ControlAsync(thread, kind);
        }

        await Wait.UntilAsync(() => !thread.IsActive, _deadline);
        await Assert.That(thread.Lanes).HasSingleItem();
        await Assert.That(thread.Main.GetAnswer()).Contains("ORCHID");
        await Assert.That(thread.Main.HasNativeChildren).IsTrue();
        foreach (var child in thread.Main.NativeChildren)
        {
            await Assert.That(child.CanStop).IsFalse();
            await Assert.That(child.CanFollowUp).IsFalse();
        }
    });

    /// <summary>Requests control while the child is active.</summary>
    /// <param name="thread">Master conversation.</param>
    /// <param name="kind">Selected provider.</param>
    /// <returns>Command confirmations.</returns>
    private static async Task ControlAsync(ThreadViewModel thread, AgentKind kind)
    {
        await Wait.UntilAsync(() => thread.Main.SelectedChild is { CanStop: true } || !thread.IsActive, _deadline);
        var child = thread.Main.SelectedChild!;
        await Assert.That(child.CanStop).IsTrue();
        if (kind == AgentKind.Codex)
        {
            await Assert.That(child.CanFollowUp).IsFalse();
        }

        await child.StopAsync();
        await Assert.That(child.Message).IsEqualTo("Stop requested.");
        await Wait.UntilAsync(() => !child.CanStop, _deadline);
    }
}
