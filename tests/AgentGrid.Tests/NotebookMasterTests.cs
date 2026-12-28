// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks the Master against two separate project nodes and a real Jupyter kernel.</summary>
[NotInParallel]
internal sealed class NotebookMasterTests
{
    /// <summary>The local document.</summary>
    private const string FileName = "analysis.ipynb";

    /// <summary>Tests inert display and separation between approval and persistence.</summary>
    private const string Document = """
        {"nbformat":4,"nbformat_minor":5,"metadata":{"kernelspec":{"name":"untrusted","display_name":"untrusted"}},"cells":[
        {"id":"intro","cell_type":"markdown","metadata":{},"source":["# Review"]},
        {"id":"total","cell_type":"code","metadata":{},"execution_count":3,
        "source":["from pathlib import Path\n","print(Path.cwd().name, 20 + 22)"],
        "outputs":[{"output_type":"stream","name":"stdout","text":"old result"}]}]}
        """;

    /// <summary>Checks inert navigation and approval invalidation even without an installed kernel.</summary>
    /// <returns>The Master checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ConsentWorkflow() => HeadlessApp.RunAsync(static () => ReviewAsync(null));

    /// <summary>Runs a cell remotely and verifies the confirmed result on the local disk.</summary>
    /// <returns>The real interpreter workflow.</returns>
    [Test]
    internal async Task ExecuteRemotely()
    {
        var interpreter = Environment.GetEnvironmentVariable("AGENTGRID_NOTEBOOK_PYTHON");
        if (string.IsNullOrEmpty(interpreter))
        {
            Skip.Test("Set AGENTGRID_NOTEBOOK_PYTHON to an interpreter with jupyter_client and ipykernel.");
            return;
        }

        await HeadlessApp.RunAsync(() => ReviewAsync(interpreter));
    }

    /// <summary>Creates a running isolated Master with two project locations.</summary>
    /// <param name="interpreter">The external test interpreter, or null for inert review.</param>
    /// <returns>The running workflow.</returns>
    private static async Task ReviewAsync(string? interpreter)
    {
        await using var profile = new PreviewFolder();
        await using var source = new PreviewFolder();
        await using var replica = new PreviewFolder();
        await using var local = new TestNode("Desktop");
        await using var remote = new TestNode("Compute");
        remote.Store.SaveSettings(remote.Settings with { Limits = remote.Settings.Limits with { MaxPermission = PermissionLevel.Full } });
        await remote.RestartAsync();
        TerminalConsent.Set(remote.Folder, replica.Path, string.Empty, true);
        await File.WriteAllTextAsync(Path.Combine(source.Path, FileName), Document);
        var project = new ProjectInfo(Guid.NewGuid(), "Notebook review", string.Empty, [new(local.Settings.Id, source.Path), new(remote.Settings.Id, replica.Path)]);
        var store = new MasterStore(profile.Path);
        var endpoint = remote.Endpoint;
        var server = remote.Settings;
        store.Save(new() { Hosts = [new(server.Id, server.Name, "127.0.0.1", endpoint.Port, endpoint.Fingerprint, endpoint.Token)], Projects = [project], ProjectId = project.Id });
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var host = new LocalNode(null, local.Folder, local.Settings.Id, local.Settings.Name, local.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, host, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.FindHost(local.Settings.Id)?.AllowsLocalEdits == true && main.FindHost(remote.Settings.Id)?.IsOnline == true);
            await main.Board.OpenFileAsync(FileName);
            var file = main.Board.Active.Selected!.Resource;
            await file.PreviewAsync();
            await Assert.That(file.Notebook).IsNotNull().Because(file.Status);
            var pane = file.Notebook!;
            pane.Place = Array.Find(pane.Places, place => place.HostId == remote.Settings.Id);
            pane.Interpreter = interpreter ?? "unused";
            await Assert.That(pane.Place?.Path).IsEqualTo(replica.Path);
            await ReviewConsentAsync(main, pane, window);
            if (interpreter is not null)
            {
                await ExecuteAsync(main, file, pane, source.Path, replica.Path);
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Ensures navigation, cancellation and changed selections cannot run a cell.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="pane">The notebook view model.</param>
    /// <param name="window">The running window.</param>
    /// <returns>Checks on execution consent.</returns>
    private static async Task ReviewConsentAsync(MainViewModel main, NotebookPane pane, MainWindow window)
    {
        await Assert.That(pane.Kernel).IsEqualTo("python3");
        await Assert.That(pane.CanRun).IsFalse();
        pane.SelectedIndex = 1;
        await Assert.That(pane.Saved).Contains("old result");
        await Assert.That(pane.CanRun).IsTrue();
        window.UpdateLayout();
        var rendered = false;
        foreach (var view in window.GetVisualDescendants())
        {
            rendered |= view is NotebookView { IsEffectivelyVisible: true };
        }

        await Assert.That(rendered).IsTrue();
        await Pictures.SaveAsync(window, "notebook-review");
        pane.RequestRun();
        await Assert.That(main.Confirm.Text).Contains(pane.Source);
        main.Confirm.Cancel();
        await Assert.That(pane.HasSession).IsFalse();
        pane.RequestRun();
        pane.SelectedIndex = 0;
        main.Confirm.Accept();
        await Assert.That(pane.HasSession).IsFalse();
        pane.SelectedIndex = 1;
    }

    /// <summary>Checks remote execution and two-stage persistence.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="file">The editor buffer.</param>
    /// <param name="pane">The notebook pane.</param>
    /// <param name="source">The local project.</param>
    /// <param name="replica">The selected execution directory.</param>
    /// <returns>The execution and persistence checks.</returns>
    private static async Task ExecuteAsync(MainViewModel main, WorkspaceResource file, NotebookPane pane, string source, string replica)
    {
        pane.RequestRun();
        main.Confirm.Accept();
        const int minutes = 2;
        await Wait.UntilAsync(() => !pane.Running, TimeSpan.FromMinutes(minutes));
        await Assert.That(pane.HasResult).IsTrue().Because(pane.Status);
        var expected = $"{Path.GetFileName(replica)} 42";
        await Assert.That(pane.Result).Contains(expected);
        await Assert.That(file.Text).IsEqualTo(Document);
        pane.Apply();
        await Assert.That(file.Dirty).IsTrue();
        var path = Path.Combine(source, FileName);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Document);
        await file.SaveAsync();
        await Assert.That(file.Dirty).IsFalse();
        await main.Board.ClosePageAsync();
        await Assert.That(pane.HasSession).IsFalse();
        var saved = NotebookDocument.Parse(await File.ReadAllTextAsync(path));
        await Assert.That(saved.Cells[1].Output).Contains(expected);
        await Assert.That(saved.Cells[1].ExecutionCount).IsEqualTo(1);
    }
}
