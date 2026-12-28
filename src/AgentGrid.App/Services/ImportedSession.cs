// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>A reviewed CLI transcript or an existing Git worktree retained by the Master.</summary>
/// <param name="Id">Stable identity within a host, account and project.</param>
/// <param name="Kind">The CLI format.</param>
/// <param name="HostId">The account's paired host.</param>
/// <param name="InstallationId">The configured account on that host.</param>
/// <param name="Account">The account's display name.</param>
/// <param name="ProjectId">The project selected during import.</param>
/// <param name="Source">The explicit file or worktree selected for import.</param>
/// <param name="Folder">The workspace reported by the history.</param>
/// <param name="SessionId">The provider session, when the format supplies one.</param>
/// <param name="Title">The first user message or worktree name.</param>
/// <param name="Text">User and assistant text, without tools or reasoning.</param>
/// <param name="Updated">The source modification time.</param>
/// <param name="IsWorktree">Whether this record describes a workspace without a transcript.</param>
internal sealed record ImportedSession(
    string Id,
    AgentKind Kind,
    Guid HostId,
    string InstallationId,
    string Account,
    Guid ProjectId,
    string Source,
    string Folder,
    string SessionId,
    string Title,
    string Text,
    DateTimeOffset Updated,
    bool IsWorktree)
{
    /// <summary>Gets the expiry of the explicitly retained Master copy.</summary>
    public DateTimeOffset RetainedUntil { get; init; }

    /// <summary>Gets whether the format supplies a native session identifier.</summary>
    public bool HasNativeSession => !IsWorktree && Kind is AgentKind.Claude or AgentKind.Codex && Guid.TryParseExact(SessionId, "D", out _);

    /// <summary>Gets the import's capability before host availability is checked.</summary>
    public string Access => (HasNativeSession, ProjectId == Guid.Empty) switch
    {
        (false, _) => "Read-only import",
        (true, true) => "Read-only import. Select the original project and preview again to enable resume.",
        _ => "Native session available on its original host and account",
    };

    /// <summary>Gets a readable project association for the reviewed record.</summary>
    internal string ProjectLabel => ProjectId == Guid.Empty ? "No project selected" : $"Project {ProjectId}";

    /// <summary>Matches the full transcript and its provenance.</summary>
    /// <param name="query">The literal search text.</param>
    /// <returns>Whether this record matches.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool Matches(string query) => string.Join('\n', Title, Text, Account, Folder, Source, Kind.ToString(), HostId.ToString(), ProjectId.ToString())
        .Contains(query, StringComparison.OrdinalIgnoreCase);
}
