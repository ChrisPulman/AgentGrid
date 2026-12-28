// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Memory;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a provider's own subagent separately from grid delegation.</summary>
/// <param name="lane">Owning run.</param>
/// <param name="id">Opaque display identity.</param>
/// <param name="number">Sequence within the lane.</param>
internal sealed class NativeChildViewModel(LaneViewModel lane, string id, int number) : ViewModel
{
    /// <summary>Active provider capability.</summary>
    private NativeChildEvent? _route;

    /// <summary>Nested parent if supplied.</summary>
    private string _parent = string.Empty;

    /// <summary>Whether a command is awaiting confirmation.</summary>
    private bool _busy;

    /// <summary>Gets the provider label.</summary>
    public string Name { get; private set => Set(ref field, value); } = $"Subagent {number}";

    /// <summary>Gets the latest state.</summary>
    public string State { get; private set => Set(ref field, value); } = "Reported";

    /// <summary>Gets the state indicator shared with task cards.</summary>
    public Tone Tone => State switch
    {
        "Starting" or "Running" => Tone.Busy,
        "Completed" => Tone.Good,
        "Failed" => Tone.Bad,
        "Stopped" => Tone.Warning,
        _ => Tone.Idle,
    };

    /// <summary>Gets the immediate parent.</summary>
    public string Parent => _parent.Length == 0 ? lane.Place : lane.FindChild(_parent)?.Name ?? "Nested subagent";

    /// <summary>Gets public messages.</summary>
    public string Transcript { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets observed tools.</summary>
    public string Tools { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets informational token counts.</summary>
    public string Usage { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the proposed message.</summary>
    public string FollowUp { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets feedback on the last command.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether interruption is available.</summary>
    public bool CanStop => !_busy && _route is not null && lane.ControlChild is not null;

    /// <summary>Gets a value indicating whether the child accepts messages.</summary>
    public bool CanFollowUp => CanStop && _route is { CanMessage: true };

    /// <summary>Gets an explanation of unavailable actions.</summary>
    public string ControlHint => (_busy, CanStop, CanFollowUp) switch
    {
        (true, _, _) => "Waiting for provider confirmation…",
        (_, _, true) => string.Empty,
        (_, true, _) => "Direct messages are unavailable for this child. Stop leaves the parent running.",
        _ => "Controls require an active child with provider support.",
    };

    /// <summary>Gets the display identifier.</summary>
    internal string Id { get; } = id;

    /// <summary>Updates the nested parent name.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RefreshParent() => Raise(nameof(Parent));

    /// <summary>Applies incremental provider output.</summary>
    /// <param name="update">Child notification.</param>
    internal void Apply(NativeChildEvent update)
    {
        if (update.Name.Length > 0)
        {
            Name = update.Name;
        }

        if (update.ParentId.Length > 0)
        {
            _parent = update.ParentId;
            RefreshParent();
        }

        if (update.Tool.Length > 0)
        {
            Tools = Append(Tools, $"\n{update.Tool} {update.Text}".TrimEnd());
        }
        else if (update.Text.Length > 0)
        {
            Transcript = Append(Transcript, update.Text);
        }

        ApplyState(update);
        ApplyUsage(update);
    }

    /// <summary>Releases the active capability.</summary>
    internal void End()
    {
        _route = null;
        if (State == "Running")
        {
            State = "Parent ended";
            Raise(nameof(Tone));
        }

        RefreshActions();
    }

    /// <summary>Requests a child interruption.</summary>
    /// <returns>Provider confirmation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StopAsync() => ActAsync(true);

    /// <summary>Sends a follow-up to the active child.</summary>
    /// <returns>Provider confirmation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SendAsync() => ActAsync(false);

    /// <summary>Validates a proposed follow-up.</summary>
    /// <param name="text">Proposed text.</param>
    /// <param name="stop">Whether the command is an interruption.</param>
    /// <returns>Whether the message cannot be sent.</returns>
    private static bool InvalidMessage(string text, bool stop)
    {
        const int Limit = 4000;
        return !stop && (text.Length is 0 or > Limit || MemoryCore.ContainsSecret(text));
    }

    /// <summary>Bounds the visible history.</summary>
    /// <param name="history">Earlier content.</param>
    /// <param name="delta">Incoming content.</param>
    /// <returns>Recent text.</returns>
    private static string Append(string history, string delta)
    {
        const int Limit = 32_000;
        var text = history.Length == 0 ? delta.TrimStart('\n') : history + delta;
        return text.Length <= Limit ? text : $"…{text[^Limit..]}";
    }

    /// <summary>Shows the supplied usage without changing task accounting.</summary>
    /// <param name="update">Child notification.</param>
    private void ApplyUsage(NativeChildEvent update)
    {
        if (update.InputTokens.HasValue || update.OutputTokens.HasValue)
        {
            Usage = $"Tokens   {update.InputTokens?.ToString() ?? "—"} in   ·   {update.OutputTokens?.ToString() ?? "—"} out";
        }
    }

    /// <summary>Applies lifecycle and control changes.</summary>
    /// <param name="update">Child event.</param>
    private void ApplyState(NativeChildEvent update)
    {
        if (update.State.Length == 0)
        {
            return;
        }

        State = update.State;
        Raise(nameof(Tone));
        if (State is "Completed" or "Failed" or "Stopped")
        {
            End();
        }
        else if (update.ControlId != Guid.Empty && update.RunId != Guid.Empty && update.HostId != Guid.Empty)
        {
            _route = update;
            RefreshActions();
        }
    }

    /// <summary>Refreshes command availability.</summary>
    private void RefreshActions()
    {
        Raise(nameof(CanStop));
        Raise(nameof(CanFollowUp));
        Raise(nameof(ControlHint));
    }

    /// <summary>Issues a single command to the selected child.</summary>
    /// <param name="stop">Whether to interrupt.</param>
    /// <returns>Completion of the provider request.</returns>
    private async Task ActAsync(bool stop)
    {
        if (_route is not { } route || lane.ControlChild is not { } send || !(stop ? CanStop : CanFollowUp))
        {
            return;
        }

        var text = stop ? string.Empty : FollowUp.Trim();
        if (InvalidMessage(text, stop))
        {
            Message = "Enter up to 4,000 characters without credentials.";
            return;
        }

        _busy = true;
        RefreshActions();
        try
        {
            Message = await send(lane.Key.RunId, route, stop, text);
            if (Message.Length == 0)
            {
                Message = stop ? "Stop requested." : "Follow-up sent.";
                if (!stop)
                {
                    FollowUp = string.Empty;
                }
            }
        }
        finally
        {
            _busy = false;
            RefreshActions();
        }
    }
}
