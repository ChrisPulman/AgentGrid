// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Repositories;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Confirms repository writes and clone destinations.</summary>
internal sealed partial class RepositoryHubWindow
{
    /// <summary>Reports a checkout already committed to the filesystem.</summary>
    /// <param name="repository">Verified source.</param>
    /// <param name="folder">The published destination.</param>
    /// <param name="warning">Optional cleanup warning.</param>
    /// <param name="token">Request cancellation.</param>
    internal void CompleteClone(HostedRepository repository, string folder, string warning, CancellationToken token)
    {
        if (_closed)
        {
            return;
        }

        if (token.IsCancellationRequested)
        {
            Status.Text = $"Clone completed before cancellation. Open the folder at {folder} to add it to projects.{warning}";
            return;
        }

        try
        {
            _finder.AddClone(repository, folder);
            Status.Text = $"Repository cloned and added to projects.{warning}";
        }
        catch (InvalidOperationException)
        {
            Status.Text = $"Repository cloned at {folder}. Reconnect this computer and add that folder to projects.{warning}";
        }
    }

    /// <summary>Describes only the inputs used by the selected action.</summary>
    /// <param name="action">Selected action.</param>
    /// <param name="values">Captured values.</param>
    /// <returns>The labelled input summary.</returns>
    private static string InputSummary(HubAction action, HubInputs values)
    {
        var text = string.Empty;
        if (action.First.Length != 0)
        {
            text += $"\n{action.First}: {values.First}";
        }

        if (action.Second.Length != 0)
        {
            text += $"\n{action.Second}: {values.Second}";
        }

        if (action.Third.Length != 0)
        {
            text += $"\n{action.Third}: {values.Third}";
        }

        return text;
    }

    /// <summary>Captures the exact proposed write before asking the user.</summary>
    private void ConfirmOperation()
    {
        if (_repository is not { } repository || Operations.SelectedItem is not HubAction action)
        {
            Status.Text = "Choose an action first.";
            return;
        }

        var item = action.NeedsItem ? Items.SelectedItem as HubItem : null;
        if (action.NeedsItem && item is null)
        {
            Status.Text = "Select an item first.";
            return;
        }

        var section = Section;
        var values = ReadInputs();
        var text = $"Account: {repository.Account}\nRepository: {repository.Url}\nArea: {section}\nItem: {item?.Id ?? "New item"}\nAction: {action.Name}";
        if (item is not null)
        {
            text += $"\nTarget: {item.Url}\nTitle: {item.Title}\nRevision: {item.Revision}";
        }

        text += InputSummary(action, values);

        _confirmation.Ask("Apply repository change?", text, action.Name, () => _ = RequestAsync(async token =>
        {
            var result = repository.Provider == RepositoryPages.GitHub
                ? await GitHubHub.ExecuteAsync(repository, section, action, item, values, token)
                : await AzureHub.ExecuteAsync(repository, section, action, item, values, token);
            token.ThrowIfCancellationRequested();
            Items.ItemsSource = null;
            Details.Text = string.Empty;
            Status.Text = $"{result} Refresh to see the current provider state.";
        }));
    }

    /// <summary>Reads the current inputs only at the time of review.</summary>
    /// <returns>Immutable confirmation values.</returns>
    private HubInputs ReadInputs() => new(First.Text ?? string.Empty, Second.Text ?? string.Empty, Third.Text ?? string.Empty);

    /// <summary>Chooses and confirms a local clone destination.</summary>
    /// <returns>The picker completion.</returns>
    private async Task ChooseCloneAsync()
    {
        if (Repositories.SelectedItem is not HostedRepository repository)
        {
            Status.Text = "Find and select a repository first.";
            return;
        }

        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose parent folder for clone", AllowMultiple = false });
            if (_closed || folders.Count == 0 || folders[0].TryGetLocalPath() is not { } parent)
            {
                return;
            }

            var target = Path.Combine(parent, repository.Name);
            var message = $"Account: {repository.Account}\nSource: {repository.Url}\nDestination: {target}\nCreates a new local folder and adds the completed clone to your projects.";
            _confirmation.Ask(
                "Clone and open project?",
                message,
                "Clone",
                () => _ = RequestAsync(async token =>
                {
                    var (folder, warning) = await RepositoryCatalog.CloneAsync(repository, parent, token);
                    CompleteClone(repository, folder, warning, token);
                }));
        }
        catch (Exception)
        {
            Status.Text = "The folder picker could not complete. Choose an accessible local folder.";
        }
    }
}
