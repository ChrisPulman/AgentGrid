// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.App.Plugins;

/// <summary>A frozen permission review that can be installed without reopening its source.</summary>
/// <param name="Json">The exact manifest text.</param>
/// <param name="Origin">The local or remote package location.</param>
/// <param name="Commit">The pinned Git revision, if any.</param>
internal sealed record PluginPackage(string Json, string Origin, string Commit)
{
    /// <summary>Gets the validated contributions.</summary>
    internal PluginManifest Manifest { get; } = PluginManifest.Parse(Json);

    /// <summary>Gets the identity of the reviewed bytes.</summary>
    internal string Digest => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json)));

    /// <summary>Gets a plain text summary of every requested capability.</summary>
    internal string Description =>
        $"{Manifest.Name}   ·   {Manifest.Version}\n{Manifest.Id}   ·   Publisher declared as {Manifest.Author}\n"
        + $"Permissions   {string.Join(", ", Manifest.Permissions)}\n{Origin} {Commit}\nSHA-256   {Digest}"
        + Describe("Accent", Manifest.Accent) + Describe("File type", Manifest.Extension) + Describe("Language", Manifest.Language)
        + Describe("Editor insertion", Manifest.Snippet) + Describe("Panel text", Manifest.Panel);

    /// <summary>Formats one requested contribution.</summary>
    /// <param name="label">The permission label.</param>
    /// <param name="value">The content being approved.</param>
    /// <returns>A separate line when the capability is present.</returns>
    private static string Describe(string label, string value) => value.Length == 0 ? string.Empty : $"\n{label}   {value}";
}
