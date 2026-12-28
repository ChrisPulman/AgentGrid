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

/// <summary>Verifies an explicitly supplied disposable CLI conversation through a real Master and provider node.</summary>
[NotInParallel]
internal sealed class LiveSessionImportTests
{
    /// <summary>The unique node name within the disposable test profile.</summary>
    private const string Account = "Native session check";

    /// <summary>Upper bound for local discovery and one live provider response.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromMinutes(3);

    /// <summary>Imports the real visible transcript and proves continuity without including the answer in the follow-up.</summary>
    /// <returns>The provider turn.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ResumeNativeConversation() => HeadlessApp.RunAsync(static async () =>
    {
        var kind = Enum.Parse<AgentKind>(Required("PROVIDER"));
        var workspace = Required("WORKSPACE");
        var executable = Required("EXECUTABLE");
        IAgentDriver driver = kind switch
        {
            AgentKind.Claude => new ClaudeDriver(),
            AgentKind.Codex => new CodexDriver(),
            _ => throw new InvalidOperationException("Choose either Claude or Codex."),
        };
        using var folder = new TestFolder();
        const int maximumCpu = 100;
        var settings = new NodeSettings
        {
            Name = "Session node",
            Port = 0,
            DefaultFolder = workspace,
            Limits = new(1, maximumCpu, 0, 1, PermissionLevel.ReadOnly),
            Agents = [new() { Kind = kind, Name = Account, Path = executable }],
        };
        new NodeStore(folder.Path).SaveSettings(settings);
        await using var node = NodeHost.TryStart(folder.Path, [driver], sampler: new FakeSampler())!;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, folder.Path, settings.Id, settings.Name, node.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => IsReady(main), _deadline);
        main.Projects.Open(new(Guid.NewGuid(), "Disposable project", string.Empty, [new(settings.Id, workspace)]));
        await CheckImportAsync(main, store, settings.Id, Account);
    });

    /// <summary>Resumes a deliberately exported CLI transcript on its original paired computer.</summary>
    /// <returns>The remote provider turn.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ResumeExportOnPairedHost() => HeadlessApp.RunAsync(static async () =>
    {
        using var master = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var localHost = new TestNode("Local host");
        var local = new LocalNode(null, localHost.Folder, localHost.Settings.Id, localHost.Settings.Name, localHost.Endpoint)
        {
            LoadRegistry = RegistrySample.LoadAsync,
            Startup = new FakeStartup(),
            Tailnet = new FakeTailnet(),
            Access = new FakeAccess(),
        };
        var store = new MasterStore(master.Path);
        await using var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance);
        main.Ticket = Required("TICKET");
        await main.PairAsync();
        await Assert.That(main.PairingMessage.Contains("was added", StringComparison.Ordinal)).IsTrue();
        var remote = Array.Find([.. main.Hosts], static host => !host.IsLocal)!;
        var name = Required("ACCOUNT");
        await Wait.UntilAsync(() => Array.Exists([.. remote.Nodes], node => node.Name == name && node.IsReady), _deadline);
        main.Projects.Open(new(Guid.NewGuid(), "Exported project", string.Empty, [new(remote.Saved.Id, Required("WORKSPACE"))]));
        await CheckImportAsync(main, store, remote.Saved.Id, name);
        await Assert.That(main.Selected!.HostId).IsEqualTo(remote.Saved.Id);
    });

    /// <summary>Waits for the explicitly configured profile to finish discovery.</summary>
    /// <param name="main">The isolated Master.</param>
    /// <returns>Whether the intended provider is available.</returns>
    private static bool IsReady(MainViewModel main)
    {
        foreach (var node in main.Hosts[0].Nodes)
        {
            if (node.Name == Account && node.IsReady)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads an explicit input without scanning personal histories.</summary>
    /// <param name="name">Setting suffix.</param>
    /// <returns>The requested input.</returns>
    /// <exception cref="InvalidOperationException">A required live input was omitted.</exception>
    private static string Required(string name) => Environment.GetEnvironmentVariable($"AGENTGRID_IMPORT_{name}")
        ?? throw new InvalidOperationException($"Set AGENTGRID_IMPORT_{name} for this explicit test.");

    /// <summary>Reviews and retains a single transcript and checks the real provider's reply.</summary>
    /// <param name="main">The isolated Master.</param>
    /// <param name="store">Its private settings.</param>
    /// <param name="hostId">The original paired computer.</param>
    /// <param name="name">The original account.</param>
    /// <returns>The verification.</returns>
    private static async Task CheckImportAsync(MainViewModel main, MasterStore store, Guid hostId, string name)
    {
        var marker = Required("MARKER");
        var library = main.Sessions;
        library.RefreshAccounts();
        library.Account = Array.Find(library.Accounts, node => node.HostId == hostId && node.Name == name);
        library.Account!.Permission = PermissionLevel.ReadOnly;
        library.Source = Required("TRANSCRIPT");
        await library.PreviewAsync();
        await Assert.That(library.CanResume).IsTrue();
        await Assert.That(library.Selected!.Title.Contains(marker, StringComparison.Ordinal)).IsTrue();
        await Assert.That(library.Selected!.Text.Contains(marker, StringComparison.Ordinal)).IsTrue();
        await Assert.That(store.Load().ImportedSessions).IsEmpty();
        library.ApprovesRetention = true;
        library.Retain();
        library.Search = marker;
        await Assert.That(library.Results.Count).IsEqualTo(1);
        library.Prompt = "Return only the code word from my original session continuity check. Do not use tools or access files.";
        await library.ResumeAsync();
        await Assert.That(library.Status).Contains("sent to its original account");
        await Wait.UntilAsync(() => main.Selected is { IsActive: false }, _deadline);
        await Assert.That(main.Selected!.Main.GetAnswer().Contains(marker, StringComparison.OrdinalIgnoreCase)).IsTrue();
        library.ApprovesDeletion = true;
        library.DeleteSelected();
        await Assert.That(store.Load().ImportedSessions).IsEmpty();
    }
}
