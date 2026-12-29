// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Repositories;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Provides account-bound repository discovery, cloning and management.</summary>
internal sealed partial class RepositoryHubWindow : Window
{
    /// <summary>The canonical issues section.</summary>
    private const string Issues = "Issues";

    /// <summary>The destination for completed clones.</summary>
    private readonly ProjectFinderViewModel _finder;

    /// <summary>The explicit write confirmation.</summary>
    private readonly ConfirmViewModel _confirmation = new();

    /// <summary>The pending request.</summary>
    private CancellationTokenSource? _pending;

    /// <summary>The selected repository.</summary>
    private HostedRepository? _repository;

    /// <summary>Whether the window has closed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="RepositoryHubWindow"/> class.</summary>
    /// <param name="finder">Project picker receiving clones.</param>
    /// <param name="initial">Optional repository URL.</param>
    internal RepositoryHubWindow(ProjectFinderViewModel finder, Uri? initial = null)
    {
        InitializeComponent();
        _finder = finder;
        Confirmation.DataContext = _confirmation;
        _confirmation.PropertyChanged += (_, _) =>
        {
            Confirmation.IsVisible = _confirmation.IsOpen;
            Body.IsEnabled = !_confirmation.IsOpen;
        };
        Provider.ItemsSource = new[]
        {
            RepositoryPages.GitHub,
            RepositoryPages.Azure,
        };
        Provider.SelectedIndex = initial?.Host == "dev.azure.com" ? 1 : 0;
        Provider.SelectionChanged += (_, _) => ResetCatalog();
        Query.TextChanging += (_, _) => ClearCatalog();
        Organization.TextChanging += (_, _) => ClearCatalog();
        Search.Click += (_, _) => _ = DiscoverAsync(false);
        Manage.Click += (_, _) => OpenSelection();
        Clone.Click += (_, _) => _ = ChooseCloneAsync();
        Browse.Click += (_, _) => BrowseSelection();
        Back.Click += (_, _) =>
        {
            CancelRequest();
            _repository = null;
            Catalog.IsVisible = true;
            Repository.IsVisible = false;
        };
        WireBrowserActions();
        Reload.Click += (_, _) => _ = LoadItemsAsync();
        Sections.SelectionChanged += (_, _) => _ = LoadItemsAsync();
        Items.SelectionChanged += (_, _) => UpdateSelection();
        Operations.SelectionChanged += (_, _) => UpdateInputs();
        Apply.Click += (_, _) => ConfirmOperation();
        Stop.Click += (_, _) => CancelRequest();
        Closed += (_, _) =>
        {
            _closed = true;
            _confirmation.Cancel();
            CancelRequest();
        };
        ResetCatalog();
        if (initial is not null)
        {
            Query.Text = initial.AbsoluteUri;
            Opened += (_, _) => _ = DiscoverAsync(true);
        }
    }

    /// <summary>Gets whether GitHub is selected.</summary>
    private bool IsGitHub => Provider.SelectedItem as string == RepositoryPages.GitHub;

    /// <summary>Gets the selected canonical section.</summary>
    private string Section
    {
        get
        {
            var names = SectionNames(_repository?.Provider ?? RepositoryPages.GitHub);
            return Sections.SelectedIndex >= 0 && Sections.SelectedIndex < names.Length ? names[Sections.SelectedIndex] : names[0];
        }
    }

    /// <summary>Gets supported canonical sections.</summary>
    /// <param name="provider">Provider name.</param>
    /// <returns>The canonical sections.</returns>
    internal static string[] SectionNames(string provider) => provider == RepositoryPages.GitHub
        ? [Issues, "Pull requests", "Actions", "Wiki", "Agents", "Runners", "Discussions"]
        : [Issues, "Pull requests", "Actions", "Wiki", "Agents", "Discussions"];

    /// <summary>Clears a value and provides a persistent accessible name for the next action.</summary>
    /// <param name="field">Input field.</param>
    /// <param name="label">Provider input label, if used.</param>
    private static void SetField(TextBox field, string? label)
    {
        field.Text = string.Empty;
        field.PlaceholderText = label;
        field.IsVisible = !string.IsNullOrEmpty(label);
        Avalonia.Automation.AutomationProperties.SetName(field, label ?? string.Empty);
    }

    /// <summary>Connects deliberate navigation to the integrated provider browser.</summary>
    private void WireBrowserActions()
    {
        Home.Click += (_, _) =>
        {
            if (_repository is { } repository)
            {
                OpenBrowser(repository.Url);
            }
        };
        Full.Click += (_, _) =>
        {
            if (_repository is { } repository)
            {
                OpenBrowser(RepositoryPages.Page(repository, Section));
            }
        };
        Review.Click += (_, _) =>
        {
            if (Items.SelectedItem is HubItem item)
            {
                OpenBrowser(item.Url);
            }
        };
    }

    /// <summary>Allows a browser login even when the CLI account cannot reach the organization.</summary>
    private void BrowseSelection()
    {
        if (Repositories.SelectedItem is HostedRepository selected)
        {
            OpenBrowser(selected.Url);
            return;
        }

        if (RepositoryPages.FromRemote(Query.Text ?? string.Empty) is { } remote && IsGitHub == (remote.Host == "github.com"))
        {
            OpenBrowser(remote);
            return;
        }

        try
        {
            var org = IsGitHub ? string.Empty : RepositoryCatalog.AzureOrganization(Organization.Text ?? string.Empty);
            OpenBrowser(new(IsGitHub ? "https://github.com/" : $"https://dev.azure.com/{org}"));
        }
        catch (ArgumentException)
        {
            Status.Text = "Enter an organization name or an Azure DevOps organization URL.";
        }
    }

    /// <summary>Clears stale account-bound results.</summary>
    private void ClearCatalog()
    {
        CancelRequest();
        Repositories.ItemsSource = null;
        Status.Text = string.Empty;
    }

    /// <summary>Updates provider hints.</summary>
    private void ResetCatalog()
    {
        ClearCatalog();
        Organization.IsVisible = !IsGitHub;
        Hint.Text = IsGitHub
            ? "Uses the current GitHub CLI account (gh auth login). Browser sign-in is separate."
            : "Uses the current Azure CLI account (az login). Enter the organization name or its dev.azure.com or visualstudio.com URL. Browser sign-in is separate.";
    }

    /// <summary>Finds repositories through the selected CLI account.</summary>
    /// <param name="open">Whether to open a single initial result.</param>
    /// <returns>The completion.</returns>
    private async Task DiscoverAsync(bool open)
    {
        var provider = Provider.SelectedItem as string ?? RepositoryPages.GitHub;
        var organization = IsGitHub ? string.Empty : Organization.Text ?? string.Empty;
        var query = Query.Text ?? string.Empty;
        Repositories.ItemsSource = null;
        await RequestAsync(async token =>
        {
            var repositories = await RepositoryCatalog.ListAsync(provider, organization, query, token);
            token.ThrowIfCancellationRequested();
            Repositories.ItemsSource = repositories;
            Repositories.SelectedIndex = repositories.Count == 0 ? -1 : 0;
            Status.Text = repositories.Count == 0 ? "No accessible repositories found." : $"{repositories.Count} repositories · Account: {repositories[0].Account}";
        });
        if (open && Repositories.SelectedItem is HostedRepository)
        {
            OpenSelection();
        }
    }

    /// <summary>Opens the verified selection.</summary>
    private void OpenSelection()
    {
        if (Repositories.SelectedItem is not HostedRepository repository)
        {
            Status.Text = "Find and select a repository first.";
            return;
        }

        CancelRequest();
        _repository = repository;
        Catalog.IsVisible = false;
        Repository.IsVisible = true;
        RepositoryTitle.Text = repository.Name;
        Account.Text = $"{repository.Provider} · {repository.Organization} · Account: {repository.Account}";
        Sections.SelectedIndex = -1;
        var sections = SectionNames(repository.Provider);
        if (repository.Provider == RepositoryPages.Azure)
        {
            for (var index = 0; index < sections.Length; index++)
            {
                sections[index] = sections[index] switch
                {
                    Issues => "Work items",
                    "Actions" => "Pipelines",
                    "Agents" => "Agent pools",
                    "Discussions" => "Work item comments",
                    _ => sections[index],
                };
            }
        }

        Sections.ItemsSource = sections;
        Sections.SelectedIndex = 0;
    }

    /// <summary>Loads fresh items for the selected section.</summary>
    /// <returns>The completion.</returns>
    private Task LoadItemsAsync()
    {
        Items.ItemsSource = null;
        Details.Text = string.Empty;
        Operations.ItemsSource = null;
        UpdateSelection();
        if (_repository is not { } repository || Sections.SelectedIndex < 0)
        {
            CancelRequest();
            return Task.CompletedTask;
        }

        var section = Section;
        Operations.ItemsSource = repository.Provider == RepositoryPages.GitHub ? GitHubHub.Actions(section) : AzureHub.Actions(section);
        return RequestAsync(async token =>
        {
            var items = repository.Provider == RepositoryPages.GitHub ? await GitHubHub.ListAsync(repository, section, token) : await AzureHub.ListAsync(repository, section, token);
            token.ThrowIfCancellationRequested();
            Items.ItemsSource = items;
            Status.Text = items.Count == 0
                ? "No items returned. Open the full page for additional provider options."
                : $"{items.Count} items · Recent results (up to 100) · Account: {repository.Account}. Open full page for all results.";
        });
    }

    /// <summary>Prevents text for one resource carrying over to another by accident.</summary>
    private void UpdateSelection()
    {
        Details.Text = (Items.SelectedItem as HubItem)?.Detail ?? string.Empty;
        Review.IsEnabled = Items.SelectedItem is HubItem;
        UpdateInputs();
    }

    /// <summary>Clears inputs when changing actions.</summary>
    private void UpdateInputs()
    {
        var action = Operations.SelectedItem as HubAction;
        SetField(First, action?.First);
        SetField(Second, action?.Second);
        SetField(Third, action?.Third);
        Apply.IsEnabled = action is not null && (!action.NeedsItem || Items.SelectedItem is HubItem);
        if (action?.Name is not ("Edit issue" or "Edit discussion") || Items.SelectedItem is not HubItem selected)
        {
            return;
        }

        First.Text = selected.Title;
        Second.Text = selected.Detail[(selected.Detail.IndexOf('\n') + 1)..];
    }

    /// <summary>Cancels the current request.</summary>
    private void CancelRequest()
    {
        var pending = _pending;
        _pending = null;
        pending?.Cancel();
        Workspace.IsEnabled = true;
        Stop.IsVisible = false;
        if (pending is not null && !_closed)
        {
            Status.Text = "Request cancelled. Refresh to check provider state.";
        }
    }

    /// <summary>Runs an observed request and hides raw provider failures.</summary>
    /// <param name="work">Cancellation-aware operation.</param>
    /// <returns>The completion.</returns>
    private async Task RequestAsync(Func<CancellationToken, Task> work)
    {
        CancelRequest();
        using var request = new CancellationTokenSource();
        _pending = request;
        Workspace.IsEnabled = false;
        Stop.IsVisible = true;
        Status.Text = "Working…";
        try
        {
            await work(request.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed && ReferenceEquals(_pending, request))
            {
                Status.Text = "Request cancelled. Refresh to check provider state.";
            }
        }
        catch (HttpRequestException error) when (error.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            if (!_closed && ReferenceEquals(_pending, request))
            {
                Status.Text = "The CLI account lacks access. Check the active account and organization or use the repository browser to sign in separately.";
            }
        }
        catch (Exception)
        {
            if (!_closed && ReferenceEquals(_pending, request))
            {
                Status.Text = "The provider request could not complete. Check CLI installation, sign-in, access and connection, or use the repository browser. Refresh before retrying a change.";
            }
        }
        finally
        {
            if (ReferenceEquals(_pending, request))
            {
                _pending = null;
                Workspace.IsEnabled = true;
                Stop.IsVisible = false;
            }
        }
    }

    /// <summary>Opens a provider page gracefully.</summary>
    /// <param name="uri">Provider destination.</param>
    private void OpenBrowser(Uri uri)
    {
        try
        {
            RepositoryBrowser.Open(this, uri);
        }
        catch (Exception)
        {
            Status.Text = "The repository browser could not open. Check the browser runtime installation.";
        }
    }
}
