// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Runs real CLI requests through the paired node to the desktop consent controls.</summary>
[NotInParallel]
internal sealed class BrowserControlTests
{
    /// <summary>Agent label used in the approval banner.</summary>
    private const string Agent = "Reviewer";

    /// <summary>Only the owner can approve an exact action, once.</summary>
    /// <returns>The full control session.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RequiresConsentThroughPairedNode() => HeadlessApp.RunAsync(static async () =>
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_PREVIEW_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to run the paired browser flow.");
            return;
        }

        using var folder = new TestFolder();
        await using var page = new PreviewFixture();
        await using var node = new TestNode();
        const string Host = "Local";
        var model = new WorkspaceBrowserViewModel(folder.Path) { AgentName = Agent, Address = page.Address, Executable = executable };
        model.ControlNodes.Add(Host, node.Endpoint);
        var window = new WorkspaceBrowserWindow(model);
        window.Show();
        try
        {
            Click(window, "BrowserGrantControl");
            await Assert.That(model.Controlled).IsFalse();
            await model.GoAsync();
            await Assert.That(model.Running).IsTrue();
            window.FindControl<ComboBox>("BrowserControlNode")!.SelectedIndex = 0;
            Click(window, "BrowserGrantControl");
            await Wait.UntilAsync(() => model.ControlReady || !model.Controlled);
            await Assert.That(model.ControlReady).IsTrue();
            await Assert.That(model.Controller).Contains(Agent);
            await Assert.That(model.Controller).Contains("127.0.0.1");
            using var deadline = new CancellationTokenSource(Wait.Patience);
            await RespondAsync(window, model, "BrowserDenyAction", false, deadline.Token);
            await RespondAsync(window, model, "BrowserAllowAction", true, deadline.Token);
            await RespondAsync(window, model, "BrowserRevokePending", false, deadline.Token);
            await Assert.That(model.Credential).IsEmpty();
            var stopping = model.StopAsync();
            await Assert.That(ReferenceEquals(stopping, model.StopAsync())).IsTrue();
            await Assert.That(await stopping).IsTrue();
            await Assert.That(model.Running).IsFalse();
            await Assert.That(model.Controlled).IsFalse();
        }
        finally
        {
            await model.StopAsync();
            window.Close();
        }
    });

    /// <summary>Submits a request and answers its owner prompt.</summary>
    /// <param name="window">Browser window.</param>
    /// <param name="model">Controller.</param>
    /// <param name="button">Choice.</param>
    /// <param name="success">Expected delivery.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>One request.</returns>
    private static async Task RespondAsync(WorkspaceBrowserWindow window, WorkspaceBrowserViewModel model, string button, bool success, CancellationToken token)
    {
        const string Inspect = "inspect";
        var request = InvokeAsync(Inspect, model.Credential, token);
        await Wait.UntilAsync(() => model.RequestPending || request.IsCompleted);
        await Assert.That(model.RequestSummary).Contains(Inspect);
        await Assert.That(request.IsCompleted).IsFalse();
        Click(window, button);
        var (code, output) = await request;
        await Assert.That(code == 0).IsEqualTo(success);
        await Assert.That(output).IsNotEmpty();
        await Assert.That(model.RequestPending).IsFalse();
    }

    /// <summary>Runs the CLI until it receives a reply or the grant closes.</summary>
    /// <param name="operation">Requested command.</param>
    /// <param name="credential">Current capability.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>Exit status and output.</returns>
    private static async Task<(int Code, string Output)> InvokeAsync(string operation, string credential, CancellationToken token)
    {
        await using var output = new StringWriter();
        var code = await BrowserCommand.RunAsync([operation], TextReader.Null, output, credential, token);
        return (code, output.ToString());
    }

    /// <summary>Activates a named button.</summary>
    /// <param name="window">Browser window.</param>
    /// <param name="name">Button name.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Click(Window window, string name) => window.FindControl<Button>(name)!.RaiseEvent(new(Button.ClickEvent));
}
