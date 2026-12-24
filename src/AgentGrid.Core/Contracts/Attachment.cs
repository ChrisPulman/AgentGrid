// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a file that belongs to a prompt. Its content is stored on the host under its hash.</summary>
/// <param name="Hash">The SHA-256 hash of the content in lowercase hexadecimal digits.</param>
/// <param name="Name">The name of the file.</param>
/// <param name="MediaType">The media type, such as <c>image/png</c>.</param>
/// <param name="Size">The size in bytes.</param>
internal sealed record Attachment(string Hash, string Name, string MediaType, long Size)
{
    /// <summary>Gets a value indicating whether agents can look at the file as an image.</summary>
    public bool IsImage => MediaType is "image/png" or "image/jpeg" or "image/gif" or "image/webp";
}
