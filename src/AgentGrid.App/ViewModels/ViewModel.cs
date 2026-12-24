// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Tells the user interface when a value changes.</summary>
internal class ViewModel : INotifyPropertyChanged
{
    /// <summary>Initializes a new instance of the <see cref="ViewModel"/> class.</summary>
    private protected ViewModel()
    {
    }

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Changes a value and reports it when it is different.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="field">The value.</param>
    /// <param name="value">The new value.</param>
    /// <param name="name">The property.</param>
    /// <returns>Whether the value is different.</returns>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    /// <summary>Reports that a value changed.</summary>
    /// <param name="name">The property.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new(name));
}
