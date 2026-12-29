// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Opens and folds one workspace sidebar.</summary>
/// <param name="isPinned">Whether the panel stays open.</param>
/// <param name="save">Remembers whether it does.</param>
/// <param name="width">Preferred expanded width.</param>
/// <param name="saveWidth">Saves a completed resize.</param>
internal sealed class PanelViewModel(bool isPinned, Action<bool> save, double width, Action<double> saveWidth) : ViewModel
{
    /// <summary>Gets the preferred expanded width before the window constrains it.</summary>
    public double Width { get; private set; } = width;

    /// <summary>Gets or sets a value indicating whether the panel stays open next to the task. Otherwise it is a narrow bar that opens over the task.</summary>
    public bool IsPinned
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            IsOpen = value;
            Raise(nameof(PinTip));
            save(value);
        }
    } = isPinned;

    /// <summary>Gets or sets a value indicating whether the whole panel is shown.</summary>
    public bool IsOpen
    {
        get;

        // Nothing but the pin folds a panel that stays open.
        set => Set(ref field, value || IsPinned);
    } = isPinned;

    /// <summary>Gets what the pin does now.</summary>
    public string PinTip => IsPinned ? "Fold this panel into a narrow bar" : "Keep this panel open";

    /// <summary>Remembers a completed resize without saving transient window constraints.</summary>
    /// <param name="value">Expanded width.</param>
    internal void Resize(double value)
    {
        Width = value;
        saveWidth(value);
    }

    /// <summary>Shows the whole panel.</summary>
    internal void Open() => IsOpen = true;

    /// <summary>Goes back to the narrow bar after the user has chosen something, unless the panel stays open.</summary>
    internal void Fold() => IsOpen = false;
}
