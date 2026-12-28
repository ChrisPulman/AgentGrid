// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>Refreshes explicit local retention when the draft shelf is shown.</summary>
internal sealed partial class ComposerView
{
    /// <summary>Removes expired copies before displaying the shelf.</summary>
    /// <param name="sender">The draft flyout.</param>
    /// <param name="args">The opening event.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void OnDraftShelfOpened(object? sender, EventArgs args) => Composer?.Drafts.Refresh();
}
