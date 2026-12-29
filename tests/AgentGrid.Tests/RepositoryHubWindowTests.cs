// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Repositories;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks repository dialog discovery context and provider areas without live requests.</summary>
[NotInParallel]
internal sealed class RepositoryHubWindowTests
{
    /// <summary>Changing providers clears account-bound rows and explains Azure authentication.</summary>
    /// <param name="theme">The requested application theme.</param>
    /// <returns>The headless UI checks.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProviderChangeClearsResults(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, theme);
        await using var main = new MainViewModel(new(folder.Path), new() { Theme = theme }, themes, null, AvaloniaScheduler.Instance);
        var window = new RepositoryHubWindow(main.Projects.Finder);
        window.Show();
        try
        {
            await Assert.That(window.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
            await Pictures.SaveAsync(window, $"repository-github-{theme}");
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            var repositories = window.FindControl<ListBox>("Repositories")!;
            repositories.ItemsSource = new[]
            {
                new HostedRepository(RepositoryPages.GitHub, "owner", string.Empty, "repo", "account", new("https://github.com/owner/repo")),
            };
            window.FindControl<ComboBox>("Provider")!.SelectedIndex = 1;
            await Pictures.SaveAsync(window, $"repository-azure-compact-{theme}");
            var query = window.FindControl<TextBox>("Query")!;
            var search = window.FindControl<Button>("Search")!;
            await Assert.That(query.Bounds.Width).IsGreaterThan(0);
            await Assert.That(query.Bounds.Right).IsLessThanOrEqualTo(search.Bounds.Left);
            await Assert.That(repositories.ItemsSource).IsNull();
            await Assert.That(window.FindControl<TextBox>("Organization")!.IsVisible).IsTrue();
            await Assert.That(window.FindControl<TextBlock>("Hint")!.Text).Contains("az login");
            await Assert.That(window.FindControl<Grid>("Repository")!.IsVisible).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Editing a search discards repositories found with the earlier search context.</summary>
    /// <returns>The headless UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SearchEditClearsResults() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new RepositoryHubWindow(main.Projects.Finder);
        window.Show();
        try
        {
            var repositories = window.FindControl<ListBox>("Repositories")!;
            repositories.ItemsSource = Array.Empty<HostedRepository>();
            window.FindControl<TextBox>("Query")!.Text = "new query";
            await Assert.That(repositories.ItemsSource).IsNull();
            await Assert.That(window.FindControl<TextBlock>("Hint")!.Text).Contains("gh auth login");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>GitHub runners are absent from Azure areas while discussions stay available.</summary>
    /// <returns>The section checks.</returns>
    [Test]
    internal async Task ProviderSections()
    {
        await Assert.That(RepositoryHubWindow.SectionNames(RepositoryPages.GitHub)).Contains("Runners");
        await Assert.That(RepositoryHubWindow.SectionNames(RepositoryPages.Azure)).DoesNotContain("Runners");
        await Assert.That(RepositoryHubWindow.SectionNames(RepositoryPages.Azure)).Contains("Discussions");
    }
}
