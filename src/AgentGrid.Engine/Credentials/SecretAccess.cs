// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.Credentials;

/// <summary>Resolves an explicitly approved set on the executing host.</summary>
/// <param name="node">Private node profile.</param>
/// <param name="owner">Authenticated submitting peer.</param>
/// <param name="request">Current provider turn.</param>
/// <param name="clock">The approval clock.</param>
internal sealed class SecretAccess(string node, string? owner, RunRequest request, TimeProvider clock)
{
    /// <summary>Maximum size of a single credential in the process environment.</summary>
    private const int MaximumSize = 8192;

    /// <summary>The public refusal, independent of provider diagnostics.</summary>
    private const string Refusal = "Project secret unavailable. Check the node grant, expiry and credential store.";

    /// <summary>Grants that must still be valid during execution.</summary>
    private readonly List<SecretGrant> _selected = [];

    /// <summary>Gets the actual project scope.</summary>
    private Guid Project => request.ProjectId == Guid.Empty ? request.ToolProjectId : request.ProjectId;

    /// <summary>Gets a fresh protected environment after approval.</summary>
    /// <param name="cloud">Whether this is a hosted provider.</param>
    /// <param name="approve">One interactive authorization for this run.</param>
    /// <param name="resolve">The host's local store reader.</param>
    /// <param name="token">Run lifetime.</param>
    /// <returns>The protected environment, or null when no credentials were requested.</returns>
    /// <exception cref="InvalidOperationException">Authorization or credential lookup failed.</exception>
    internal async Task<SecretShield?> OpenAsync(
        bool cloud,
        Func<RunActivity, CancellationToken, Task<bool>> approve,
        Func<string, string, CancellationToken, Task<string>> resolve,
        CancellationToken token)
    {
        var names = SecretRequest.Read(request.Prompt);
        if (names.Length == 0)
        {
            return null;
        }

        var declined = false;
        try
        {
            Select(names, cloud);
            var activity = new RunActivity("Allow project secrets for this run?", $"Allow {request.AgentName} and children to read {string.Join(", ", names)} on {Environment.MachineName}?");
            if (!await approve(activity, token).ConfigureAwait(false))
            {
                declined = true;
                throw new InvalidOperationException(Refusal);
            }

            RequireCurrent();
            Audit(names, "approved");
            var shield = await ResolveAsync(resolve, token).ConfigureAwait(false);
            RequireCurrent();
            Audit(names, "resolved");
            return shield;
        }
        catch (Exception error) when (!token.IsCancellationRequested && error is not OutOfMemoryException)
        {
            Audit(names, declined ? "denied" : "refused");
            throw new InvalidOperationException(declined ? "Project secret request denied. No credential was read." : Refusal);
        }
    }

    /// <summary>Rechecks the exact approved versions and their deadlines.</summary>
    /// <exception cref="InvalidOperationException">The authorization expired or changed.</exception>
    internal void RequireCurrent()
    {
        var grants = new SecretRegistry(node).List(Project, owner!);
        foreach (var grant in _selected)
        {
            if (grant.Expires <= clock.GetUtcNow() || Array.IndexOf(grants, grant) < 0)
            {
                throw new InvalidOperationException(Refusal);
            }
        }
    }

    /// <summary>Rejects missing or expired references before displaying a question.</summary>
    /// <param name="names">Explicit requested names.</param>
    /// <param name="cloud">Provider hosting mode.</param>
    /// <exception cref="InvalidOperationException">The grant is unavailable.</exception>
    private void Select(string[] names, bool cloud)
    {
        if (cloud || owner is null || Project == Guid.Empty || request.Permission == PermissionLevel.ReadOnly)
        {
            throw new InvalidOperationException(Refusal);
        }

        var grants = new SecretRegistry(node).List(Project, owner);
        foreach (var name in names)
        {
            var grant = Array.Find(grants, candidate => candidate.Name == name && candidate.Expires > clock.GetUtcNow());
            _selected.Add(grant ?? throw new InvalidOperationException(Refusal));
        }
    }

    /// <summary>Reads each named value without attaching it to a request or settings.</summary>
    /// <param name="resolve">The selected adapter.</param>
    /// <param name="token">Run lifetime.</param>
    /// <returns>The local child environment.</returns>
    /// <exception cref="InvalidOperationException">The store returned unusable material.</exception>
    private async Task<SecretShield> ResolveAsync(Func<string, string, CancellationToken, Task<string>> resolve, CancellationToken token)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var grant in _selected)
        {
            token.ThrowIfCancellationRequested();
            var value = await resolve(grant.Source, grant.Reference, token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumSize || value.AsSpan().ContainsAny('\r', '\n', '\0'))
            {
                throw new InvalidOperationException(Refusal);
            }

            values.Add(grant.Name, value);
        }

        var shield = new SecretShield(values);
        if (shield.Contains(request.Prompt) || shield.Contains(request.Instructions))
        {
            throw new InvalidOperationException(Refusal);
        }

        return shield;
    }

    /// <summary>Writes a private append-only decision event without credential references or values.</summary>
    /// <param name="names">Validated public aliases.</param>
    /// <param name="decision">Fixed decision label.</param>
    private void Audit(string[] names, string decision)
    {
        var directory = Path.Combine(PreviewGrants.Folder(node, nameof(node)), "secret-audit");
        PrivateFile.CreateFolder(directory);
        _ = PreviewGrants.Folder(directory, nameof(node));
        var now = clock.GetUtcNow();
        var file = Path.Combine(directory, $"{now.UtcTicks}-{Guid.NewGuid():N}.txt");
        var record = $"{now:O} project={Project:N} task={request.TaskId:N} run={request.RunId:N} peer={owner} decision={decision} names={string.Join(',', names)}\n";
        PrivateFile.Write(file, Encoding.UTF8.GetBytes(record));
    }
}
