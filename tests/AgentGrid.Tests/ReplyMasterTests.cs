// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies the activity frame through the node log, desktop observer and transcript template.</summary>
[NotInParallel]
internal sealed class ReplyMasterTests
{
    /// <summary>Checks a live tool response rendered in the Master without executing its HTML.</summary>
    /// <returns>The asynchronous UI assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReceivesToolReply() => HeadlessApp.RunAsync(static async () =>
    {
        const string host = "Studio";
        const string server = "reports";
        const string fallback = "Twelve checks passed.";
        const string html = "<h1>Checks</h1><button>Refresh</button>";
        const string result = """{"count":12}""";
        await using var node = new TestNode(host);
        node.Driver.IsStuck = true;
        node.Driver.Progress = static sink => sink.Activity(new("Tool reply", server) { Reply = new(html, fallback, result, server) });
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, host, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = "How many checks passed?";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected?.Main.Latest == fallback);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => window.FindDescendantOfType<ReplyView>() is not null);
            var view = window.FindDescendantOfType<ReplyView>()!;
            await Assert.That(view.DataContext as ReplyContent).IsEqualTo(new(html, fallback, result, server));
            await Assert.That(view.Surface.IsVisible).IsFalse();
            await Assert.That(view.Alternative.IsExpanded).IsTrue();
            await Pictures.SaveAsync(window, "interactive-reply");
        }
        finally
        {
            window.Close();
        }
    });
}
