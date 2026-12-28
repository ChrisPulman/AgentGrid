// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Plugins;
using Avalonia;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Displays attributable plain text panels from approved manifests.</summary>
internal sealed class PluginPanels : ItemsControl
{
    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(ItemsControl);

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PluginRuntime.Changed += Refresh;
        Refresh(null, EventArgs.Empty);
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        PluginRuntime.Changed -= Refresh;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Removes revoked entries and displays the latest approved content.</summary>
    /// <param name="sender">The runtime.</param>
    /// <param name="args">The refresh event.</param>
    private void Refresh(object? sender, EventArgs args)
    {
        var panels = new List<PluginManifest>();
        foreach (var manifest in PluginRuntime.Active)
        {
            if (manifest.Panel.Length > 0)
            {
                panels.Add(manifest);
            }
        }

        ItemsSource = panels;
        IsVisible = panels.Count > 0;
    }
}
