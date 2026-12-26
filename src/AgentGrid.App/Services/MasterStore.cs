// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Keeps the master's settings in a file that only this user can read.</summary>
internal sealed class MasterStore
{
    /// <summary>The settings file.</summary>
    private readonly string _path;

    /// <summary>Initializes a new instance of the <see cref="MasterStore"/> class.</summary>
    /// <param name="folder">The master's folder.</param>
    public MasterStore(string folder)
    {
        PrivateFile.CreateFolder(folder);
        _path = Path.Combine(folder, "master.json");
        PastedPath = Path.Combine(folder, "pasted");
        UpdatesPath = Path.Combine(folder, "updates");
        ReleasePath = Path.Combine(folder, "release");
        Folder = folder;
    }

    /// <summary>Gets the folder for what the user pastes into a prompt.</summary>
    public string PastedPath { get; }

    /// <summary>Gets the folder for the files that hosts with another system need for their update.</summary>
    public string UpdatesPath { get; }

    /// <summary>Gets the folder for a new version of this program.</summary>
    public string ReleasePath { get; }

    /// <summary>Gets the master's folder.</summary>
    public string Folder { get; }

    /// <summary>Loads the settings.</summary>
    /// <returns>The settings, or new ones on the first start.</returns>
    internal MasterSettings Load()
    {
        if (!File.Exists(_path))
        {
            var created = new MasterSettings();
            Save(created);
            return created;
        }

        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(_path), MasterJsonContext.Default.MasterSettings) ?? new();
        }
        catch (JsonException)
        {
            // Keep the damaged file for the owner and start again.
            File.Move(_path, $"{_path}.damaged", overwrite: true);
            return new();
        }
    }

    /// <summary>Saves the settings.</summary>
    /// <param name="settings">The settings.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Save(MasterSettings settings) => PrivateFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(settings, MasterJsonContext.Default.MasterSettings));
}
