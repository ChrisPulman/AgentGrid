// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;
using Avalonia.Input;

namespace AgentGrid.App.Views;

/// <summary>Provides a keyboard equivalent of the native close control on non-transactional dialogs.</summary>
internal static class DialogKeys
{
    /// <summary>Handles Escape only after child controls have had the opportunity to consume it.</summary>
    /// <param name="sender">The dialog.</param>
    /// <param name="args">The bubbling key event.</param>
    internal static void Dismiss(object? sender, KeyEventArgs args)
    {
        if (sender is not Window window || args.Handled || args.Key != Key.Escape || args.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        args.Handled = true;
        window.Close();
    }
}
