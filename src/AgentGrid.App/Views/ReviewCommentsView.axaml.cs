// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows anchored review comments and an explicit send confirmation.</summary>
internal sealed partial class ReviewCommentsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="ReviewCommentsView"/> class.</summary>
    public ReviewCommentsView() => InitializeComponent();

    /// <summary>Reviews spoken feedback without submitting the comment.</summary>
    /// <param name="sender">Invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnVoice(object? sender, Avalonia.Interactivity.RoutedEventArgs args) =>
        await VoiceEditor.OpenAsync(ReviewDraft, "Dictate review feedback");
}
