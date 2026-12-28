// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Generation;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Stages a single editable drafting operation and authorizes only the request that was displayed.</summary>
internal sealed class GenerationViewModel : ViewModel
{
    /// <summary>Operation selected by the invoking editor.</summary>
    private readonly GenerationPurpose _purpose;

    /// <summary>Stores only user-approved endpoint metadata.</summary>
    private readonly Action<GenerationTarget?> _save;

    /// <summary>Transport for a single reviewed request.</summary>
    private readonly Func<GenerationRequest, CancellationToken, Task<string>> _send;

    /// <summary>Immutable request currently available for approval.</summary>
    private GenerationRequest? _request;

    /// <summary>Cancellation owned by the active operation.</summary>
    private CancellationTokenSource? _running;

    /// <summary>Revision used to discard a response after any source edit.</summary>
    private long _revision;

    /// <summary>Initializes a new instance of the <see cref="GenerationViewModel"/> class.</summary>
    /// <param name="purpose">Draft destination.</param>
    /// <param name="input">Proposed text to review.</param>
    /// <param name="target">Saved endpoint or offline mode.</param>
    /// <param name="save">Metadata persistence callback.</param>
    /// <param name="send">Optional test transport.</param>
    internal GenerationViewModel(
        GenerationPurpose purpose,
        string input,
        GenerationTarget? target,
        Action<GenerationTarget?> save,
        Func<GenerationRequest, CancellationToken, Task<string>>? send = null)
    {
        _purpose = purpose;
        _save = save;
        _send = send ?? GenerationTransport.SendAsync;
        Offline = target is null;
        Endpoint = target?.Endpoint ?? string.Empty;
        Model = target?.Model ?? string.Empty;
        TokenVariable = target?.TokenVariable ?? string.Empty;
        Input = DraftSecrets.Redact(input);
        Status = Input == input ? string.Empty : "Possible credentials were redacted. Review the source before continuing.";
    }

    /// <summary>Gets the active drafting tool.</summary>
    public string Heading => _purpose switch
    {
        GenerationPurpose.Title => "Suggest a task title",
        GenerationPurpose.Branch => "Suggest a branch name",
        GenerationPurpose.PullRequest => "Draft a pull request",
        _ => "Clean up transcript text",
    };

    /// <summary>Gets a description of what applying this result does.</summary>
    public string Description => _purpose switch
    {
        GenerationPurpose.Title => "Use the reviewed title to rename this conversation.",
        GenerationPurpose.Branch => "Fill the branch field. Creating the worktree is a separate action.",
        GenerationPurpose.PullRequest => "The first line becomes the title and the rest becomes the description. You still review publication separately.",
        _ => "Insert an edited copy in the composer. The original conversation stays intact.",
    };

    /// <summary>Gets or sets a value indicating whether to draft locally.</summary>
    public bool Offline { get; set => Edit(ref field, value); }

    /// <summary>Gets or sets the exact model URL.</summary>
    public string Endpoint { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the lightweight model identifier.</summary>
    public string Model { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the environment variable name, never its value.</summary>
    public string TokenVariable { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the reviewed input text.</summary>
    public string Input { get; set => Edit(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the editable proposal.</summary>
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

    /// <summary>Gets actionable feedback.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the exact request body, without credentials.</summary>
    public string Preview => _request?.Json ?? string.Empty;

    /// <summary>Gets the reviewed destination.</summary>
    public string Destination => _request?.Target.Endpoint ?? string.Empty;

    /// <summary>Gets a value indicating whether review is pending.</summary>
    public bool HasPreview => _request is not null;

    /// <summary>Gets a value indicating whether a send is in progress.</summary>
    public bool Busy => _running is not null;

    /// <summary>Gets a value indicating whether an editable result can be reviewed.</summary>
    public bool CanApply => !Busy && !string.IsNullOrWhiteSpace(Output);

    /// <summary>Creates an offline proposal or freezes an exact external request.</summary>
    internal void Prepare()
    {
        if (Busy)
        {
            return;
        }

        Invalidate();
        try
        {
            if (string.IsNullOrWhiteSpace(Input) || DraftSecrets.Contains(Input))
            {
                Status = "Enter source text without credentials.";
                return;
            }

            if (Offline)
            {
                Output = GenerationDraft.Suggest(_purpose, Input);
                Status = "Review and edit this local suggestion.";
                return;
            }

            _request = BuildRequest(Input);
            NotifyPreview();
            Status = "Review the destination and exact JSON before sending. The provider may charge for this request.";
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }
    }

    /// <summary>Sends exactly once, retaining no approval for retries.</summary>
    /// <returns>Completion of the reviewed operation.</returns>
    internal async Task SendAsync()
    {
        if (Busy || _request is not { } request)
        {
            return;
        }

        var revision = _revision;
        using var stop = new CancellationTokenSource();
        _running = stop;
        _request = null;
        NotifyPreview();
        Status = "Waiting for the model…";
        try
        {
            var text = await _send(request, stop.Token);
            if (revision == _revision && !stop.IsCancellationRequested)
            {
                Output = DraftSecrets.Redact(text);
                Status = Output == text ? "Review and edit the model response." : "Possible credentials were redacted from the result.";
            }
        }
        catch (OperationCanceledException)
        {
            Status = "Generation cancelled. Review the request to try again.";
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }
        finally
        {
            _running = null;
            NotifyPreview();
        }
    }

    /// <summary>Stores endpoint metadata only for this type of draft.</summary>
    internal void SaveDefaults()
    {
        try
        {
            _save(Offline ? null : BuildRequest("Validate destination").Target);
            Status = "Default saved for this drafting tool. No source text or results were saved.";
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status = "Could not save the default. Check access to the Master settings folder.";
        }
    }

    /// <summary>Revokes review and interrupts pending requests.</summary>
    internal void Cancel()
    {
        _running?.Cancel();
        Invalidate();
    }

    /// <summary>Validates edited output without performing any external action.</summary>
    /// <returns>The reviewed text, or null when invalid.</returns>
    internal string? Accept()
    {
        var result = Output.Trim();
        Status = DraftSecrets.Contains(result) ? "Remove possible credentials from the result." : GenerationDraft.Validate(_purpose, result);
        return CanApply && Status.Length == 0 ? result : null;
    }

    /// <summary>Validates the source of a per-purpose model request.</summary>
    /// <param name="input">Reviewed text.</param>
    /// <returns>The immutable request.</returns>
    /// <exception cref="InvalidOperationException">Suspect credentials in destination metadata.</exception>
    private GenerationRequest BuildRequest(string input)
    {
        if (DraftSecrets.Contains(Endpoint) || DraftSecrets.Contains(Model) || DraftSecrets.Contains(TokenVariable))
        {
            throw new InvalidOperationException("Enter a URL and model without credentials. Use only a variable name for authentication.");
        }

        return GenerationTransport.Prepare(new(Endpoint.Trim(), Model.Trim(), TokenVariable.Trim()), GenerationDraft.Instruction(_purpose), input);
    }

    /// <summary>Revokes approval after changing any reviewed field.</summary>
    /// <typeparam name="T">Field type.</typeparam>
    /// <param name="storage">Backing storage.</param>
    /// <param name="value">New value.</param>
    /// <param name="name">Property name.</param>
    private void Edit<T>(ref T storage, T value, [CallerMemberName] string name = "")
    {
        if (Set(ref storage, value, name))
        {
            Invalidate();
        }
    }

    /// <summary>Revokes stale approval and prior generated output.</summary>
    private void Invalidate()
    {
        _revision++;
        _request = null;
        Output = string.Empty;
        Status = string.Empty;
        NotifyPreview();
    }

    /// <summary>Updates preview controls atomically.</summary>
    private void NotifyPreview()
    {
        Raise(nameof(Preview));
        Raise(nameof(Destination));
        Raise(nameof(HasPreview));
        Raise(nameof(Busy));
        Raise(nameof(CanApply));
    }
}
