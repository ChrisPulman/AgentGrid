// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Is an answer that an agent suggests.</summary>
/// <param name="option">The answer.</param>
/// <param name="onChosen">Runs when the user chooses it.</param>
internal sealed class OptionViewModel(QuestionOption option, Action<OptionViewModel> onChosen) : ViewModel
{
    /// <summary>Gets the answer.</summary>
    public string Label => option.Label;

    /// <summary>Gets what it means.</summary>
    public string Description => option.Description;

    /// <summary>Gets a value indicating whether there is more to say about it.</summary>
    public bool HasDescription => option.Description.Length > 0;

    /// <summary>Gets or sets a value indicating whether the user has chosen it.</summary>
    public bool IsChosen
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                onChosen(this);
            }
        }
    }

    /// <summary>Describes it for a screen reader.</summary>
    /// <returns>The answer.</returns>
    public override string ToString() => Label;
}
