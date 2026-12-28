// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Asks the user before something is deleted.</summary>
internal sealed class ConfirmViewModel : ViewModel
{
    /// <summary>What to do when the user agrees.</summary>
    private Action _act = static () => { };

    /// <summary>Gets a value indicating whether a question is shown.</summary>
    public bool IsOpen { get; private set => Set(ref field, value); }

    /// <summary>Gets the question.</summary>
    public string Title { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets what happens then.</summary>
    public string Text { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the name of the button that does it, or an empty string when there is only something to say.</summary>
    public string Action { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the name of the button that closes the question.</summary>
    public string Close { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Asks the user.</summary>
    /// <param name="title">The question.</param>
    /// <param name="text">What happens then.</param>
    /// <param name="action">The name of the button that does it.</param>
    /// <param name="act">What to do when the user agrees.</param>
    internal void Ask(string title, string text, string action, Action act)
    {
        _act = act;
        (Title, Text, Action, Close, IsOpen) = (title, text, action, "Cancel", true);
    }

    /// <summary>Tells the user why something does not work.</summary>
    /// <param name="title">What does not work.</param>
    /// <param name="text">Why.</param>
    internal void Tell(string title, string text) => (Title, Text, Action, Close, IsOpen) = (title, text, string.Empty, "Close", true);

    /// <summary>Does it.</summary>
    internal void Accept()
    {
        if (!IsOpen || Action.Length == 0)
        {
            return;
        }

        IsOpen = false;
        var action = _act;
        _act = static () => { };
        action();
    }

    /// <summary>Does nothing.</summary>
    internal void Cancel()
    {
        _act = static () => { };
        IsOpen = false;
    }
}
