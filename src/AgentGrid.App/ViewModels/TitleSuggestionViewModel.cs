// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Requests one title and leaves application to an explicit review.</summary>
/// <param name="source">The bounded task prompt.</param>
/// <param name="send">The isolated task orchestrator request.</param>
internal sealed class TitleSuggestionViewModel(string source, Func<string, CancellationToken, Task<string>> send) : ViewModel
{
    /// <summary>The cancellation boundary for this dialog.</summary>
    private CancellationTokenSource? _running;

    /// <summary>Whether this request has already been started.</summary>
    private bool _started;

    /// <summary>Whether the dialog has been dismissed.</summary>
    private bool _cancelled;

    /// <summary>Gets or sets the suggested title for review.</summary>
    public string Output
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanApply));
            }
        }
    } = string.Empty;

    /// <summary>Gets feedback without provider diagnostics or credentials.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Asking this task's orchestrator…";

    /// <summary>Gets whether the isolated request is still pending.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether an edited title can be accepted.</summary>
    public bool CanApply => !_cancelled && !Busy && !string.IsNullOrWhiteSpace(Output);

    /// <summary>Runs once on opening; the original click authorizes this bounded task prompt.</summary>
    /// <returns>Completion of the isolated request.</returns>
    internal async Task GenerateAsync()
    {
        if (_started || _cancelled)
        {
            return;
        }

        _started = true;
        var input = DraftSecrets.Redact(source);
        if (string.IsNullOrWhiteSpace(input) || DraftSecrets.Contains(input))
        {
            Status = "There is no safe task prompt to summarize. Leave the title unchanged.";
            return;
        }

        using var stop = new CancellationTokenSource();
        _running = stop;
        Busy = true;
        Raise(nameof(CanApply));
        try
        {
            var result = await send($"{GenerationDraft.Instruction(GenerationPurpose.Title)}\n\nTask prompt:\n{input}", stop.Token);
            if (!_cancelled && !stop.IsCancellationRequested)
            {
                Output = DraftSecrets.Redact(result);
                Status = string.IsNullOrWhiteSpace(Output)
                    ? "The orchestrator returned no title. Leave it unchanged or try again later."
                    : "Edit the suggestion, then choose Use title.";
            }
        }
        catch (OperationCanceledException)
        {
            Status = "Title suggestion cancelled.";
        }
        catch (InvalidOperationException)
        {
            Status = "This task's orchestrator is unavailable. Reconnect its host and try again.";
        }
        finally
        {
            _running = null;
            Busy = false;
            Raise(nameof(CanApply));
        }
    }

    /// <summary>Rejects late results when leaving the title unchanged.</summary>
    internal void Cancel()
    {
        _cancelled = true;
        _running?.Cancel();
        Output = string.Empty;
        Raise(nameof(CanApply));
    }

    /// <summary>Validates the edited title without renaming a task.</summary>
    /// <returns>The accepted title, or null.</returns>
    internal string? Accept()
    {
        var title = Output.Trim();
        Status = DraftSecrets.Contains(title) ? "Remove possible credentials from the title." : GenerationDraft.Validate(GenerationPurpose.Title, title);
        return CanApply && Status.Length == 0 ? title : null;
    }
}
