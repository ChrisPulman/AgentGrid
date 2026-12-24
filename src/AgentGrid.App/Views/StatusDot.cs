// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Is a small dot whose color shows how something is.</summary>
internal sealed class StatusDot : Border
{
    /// <summary>The property behind <see cref="Tone"/>.</summary>
    public static readonly StyledProperty<Tone> ToneProperty = AvaloniaProperty.Register<StatusDot, Tone>(nameof(Tone));

    /// <summary>Gets or sets how it is.</summary>
    public Tone Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ToneProperty)
        {
            return;
        }

        PseudoClasses.Set(":busy", Tone == Tone.Busy);
        PseudoClasses.Set(":good", Tone == Tone.Good);
        PseudoClasses.Set(":warning", Tone == Tone.Warning);
        PseudoClasses.Set(":bad", Tone == Tone.Bad);
    }
}
