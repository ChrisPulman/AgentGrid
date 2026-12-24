// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Records the replacement of programs, so that it can be finished or taken back after a crash or a power cut.</summary>
/// <param name="Phase">What is happening.</param>
/// <param name="Version">The new version.</param>
/// <param name="Previous">The name of the folder with the old files.</param>
/// <param name="Files">The files in the order in which they are replaced.</param>
/// <param name="Added">The ones that the old version did not have.</param>
/// <param name="Program">The hash of the new node program. When another one is in place, somebody has installed AgentGrid again.</param>
/// <param name="Starts">How often the new version was started before it proved itself.</param>
/// <param name="Problem">Why the old version is put back, or an empty string.</param>
internal sealed record UpdateJournal(
    UpdatePhase Phase,
    string Version,
    string Previous,
    string[] Files,
    string[] Added,
    string Program,
    int Starts,
    string Problem);
