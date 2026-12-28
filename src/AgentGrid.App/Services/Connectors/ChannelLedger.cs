// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reserves task and delivery identities across concurrent windows and Master restarts.</summary>
internal sealed class ChannelLedger
{
    /// <summary>Private directory containing only opaque identifiers.</summary>
    private readonly string _folder;

    /// <summary>Initializes a new instance of the <see cref="ChannelLedger"/> class.</summary>
    /// <param name="folder">Master profile.</param>
    internal ChannelLedger(string folder)
    {
        _folder = Path.Combine(folder, "channel-links");
        PrivateFile.CreateFolder(_folder);
    }

    /// <summary>Finds the task for this exact service, principal, location and conversation.</summary>
    /// <param name="source">Approved account.</param>
    /// <param name="post">Observed event.</param>
    /// <returns>The linked task or an empty identifier.</returns>
    internal Guid Find(ChannelSource source, ChannelPost post)
    {
        var path = ThreadPath(source, post);
        return File.Exists(path) ? new Guid(PrivateFile.Read(path)) : Guid.Empty;
    }

    /// <summary>Claims the conversation before submission, including duplicate events from another process.</summary>
    /// <param name="source">Approved account.</param>
    /// <param name="post">Observed event.</param>
    /// <param name="id">Proposed task.</param>
    /// <returns>Whether submission is allowed.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool Link(ChannelSource source, ChannelPost post, Guid id) =>
        PrivateFile.TryCreate(ThreadPath(source, post), id.ToByteArray());

    /// <summary>Prevents an ambiguous network failure from automatically replaying a reviewed delivery.</summary>
    /// <param name="source">Approved account.</param>
    /// <param name="post">Observed event.</param>
    /// <param name="text">Exact reviewed content.</param>
    /// <returns>Whether delivery is allowed.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal bool Reserve(ChannelSource source, ChannelPost post, string text) =>
        PrivateFile.TryCreate($"{ThreadPath(source, post)}.{Digest(text)}", []);

    /// <summary>Hashes identifiers without persisting account credentials.</summary>
    /// <param name="value">Identity components.</param>
    /// <returns>A file name component.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Includes the range and row identity for Google, which has no message threads.</summary>
    /// <param name="source">Approved connection.</param>
    /// <param name="post">Observed event.</param>
    /// <returns>The private path.</returns>
    private string ThreadPath(ChannelSource source, ChannelPost post)
    {
        var thread = source.Kind == ChannelKind.Google ? post.EventId : post.ThreadId;
        var identity = $"{source.Kind}\0{source.Target}\0{source.Sender}\0{thread}";
        return Path.Combine(_folder, Digest(identity));
    }
}
