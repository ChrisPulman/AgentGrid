// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises an external assistant against a real Master and paired host.</summary>
internal sealed class McpMasterTests
{
    /// <summary>New work operation.</summary>
    private const string Launch = "tasks_launch";

    /// <summary>Public observation operation.</summary>
    private const string Events = "tasks_events";

    /// <summary>Project discovery.</summary>
    private const string Projects = "projects_list";

    /// <summary>Empty arguments.</summary>
    private const string Empty = "{}";

    /// <summary>An empty profile cannot authorize any assistant.</summary>
    /// <returns>The window checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RequiresProject() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var window = new McpWindow(main.Access);
        window.Show();
        try
        {
            var editor = (McpAccessViewModel)window.DataContext!;
            editor.Refresh();
            await Assert.That(editor.HasTarget).IsFalse();
            await Assert.That(window.FindControl<CheckBox>("McpConsent")!.IsEnabled).IsFalse();
            await Assert.That(() => main.Access.Grant("Reader", false, false, true, false)).Throws<InvalidOperationException>();
            await Assert.That(main.Access.Clients).IsEmpty();
            await Pictures.SaveAsync(window, "mcp-empty");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Creates two isolated clients and verifies a read-only session end to end.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClientIsolation() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Release review", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady && main.McpTarget() is not null);
        var window = new McpWindow(main.Access);
        window.Show();
        try
        {
            var editor = (McpAccessViewModel)window.DataContext!;
            editor.Refresh();
            editor.Name = "Release assistant";
            editor.Launch = true;
            editor.MessageTasks = true;
            editor.Grant();
            await Assert.That(editor.Clients).IsEmpty();
            await Pictures.SaveAsync(window, "mcp-consent");
            editor.Consent = true;
            editor.Grant();
            var owner = editor.Configuration;
            editor.ClearConfiguration();
            var arguments = $$$"""{"projectId":"{{{project.Id}}}","requestId":"{{{Guid.NewGuid()}}}","prompt":"Private review brief"}""";
            node.Driver.Answers.Enqueue("Review finished");
            var result = await CallAsync(owner, Launch, arguments);
            await Assert.That(await CallAsync(owner, Launch, arguments)).IsEqualTo(result);
            using var receipt = JsonDocument.Parse(result);
            var task = receipt.RootElement.GetProperty("taskId").GetGuid();
            await Wait.UntilAsync(() => main.Threads.Count == 1 && main.Threads[0].Main.Phase == RunPhase.Completed);
            main.Selected = main.Threads[0];
            await Assert.That(node.Driver.Requests).HasSingleItem();
            await Assert.That(node.Driver.Requests.ToArray()[0].Permission).IsEqualTo(PermissionLevel.ReadOnly);
            await InspectAsync(window, editor, task, arguments);
            await VerifySteeringAsync(main, node, owner, project.Id);
            var audit = await File.ReadAllTextAsync(Path.Combine(folder.Path, "mcp-audit.log"));
            await Assert.That(audit).DoesNotContain("Private review brief");
            await Assert.That(audit).DoesNotContain(Credentials(owner).Secret);
            await Assert.That(audit).Contains("Revoked");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Confirms that only the launching client can steer ongoing work.</summary>
    /// <param name="main">Master session.</param>
    /// <param name="node">Paired host.</param>
    /// <param name="owner">Client that launched the task.</param>
    /// <param name="project">Project scope.</param>
    /// <returns>The checks.</returns>
    private static async Task VerifySteeringAsync(MainViewModel main, TestNode node, string owner, Guid project)
    {
        const string message = "tasks_message";
        node.Driver.IsStuck = true;
        var arguments = $$$"""{"projectId":"{{{project}}}","requestId":"{{{Guid.NewGuid()}}}","prompt":"Inspect the API"}""";
        using var receipt = JsonDocument.Parse(await CallAsync(owner, Launch, arguments));
        var task = receipt.RootElement.GetProperty("taskId").GetGuid();
        await Wait.UntilAsync(() => node.Driver.Requests.Count > 1);
        var outsider = main.Access.Grant("Other assistant", true, true, true, false);
        var steer = $$$"""{"taskId":"{{{task}}}","requestId":"{{{Guid.NewGuid()}}}","prompt":"Focus on documentation"}""";
        await Assert.That(async () => await CallAsync(outsider, message, steer)).Throws<InvalidOperationException>();
        var reply = await CallAsync(owner, message, steer);
        await Assert.That(await CallAsync(owner, message, steer)).IsEqualTo(reply);
        await Assert.That(reply).Contains(task.ToString());
        main.Hosts[0].Link.CancelRun(task);
    }

    /// <summary>Checks scoping at the pipe boundary and permission filtering through stdio.</summary>
    /// <param name="window">Consent window.</param>
    /// <param name="editor">Client controls.</param>
    /// <param name="task">Explicitly shared task.</param>
    /// <param name="arguments">A valid but unauthorized request.</param>
    /// <returns>The checks.</returns>
    private static async Task InspectAsync(McpWindow window, McpAccessViewModel editor, Guid task, string arguments)
    {
        editor.Refresh();
        editor.UseReadOnly();
        editor.IncludeSelected = true;
        editor.Name = "Read-only reviewer";
        editor.Consent = true;
        editor.Grant();
        var viewer = editor.Configuration;
        editor.ClearConfiguration();
        var list = await CallAsync(viewer, Projects, Empty);
        await Assert.That(list).Contains(task.ToString());
        await Assert.That(list).DoesNotContain("folder");
        var target = $$$"""{"taskId":"{{{task}}}"}""";
        var snapshot = await CallAsync(viewer, Events, target);
        await Assert.That(snapshot).Contains("Review finished");
        await Assert.That(async () => await CallAsync(viewer, Launch, arguments)).Throws<InvalidOperationException>();
        await Assert.That(async () => await CallAsync(viewer, Events, $$$"""{"taskId":"{{{Guid.NewGuid()}}}"}""")).Throws<InvalidOperationException>();
        await Assert.That(async () => await CallAsync(viewer, Projects, """{"tools":["shell"]}""")).Throws<InvalidOperationException>();
        await CheckStdioAsync(viewer);
        window.FindControl<TabControl>("McpTabs")!.SelectedIndex = 1;
        editor.SelectedClient = editor.Clients[^1];
        await Pictures.SaveAsync(window, "mcp-clients");
        editor.Revoke();
        await Assert.That(async () => await CallAsync(viewer, Events, target)).Throws<InvalidOperationException>();
    }

    /// <summary>Checks negotiation and a real permission-filtered discovery response.</summary>
    /// <param name="config">Client configuration.</param>
    /// <returns>The checks.</returns>
    private static async Task CheckStdioAsync(string config)
    {
        using var input = new StringReader("""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"viewer","version":"1"}}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}
            {"jsonrpc":"2.0","id":2,"method":"tools/list"}
            """);
        await using var output = new StringWriter();
        _ = await McpProtocol.RunAsync(input, output, (tool, body, _) => CallAsync(config, tool, body), CancellationToken.None);
        var json = output.ToString();
        await Assert.That(json).Contains(Events);
        await Assert.That(json).DoesNotContain(Launch);
        await Assert.That(json).DoesNotContain(Credentials(config).Secret);
    }

    /// <summary>Reads the generated configuration.</summary>
    /// <param name="config">Grant JSON.</param>
    /// <returns>Session capability.</returns>
    private static (string Pipe, string Secret) Credentials(string config)
    {
        using var json = JsonDocument.Parse(config);
        var env = json.RootElement.GetProperty("mcpServers").GetProperty("agentgrid").GetProperty("env");
        return (env.GetProperty("AGENTGRID_MCP_PIPE").GetString()!, env.GetProperty("AGENTGRID_MCP_TOKEN").GetString()!);
    }

    /// <summary>Uses a fresh connection on every call.</summary>
    /// <param name="config">Client settings.</param>
    /// <param name="tool">Action.</param>
    /// <param name="body">Arguments.</param>
    /// <returns>The JSON response.</returns>
    private static Task<string> CallAsync(string config, string tool, string body)
    {
        var (pipe, secret) = Credentials(config);
        return McpPipeClient.CallAsync(pipe, secret, tool, body, CancellationToken.None);
    }
}
