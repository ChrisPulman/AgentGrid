// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Validates prompt context on the selected project host before sharing it.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Gets the selected folder and its connection, or explains what is missing.</summary>
    /// <returns>The source of project references when connected.</returns>
    internal (PlaceViewModel Place, NodeLink Link)? GetReferenceSource()
    {
        if (Projects.Selected.Place is not { } place)
        {
            Error = "Open a project and choose its host before referencing a file.";
            return null;
        }

        if (FindHost(place.HostId) is not { IsOnline: true } host)
        {
            Error = $"Reconnect {place.HostName} to check project files.";
            return null;
        }

        Error = string.Empty;
        return (place, host.Link);
    }

    /// <summary>Rechecks the file and ignore rules before starting, steering or freezing a queued prompt.</summary>
    /// <param name="prompt">The reviewed prompt.</param>
    /// <returns>The pending checks.</returns>
    /// <exception cref="InvalidOperationException">The context can no longer be sent as reviewed.</exception>
    private async Task ValidateReferencesAsync(string prompt)
    {
        if (Composer.References.Count == 0)
        {
            return;
        }

        const int MaxContextBytes = 512 * 1024;
        if (System.Text.Encoding.UTF8.GetByteCount(prompt) > MaxContextBytes)
        {
            throw new InvalidOperationException("This prompt exceeds 512 KiB. Select fewer lines or remove a reference.");
        }

        var (place, link) = GetReferenceSource() ?? throw new InvalidOperationException(Error);
        ProjectReference[] selected = [.. Composer.References];
        foreach (var reference in selected)
        {
            if (reference.Place != place)
            {
                throw new InvalidOperationException($"Switch back to {reference.Place.Text} or remove {reference.Label}.");
            }

            var command = new ProjectCommand(ProjectAction.ReadReference, place.Path) { Name = reference.Path };
            var reply = await HostCalls.RunProjectAsync(link, command, CancellationToken.None);
            if (reply.Problem.Length > 0 || !reference.IsCurrent(reply.Text))
            {
                throw new InvalidOperationException($"{reference.Label} changed or is no longer available. Remove it and select the source again. {reply.Problem}");
            }
        }

        if (Projects.Selected.Place != place || Composer.GetPrompt() != prompt)
        {
            throw new InvalidOperationException("The project or prompt changed during verification. Review it and try again.");
        }
    }
}
