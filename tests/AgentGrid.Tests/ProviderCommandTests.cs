// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises provider command selection and dispatch through the running Master.</summary>
[NotInParallel]
internal sealed class ProviderCommandTests
{
    /// <summary>Computer hosting the command.</summary>
    private const string Host = "Studio";

    /// <summary>Example native provider command.</summary>
    private const string Review = "review";

    /// <summary>Shows the filtered picker and verifies that activation never sends.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SelectAndSend() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host, new(Review, "Check changes for regressions"), new("release-notes", "Summarise changes since the last release"));
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = "/re";
        await SelectAsync(main);
        await Assert.That(main.Composer.Prompt).IsEqualTo("/review ");
        await Assert.That(node.Driver.Requests).IsEmpty();
        main.Composer.Prompt += "the parser";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        var request = node.Driver.Requests.ToArray()[0];
        await Assert.That(request.ProviderCommand).IsEqualTo(Review);
        await Assert.That(request.Prompt).IsEqualTo("/review the parser");
        await Assert.That(request.Instructions).Contains("# Nodes");
        await Assert.That(main.Composer.HasDraft).IsFalse();
    });

    /// <summary>Rejects unsupported commands before uploading files or clearing the draft.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UnsupportedPreservesDraft() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var file = Path.Combine(folder.Path, "report.txt");
        await File.WriteAllTextAsync(file, "sample");
        main.Composer.AddFile(file);
        main.Composer.Prompt = "/missing user input";
        await main.SendAsync();
        await Assert.That(main.Error).Contains("advertised");
        await Assert.That(main.Composer.Prompt).IsEqualTo("/missing user input");
        await Assert.That(main.Composer.Attachments).HasSingleItem();
        await Assert.That(node.Driver.Requests).IsEmpty();
        main.Composer.AsText = true;
        main.Composer.Prompt += " as ordinary text";
        main.Composer.Drafts.Stash();
        main.Composer.Drafts.Selected = main.Composer.Drafts.Items[0];
        main.Composer.Drafts.Restore();
        await Assert.That(main.Composer.AsText).IsTrue();
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        await Assert.That(node.Driver.Requests.ToArray()[0].ProviderCommand).IsEmpty();
        main.Composer.Prompt = "/home/example/file.md";
        await Assert.That(main.ProviderCommands.IsVisible).IsFalse();
    });

    /// <summary>Only the final Send transfers the immutable reply preview to the requesting provider.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReplyFileReachesWorker() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.Answers.Enqueue($"I’ll check the design.\n```agentgrid\n{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Check the design\",\"prompt\":\"{FakeDriver.KnowPrompt}\"}}]}}\n```");
        main.Composer.Prompt = "Check the design for the studio fixtures";
        await main.SendAsync();
        var thread = main.Selected!;
        var deck = thread.Questions;
        await Wait.UntilAsync(() => deck.HasQuestions);
        deck.Current!.Own = "Blue";
        deck.Accept();
        deck.Current!.Own = "Small";
        deck.Accept();
        var file = Path.Combine(folder.Path, "design.txt");
        const string Fact = "Use ceramic tiles";
        await File.WriteAllTextAsync(file, Fact);
        deck.Current!.Own = "Studio fixtures";
        deck.Current.AttachTextFile(file);
        await Assert.That(deck.Current.FilePreview).IsEqualTo(Fact);
        await File.WriteAllTextAsync(file, "Changed after review");
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "reply-attachment");
            await Assert.That(thread.IsActive).IsTrue();
            await Assert.That(deck.NextText).IsEqualTo("Send");
            deck.Accept();
            await Wait.UntilAsync(() => !thread.IsActive);
            await Assert.That(thread.Main.GetAnswer()).Contains(Fact).And.DoesNotContain("Changed after review");
            await Assert.That(thread.Main.GetAnswer()).DoesNotContain(folder.Path);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Opens the real window and chooses the first command by keyboard.</summary>
    /// <param name="main">The Master.</param>
    /// <returns>Completion of the keyboard interaction.</returns>
    private static async Task SelectAsync(MainViewModel main)
    {
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            window.UpdateLayout();
            await Pictures.SaveAsync(window, "provider-commands");
            Button? action = null;
            foreach (var control in window.GetVisualDescendants())
            {
                if (control is not Button { DataContext: SkillInfo { Name: Review } } button)
                {
                    continue;
                }

                action = button;
                break;
            }

            await Assert.That(action).IsNotNull();
            await Assert.That(action!.Focus()).IsTrue();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Creates an isolated Master.</summary>
    /// <param name="store">Local storage.</param>
    /// <param name="node">Provider host.</param>
    /// <param name="themes">Application theme.</param>
    /// <returns>Connected Master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, Host, node.Endpoint), AvaloniaScheduler.Instance);
}
