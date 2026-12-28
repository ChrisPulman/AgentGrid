// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core;
using Avalonia;
using Avalonia.Media;

namespace AgentGrid.App.Plugins;

/// <summary>Publishes the installed contributions to the Master on its UI thread.</summary>
internal static class PluginRuntime
{
    /// <summary>The main theme resource.</summary>
    private const string Accent = "AccentBrush";

    /// <summary>The contrasting label resource.</summary>
    private const string Foreground = "OnAccentBrush";

    /// <summary>Signals changes to live views.</summary>
    internal static event EventHandler? Changed;

    /// <summary>Gets the private installation store.</summary>
    internal static PluginStore Store { get; } = new(Path.Combine(AgentGridPaths.Master, "plugins"));

    /// <summary>Gets the active contributions in stable identifier order.</summary>
    internal static PluginManifest[] Active { get; private set; } = [];

    /// <summary>Refreshes all views from verified snapshots without fetching remote content.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static void Refresh() => Refresh(Store);

    /// <summary>Publishes the approved set for the current desktop profile.</summary>
    /// <param name="store">The active profile's plugin store.</param>
    internal static void Refresh(PluginStore store)
    {
        var manifests = new List<PluginManifest>();
        var accent = string.Empty;
        foreach (var package in store.Load().Values)
        {
            var manifest = package.Manifest;
            manifests.Add(manifest);
            if (manifest.Accent.Length > 0)
            {
                accent = manifest.Accent;
            }
        }

        Active = [.. manifests];
        ApplyAccent(accent);
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Applies the accent with a readable label or restores theme defaults.</summary>
    /// <param name="accent">A validated RGB color or the empty string.</param>
    private static void ApplyAccent(string accent)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        if (Color.TryParse(accent, out var color))
        {
            app.Resources[Accent] = new SolidColorBrush(color);
            app.Resources[Foreground] = Contrast(color);
        }
        else
        {
            _ = app.Resources.Remove(Accent);
            _ = app.Resources.Remove(Foreground);
        }
    }

    /// <summary>Selects a label color by relative luminance.</summary>
    /// <param name="color">The approved accent.</param>
    /// <returns>A contrasting foreground.</returns>
    private static ISolidColorBrush Contrast(Color color)
    {
        const double red = 0.2126;
        const double green = 0.7152;
        const double blue = 0.0722;
        const double cutoff = 0.179;
        var luminance = (Linear(color.R) * red) + (Linear(color.G) * green) + (Linear(color.B) * blue);
        return luminance > cutoff ? Brushes.Black : Brushes.White;
    }

    /// <summary>Converts an sRGB channel to linear intensity.</summary>
    /// <param name="channel">An eight-bit channel.</param>
    /// <returns>The normalized linear intensity.</returns>
    private static double Linear(byte channel)
    {
        const double threshold = 0.04045;
        const double divisor = 12.92;
        const double offset = 0.055;
        const double exponent = 2.4;
        var value = channel / (double)byte.MaxValue;
        return value <= threshold ? value / divisor : Math.Pow((value + offset) / (1 + offset), exponent);
    }
}
