// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;

namespace AgentGrid.App.Services;

/// <summary>Disables control transitions and replaces animated busy indicators in every window.</summary>
internal static class MotionSettings
{
    /// <summary>The optional reduced motion styles belonging to each application.</summary>
    private static readonly ConditionalWeakTable<Application, MotionStyles> _styles = new();

    /// <summary>Installs reduced motion styles without changing busy indicator bindings.</summary>
    /// <param name="app">The application whose controls follow the preference.</param>
    /// <param name="reduced">Whether motion should be reduced.</param>
    internal static void Apply(Application app, bool reduced)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (reduced && !_styles.TryGetValue(app, out _))
        {
            MotionStyles styles = new();
            app.Styles.Add(styles);
            _styles.Add(app, styles);
        }
        else if (!reduced && _styles.TryGetValue(app, out var styles))
        {
            _ = app.Styles.Remove(styles);
            _ = _styles.Remove(app);
        }
    }
}
