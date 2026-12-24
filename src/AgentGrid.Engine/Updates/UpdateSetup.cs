// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Updates;

namespace AgentGrid.Engine.Updates;

/// <summary>Says how the program that runs a node can be updated.</summary>
/// <param name="Program">The program folder.</param>
/// <param name="Trust">Knows who may publish a version.</param>
/// <param name="Route">Who replaces the programs.</param>
/// <param name="StagePath">Where the files of a new version wait for the one who installs them.</param>
/// <param name="Rehearse">Tries the version in a folder with a copy of the settings from the node's folder, and says what is wrong with it.</param>
/// <param name="CanRestart">Says whether the program may start again now without disturbing its user.</param>
internal sealed record UpdateSetup(
    ProgramFolder Program,
    UpdateTrust Trust,
    UpdateRoute Route,
    string StagePath,
    Func<string, string, CancellationToken, Task<string>> Rehearse,
    Func<bool> CanRestart)
{
    /// <summary>Finds out how this program can be updated.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="isService">Whether the Windows service has started this program.</param>
    /// <param name="canRestart">Says whether the program may start again now without disturbing its user.</param>
    /// <returns>The way to update it, or <see langword="null"/> for a build that is still in development.</returns>
    internal static UpdateSetup? Create(ProgramFolder program, bool isService, Func<bool> canRestart)
    {
        // Only a published program consists of the files on the list. A runtime that loads assemblies tells them to the program.
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is not null)
        {
            return null;
        }

        var other = isService ? UpdateRoute.Service : UpdateRoute.Owner;
        var route = OperatingSystem.IsWindows() ? other : UpdateRoute.None;
        return program.CanChange()
            ? new(program, UpdateTrust.BuiltIn, UpdateRoute.InPlace, program.NextPath, Rehearsal.RunAsync, canRestart)
            : new(program, UpdateTrust.BuiltIn, route, GetSharedPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), Rehearsal.RunAsync, canRestart);
    }

    /// <summary>Gets the folder where the Windows service and an administrator look for the files of a user's node. It does not depend on settings that they cannot see.</summary>
    /// <param name="localData">The user's folder for data of programs.</param>
    /// <returns>The folder.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string GetSharedPath(string localData) => Path.Combine(localData, "AgentGrid", "update");
}
