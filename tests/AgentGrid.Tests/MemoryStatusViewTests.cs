// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.Tests;

/// <summary>Checks that provider diagnostics remain readable in a narrow memory panel.</summary>
[NotInParallel]
internal sealed class MemoryStatusViewTests
{
    /// <summary>Multiline status wraps while refresh and search stay available above scrolling details.</summary>
    /// <returns>The rendering test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NarrowStatusKeepsActionsVisible() => HeadlessApp.RunAsync(static async () =>
    {
        const int width = 320;
        const int height = 390;
        const int lines = 3;
        const string status = "Owner leader · generation 1 · cloud export allowed\nconversation 0123456789abcdef0123456789abcdef\n"
            + "Orchestrator · Claude · MCP + mediation · Studio (01234567) · read and write\nWorker 1 · Codex · cloud mediation · Studio (89abcdef) · read only";
        var thread = new ThreadViewModel(new(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "Task"), Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        var memory = new TaskMemoryViewModel(() => thread, static (_, _, _) => Task.FromResult(status));
        await memory.RefreshAsync();
        var view = new TaskMemoryView { DataContext = memory };
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "memory-status-narrow");
            var health = view.FindControl<SelectableTextBlock>("MemoryHealth")!;
            var title = view.FindControl<TextBlock>("MemoryTitle")!;
            var refresh = view.FindControl<Button>("RefreshMemory")!;
            var search = view.FindControl<TextBox>("MemorySearch")!;
            var details = view.FindControl<ScrollViewer>("MemoryDetails")!;
            await Assert.That(health.Text).IsEqualTo(status);
            await Assert.That(health.TextWrapping).IsEqualTo(TextWrapping.Wrap);
            await Assert.That(health.Bounds.Width <= details.Bounds.Width).IsTrue();
            await Assert.That(health.Bounds.Height > health.FontSize * lines).IsTrue();
            await Assert.That(title.Bounds.Right <= refresh.Bounds.Left).IsTrue();
            await Assert.That(refresh.IsEffectivelyVisible && refresh.IsEnabled).IsTrue();
            var initial = search.TranslatePoint(default, window)!.Value;
            details.Offset = new(0, details.Extent.Height);
            await Pictures.SaveAsync(window, "memory-status-narrow-scrolled");
            await Assert.That(details.Offset.Y).IsGreaterThan(0);
            await Assert.That(search.TranslatePoint(default, window)!.Value).IsEqualTo(initial);
            await Assert.That(initial.Y >= 0 && initial.Y + search.Bounds.Height <= window.ClientSize.Height).IsTrue();
            await Assert.That(refresh.IsEffectivelyVisible).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
