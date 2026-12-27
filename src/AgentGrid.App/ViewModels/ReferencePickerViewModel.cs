// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Searches a host project and previews the exact text selected for a prompt.</summary>
internal sealed class ReferencePickerViewModel : ViewModel
{
    /// <summary>The project location chosen in the main window.</summary>
    private readonly PlaceViewModel _place;

    /// <summary>Runs project commands on the selected host.</summary>
    private readonly Func<ProjectCommand, Task<ProjectAnswer>> _call;

    /// <summary>The most recent loaded file.</summary>
    private string _text = string.Empty;

    /// <summary>The relative name of the loaded file.</summary>
    private string _path = string.Empty;

    /// <summary>The latest operation, so old results cannot replace a newer selection.</summary>
    private int _turn;

    /// <summary>Initializes a new instance of the <see cref="ReferencePickerViewModel"/> class.</summary>
    /// <param name="place">The selected project host.</param>
    /// <param name="link">The connection to that host.</param>
    public ReferencePickerViewModel(PlaceViewModel place, NodeLink link)
        : this(place, command => HostCalls.RunProjectAsync(link, command, CancellationToken.None))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ReferencePickerViewModel"/> class.</summary>
    /// <param name="place">The selected project host.</param>
    /// <param name="call">Runs commands on the host.</param>
    internal ReferencePickerViewModel(PlaceViewModel place, Func<ProjectCommand, Task<ProjectAnswer>> call) => (_place, _call) = (place, call);

    /// <summary>Gets the host and project folder being searched.</summary>
    public string Location => _place.Text;

    /// <summary>Gets or sets the file name filter.</summary>
    public string Query { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets matching files from the host.</summary>
    public FolderEntry[] Entries { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected file.</summary>
    public FolderEntry? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            _path = string.Empty;
            _text = string.Empty;
            UpdatePreview();
        }
    }

    /// <summary>Gets or sets whether to share the whole file.</summary>
    public bool WholeFile
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                UpdatePreview();
            }
        }
    } = true;

    /// <summary>Gets or sets the first included line, starting at one.</summary>
    public string FirstLine
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                UpdatePreview();
            }
        }
    } = "1";

    /// <summary>Gets or sets the last included line.</summary>
    public string LastLine
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                UpdatePreview();
            }
        }
    } = "1";

    /// <summary>Gets the exact block that will be shared.</summary>
    public string Preview { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the operation status or recovery guidance.</summary>
    public string Message { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the selected host is answering.</summary>
    public bool IsBusy { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets whether a complete preview can be added.</summary>
    public bool CanAdd => Preview.Length > 0 && !IsBusy;

    /// <summary>Finds files whose relative names match the query.</summary>
    /// <returns>The search operation.</returns>
    internal async Task SearchAsync()
    {
        Selected = null;
        var answer = await CallAsync(new(ProjectAction.SearchReferences, _place.Path) { Text = Query.Trim() });
        if (answer is null)
        {
            return;
        }

        Entries = answer.Entries;
        Message = Entries.Length == 0 ? "No matching files. Ignored paths are excluded." : "Choose a file. Arrow keys select and Enter opens it.";
    }

    /// <summary>Reads the selected file and shows its preview.</summary>
    /// <returns>The file read.</returns>
    internal async Task LoadAsync()
    {
        if (Selected is not { } selected)
        {
            return;
        }

        Preview = string.Empty;
        Raise(nameof(CanAdd));
        var answer = await CallAsync(new(ProjectAction.ReadReference, _place.Path) { Name = selected.Path });
        if (answer is null || Selected != selected)
        {
            return;
        }

        (_text, _path) = (answer.Text, selected.Path);
        LastLine = CountLines(_text).ToString(CultureInfo.InvariantCulture);
        UpdatePreview();
    }

    /// <summary>Checks the preview against the current host file before returning it.</summary>
    /// <returns>The confirmed reference, or null when review or recovery is needed.</returns>
    internal async Task<ProjectReference?> ConfirmAsync()
    {
        if (!CanAdd || CreateReference() is not { } reference)
        {
            return null;
        }

        var answer = await CallAsync(new(ProjectAction.ReadReference, _place.Path) { Name = _path });
        if (answer is null || Selected?.Path != reference.Path)
        {
            return null;
        }

        if (!reference.IsCurrent(answer.Text))
        {
            _text = answer.Text;
            UpdatePreview();
            Message = "The file changed on the host. Review the refreshed preview and add it again.";
            return null;
        }

        return reference;
    }

    /// <summary>Counts the lines, including an empty final line.</summary>
    /// <param name="text">The file.</param>
    /// <returns>The line count.</returns>
    private static int CountLines(string text)
    {
        var count = 1;
        foreach (var character in text)
        {
            if (character == '\n')
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Builds the reference when the selected lines are valid.</summary>
    /// <returns>The selected reference.</returns>
    private ProjectReference? CreateReference()
    {
        var count = CountLines(_text);
        if (_path.Length == 0)
        {
            return null;
        }

        var first = 1;
        var last = count;
        if (!WholeFile && (!int.TryParse(FirstLine, NumberStyles.None, CultureInfo.InvariantCulture, out first)
            || !int.TryParse(LastLine, NumberStyles.None, CultureInfo.InvariantCulture, out last)
            || first < 1 || last < first || last > count))
        {
            Message = $"Choose a line range from 1 to {count}.";
            return null;
        }

        return ProjectReference.Create(_place, _path, _text, first, last);
    }

    /// <summary>Refreshes the exact prompt block when the line selection changes.</summary>
    private void UpdatePreview()
    {
        Message = string.Empty;
        Preview = CreateReference()?.Preview ?? string.Empty;
        Raise(nameof(CanAdd));
    }

    /// <summary>Reads a command result without showing outdated host responses.</summary>
    /// <param name="command">The host operation.</param>
    /// <returns>A successful current answer, or null.</returns>
    private async Task<ProjectAnswer?> CallAsync(ProjectCommand command)
    {
        var turn = ++_turn;
        IsBusy = true;
        Raise(nameof(CanAdd));
        try
        {
            var answer = await _call(command);
            if (turn != _turn)
            {
                return null;
            }

            Message = answer.Problem;
            return answer.Problem.Length == 0 ? answer : null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            if (turn == _turn)
            {
                Message = $"The file could not be read. Check the selected host and try again. {exception.Message}";
            }

            return null;
        }
        finally
        {
            if (turn == _turn)
            {
                IsBusy = false;
                Raise(nameof(CanAdd));
            }
        }
    }
}
