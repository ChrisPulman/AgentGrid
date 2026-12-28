// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using AgentGrid.App.Services;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews one notebook and keeps its live execution target separate from saved metadata.</summary>
internal sealed partial class NotebookPane : ViewModel
{
    /// <summary>The file whose bytes are checked on explicit save.</summary>
    private readonly WorkspaceResource _file;

    /// <summary>The owning Master.</summary>
    private readonly MainViewModel _main;

    /// <summary>The current approved editor snapshot.</summary>
    private string _snapshot;

    /// <summary>The parsed version corresponding to the snapshot.</summary>
    private NotebookDocument _document;

    /// <summary>The current immutable cell previews.</summary>
    private ImmutableArray<NotebookCell> _cells;

    /// <summary>The result awaiting review.</summary>
    private NotebookReply? _pending;

    /// <summary>The cell that produced the result.</summary>
    private int _resultIndex = -1;

    /// <summary>Whether the preview was dismissed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="NotebookPane"/> class.</summary>
    /// <param name="file">The active workspace resource.</param>
    /// <param name="main">The Master providing host connections and confirmation.</param>
    internal NotebookPane(WorkspaceResource file, MainViewModel main)
    {
        _file = file;
        _main = main;
        _snapshot = file.Text;
        _document = NotebookDocument.Parse(_snapshot);
        _cells = _document.Cells;
        Places = [.. file.Project.Places];
        Place = file.Project.Place;
        Labels = LabelsFor(_cells);
        SelectedIndex = Labels.Length > 0 ? 0 : -1;
    }

    /// <summary>Gets the eligible project locations.</summary>
    public PlaceViewModel[] Places { get; }

    /// <summary>Gets or sets the explicit execution host and working directory.</summary>
    public PlaceViewModel? Place
    {
        get;
        set
        {
            if (!Running && !HasSession && Set(ref field, value))
            {
                Raise(nameof(CanRun));
            }
        }
    }

    /// <summary>Gets or sets the interpreter chosen by the user, never by the document.</summary>
    public string Interpreter
    {
        get;
        set
        {
            if (!Running && !HasSession && Set(ref field, value ?? string.Empty))
            {
                Raise(nameof(CanRun));
            }
        }
    } = string.Empty;

    /// <summary>Gets or sets the explicitly chosen Jupyter kernel.</summary>
    public string Kernel
    {
        get;
        set
        {
            if (!Running && !HasSession && Set(ref field, value ?? string.Empty))
            {
                Raise(nameof(CanRun));
            }
        }
    } = "python3";

    /// <summary>Gets a compact list of all cells.</summary>
    public string[] Labels { get; }

    /// <summary>Gets or sets the cell selected for inspection.</summary>
    public int SelectedIndex
    {
        get;
        set
        {
            if (!Running && Set(ref field, value))
            {
                UpdateCell();
            }
        }
    } = -1;

    /// <summary>Gets the source exactly as it will be submitted.</summary>
    public string Source => Current?.Source ?? string.Empty;

    /// <summary>Gets the saved inert textual output.</summary>
    public string Saved => Current?.Output ?? string.Empty;

    /// <summary>Gets the pending result for the selected cell.</summary>
    public string Result => HasResult ? _pending!.Output : string.Empty;

    /// <summary>Gets the status of this preview.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Review the cell before running it.";

    /// <summary>Gets whether the selected cell has a pending result.</summary>
    public bool HasResult => _pending is not null && _resultIndex == SelectedIndex;

    /// <summary>Gets whether the pending result can be applied to the current buffer.</summary>
    public bool CanApply => HasResult && !Running && !_file.ReadOnly && IsCurrent;

    /// <summary>Gets whether a run may be proposed.</summary>
    public bool CanRun => !Running && Place is not null && Current?.Kind == "code" && !string.IsNullOrWhiteSpace(Source)
        && !string.IsNullOrWhiteSpace(Interpreter) && !string.IsNullOrWhiteSpace(Kernel) && IsCurrent;

    /// <summary>Gets the selected record.</summary>
    private NotebookCell? Current => SelectedIndex >= 0 && SelectedIndex < _cells.Length ? _cells[SelectedIndex] : null;

    /// <summary>Gets whether the preview still describes the active buffer.</summary>
    private bool IsCurrent => !_closed && _file.Previewing && _file.Text == _snapshot;

    /// <summary>Asks for fresh permission for the exact displayed cell and execution target.</summary>
    internal void RequestRun()
    {
        if (!CanRun || Place is not { } place || _main.Confirm.IsOpen)
        {
            return;
        }

        if (_main.FindHost(place.HostId) is not { IsOnline: true } host)
        {
            Status = "Choose an online project location.";
            return;
        }

        var index = SelectedIndex;
        var request = CreateRequest(place);
        var details = $"Node · {place.HostName}\nFolder · {place.Path}\nInterpreter · {request.Interpreter}\nKernel · {request.Kernel}\n\n"
            + "This runs code with the node account’s permissions. It can change files and access the network. Only run trusted cells.\n\n"
            + request.Source;
        _main.Confirm.Ask($"Run cell {index + 1} on {place.HostName}?", details, "Run this cell", () => Approve(host.Link, request, index));
    }

    /// <summary>Stages the reviewed result without writing to disk.</summary>
    internal void Apply()
    {
        if (!CanApply || _pending is not { } result)
        {
            return;
        }

        try
        {
            var text = _document.WithResult(SelectedIndex, result.Output, result.Count, result.Failed);
            _document = NotebookDocument.Parse(text);
            _cells = _document.Cells;
            _snapshot = text;
            _file.Text = text;
            _pending = null;
            Status = "Result applied. Save to update the file.";
            UpdateCell();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = $"Cannot apply the output. {error.Message}";
        }
    }

    /// <summary>Closes a preview and rejects delayed confirmations.</summary>
    /// <returns>The kernel shutdown.</returns>
    internal Task CloseAsync()
    {
        _closed = true;
        return StopAsync();
    }

    /// <summary>Creates plain labels without reading execution options from the notebook.</summary>
    /// <param name="cells">The parsed records.</param>
    /// <returns>Ordered labels.</returns>
    private static string[] LabelsFor(ImmutableArray<NotebookCell> cells)
    {
        var labels = new string[cells.Length];
        for (var index = 0; index < labels.Length; index++)
        {
            labels[index] = $"{index + 1}  ·  {cells[index].Kind}";
        }

        return labels;
    }

    /// <summary>Refreshes derived cell state.</summary>
    private void UpdateCell()
    {
        Raise(nameof(Source));
        Raise(nameof(Saved));
        Raise(nameof(HasResult));
        Raise(nameof(Result));
        Raise(nameof(CanRun));
        Raise(nameof(CanApply));
    }
}
