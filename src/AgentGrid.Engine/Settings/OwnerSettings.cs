// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Settings;

/// <summary>Holds the owner's settings and notices when the owner changes them.</summary>
internal sealed class OwnerSettings
{
    /// <summary>The node's folder.</summary>
    private readonly NodeStore _store;

    /// <summary>The settings.</summary>
    private volatile NodeSettings _current;

    /// <summary>When the file last changed.</summary>
    private DateTime _changedAt;

    /// <summary>Initializes a new instance of the <see cref="OwnerSettings"/> class.</summary>
    /// <param name="store">The node's folder.</param>
    public OwnerSettings(NodeStore store)
    {
        _store = store;
        _current = store.LoadSettings();
        _changedAt = ReadChangeTime();
    }

    /// <summary>Gets the settings.</summary>
    public NodeSettings Current => _current;

    /// <summary>Loads the settings again when the file has changed. A damaged file changes nothing.</summary>
    /// <returns>Whether the settings changed.</returns>
    internal bool Reload()
    {
        var changedAt = ReadChangeTime();
        if (changedAt == _changedAt)
        {
            return false;
        }

        _changedAt = changedAt;
        try
        {
            _current = _store.LoadSettings();
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
            return false;
        }
    }

    /// <summary>Reads when the file last changed.</summary>
    /// <returns>The time.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private DateTime ReadChangeTime() => File.GetLastWriteTimeUtc(_store.SettingsPath);
}
