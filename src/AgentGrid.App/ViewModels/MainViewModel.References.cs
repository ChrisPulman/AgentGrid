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
    /// <summary>Attaches an explicitly reviewed source from another saved local group root.</summary>
    /// <param name="group">The saved group.</param>
    /// <param name="sourceProject">The source project identity.</param>
    /// <param name="reference">The reviewed excerpt.</param>
    /// <exception cref="IOException">The source or group is no longer valid.</exception>
    internal void AttachGroupReference(Guid group, Guid sourceProject, ProjectReference reference)
    {
        var attached = reference with { GroupId = group, SourceProjectId = sourceProject, TargetProjectId = Projects.Selected.Info.Id, TargetPlace = Projects.Selected.Place };
        var source = ValidateGroupReference(attached);
        if (reference.GroupId != Guid.Empty || reference.SourceProjectId != Guid.Empty || reference.TargetProjectId != Guid.Empty || reference.TargetPlace is not null)
        {
            throw new IOException("Select the source again before attaching it to this draft.");
        }

        var label = $"{source.Name} ({source.Info.Id}) / {reference.Label}";
        var prefix = $"[Source: {reference.Label}]";
        if (!reference.Preview.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new IOException("The source preview is no longer valid. Select it again.");
        }

        Composer.References.Add(attached with { Label = label, Preview = $"[Source: {label}]" + reference.Preview[prefix.Length..] });
    }

    /// <summary>Rechecks saved membership and the exact source and destination local folders.</summary>
    /// <param name="reference">The reference to check.</param>
    /// <returns>The known source project.</returns>
    /// <exception cref="IOException">The reviewed relationship has changed.</exception>
    internal ProjectViewModel ValidateGroupReference(ProjectReference reference)
    {
        var current = Projects.Selected;
        var source = Projects.Find(reference.SourceProjectId);
        var local = FindLocalId();
        var group = Array.Find(new ProjectGroupStore(_store.Folder).Load(), item => item.Id == reference.GroupId);
        if (!IsGroupRelationship(group, reference, current, source) || !Projects.Items.Contains(current)
            || !IsLocalReferenceRoot(source, reference.Place, local) || current.Place != reference.TargetPlace
            || !IsLocalReferenceRoot(current, current.Place, local))
        {
            throw new IOException("The source and current project must still be saved local roots in the same group. Remove the reference and select it again.");
        }

        return source;
    }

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
    internal async Task ValidateReferencesAsync(string prompt)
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
            await ValidateReferenceFileAsync(reference, place, link);
        }

        foreach (var reference in selected)
        {
            if (reference.GroupId != Guid.Empty)
            {
                ValidateGroupReferenceForSend(reference);
            }
        }

        if (Projects.Selected.Place != place || Composer.GetPrompt() != prompt)
        {
            throw new InvalidOperationException("The project or prompt changed during verification. Review it and try again.");
        }
    }

    /// <summary>Checks both immutable project identities against the currently saved group.</summary>
    /// <param name="group">The currently saved group.</param>
    /// <param name="reference">The attached reference.</param>
    /// <param name="current">The current project.</param>
    /// <param name="source">The known source project.</param>
    /// <returns>Whether the relationship remains authorized.</returns>
    private static bool IsGroupRelationship(ProjectGroup? group, ProjectReference reference, ProjectViewModel current, ProjectViewModel source) =>
        reference.GroupId != Guid.Empty && !current.IsNone && !source.IsNone && current.Info.Id == reference.TargetProjectId
        && group is not null && Array.IndexOf(group.Projects, current.Info.Id) >= 0 && Array.IndexOf(group.Projects, source.Info.Id) >= 0;

    /// <summary>Checks an exact saved local folder without remote or alias matching.</summary>
    /// <param name="project">The known project.</param>
    /// <param name="place">The reviewed folder.</param>
    /// <param name="local">The local host identity.</param>
    /// <returns>Whether the folder is still the exact local root.</returns>
    private static bool IsLocalReferenceRoot(ProjectViewModel project, PlaceViewModel? place, Guid local) =>
        local != Guid.Empty && place is not null && place.HostId == local && !string.IsNullOrEmpty(place.Path)
        && string.Equals(project.Info.FindFolder(local), place.Path, StringComparison.Ordinal);

    /// <summary>Reports an expired relationship through the standard prompt validation error.</summary>
    /// <param name="reference">The reference to check.</param>
    /// <exception cref="InvalidOperationException">The group relationship is no longer authorized.</exception>
    private void ValidateGroupReferenceForSend(ProjectReference reference)
    {
        try
        {
            _ = ValidateGroupReference(reference);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
    }

    /// <summary>Rechecks one authorized source through the normal host reference API.</summary>
    /// <param name="reference">The selected excerpt.</param>
    /// <param name="place">The current project folder.</param>
    /// <param name="link">The current host connection.</param>
    /// <returns>The pending check.</returns>
    /// <exception cref="InvalidOperationException">The reference is no longer valid for this prompt.</exception>
    private async Task ValidateReferenceFileAsync(ProjectReference reference, PlaceViewModel place, NodeLink link)
    {
        var sourcePlace = place;
        if (reference.GroupId != Guid.Empty)
        {
            ValidateGroupReferenceForSend(reference);
            sourcePlace = reference.Place;
        }
        else if (reference.Place != place || reference.SourceProjectId != Guid.Empty || reference.TargetProjectId != Guid.Empty || reference.TargetPlace is not null)
        {
            throw new InvalidOperationException($"Switch back to {reference.Place.Text} or remove {reference.Label}.");
        }

        var command = new ProjectCommand(ProjectAction.ReadReference, sourcePlace.Path) { Name = reference.Path };
        var reply = await HostCalls.RunProjectAsync(link, command, CancellationToken.None);
        if (reply.Problem.Length > 0 || !reference.IsCurrent(reply.Text))
        {
            throw new InvalidOperationException($"{reference.Label} changed or is no longer available. Remove it and select the source again. {reply.Problem}");
        }
    }
}
