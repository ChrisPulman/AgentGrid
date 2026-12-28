// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace AgentGrid.App.Views;

/// <summary>Keeps actions created in code consistent with the compiled button templates.</summary>
internal static class ButtonPresentation
{
    /// <summary>Creates a button with a readable fallback when the standalone window has no application theme.</summary>
    /// <param name="text">The current action name.</param>
    /// <param name="symbol">The semantic template key.</param>
    /// <returns>The configured control.</returns>
    internal static Button Create(string text, string symbol)
    {
        var button = new Button();
        Set(button, text, symbol);
        return button;
    }

    /// <summary>Updates the displayed action, pointer hint and accessible name together.</summary>
    /// <param name="button">The target control.</param>
    /// <param name="text">The current action name.</param>
    /// <param name="symbol">The semantic template key.</param>
    internal static void Set(Button button, string text, string symbol)
    {
        button.Content = text;
        ToolTip.SetTip(button, text);
        AutomationProperties.SetName(button, text);
        button.ContentTemplate = Application.Current is { } app && app.TryGetResource(symbol, app.ActualThemeVariant, out var template) ? template as IDataTemplate : null;
    }
}
