// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Services;

/// <summary>Is something the user should know.</summary>
/// <param name="Title">What happened, in few words.</param>
/// <param name="Text">The details.</param>
/// <param name="Open">Shows where it happened.</param>
/// <param name="IsUrgent">Whether work stands still until the user does something. Such a notice stays on the screen.</param>
internal sealed record Notice(string Title, string Text, Action Open, bool IsUrgent)
{
    /// <summary>Gets the destination for users navigating between notifications with a screen reader.</summary>
    public string OpenLabel => Questions is null ? $"{Title} · {Text}" : $"Open questions for {Text}";

    /// <summary>Gets the questions that the user can answer in the notice, or <see langword="null"/>.</summary>
    public QuestionDeckViewModel? Questions { get; init; }
}
