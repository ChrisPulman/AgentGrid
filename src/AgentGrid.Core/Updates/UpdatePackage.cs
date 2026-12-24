// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace AgentGrid.Core.Updates;

/// <summary>Is the signed list of files of one version. Every package of AgentGrid contains it, for all platforms.</summary>
internal sealed class UpdatePackage
{
    /// <summary>The name of the file with the list. It lies next to the programs.</summary>
    internal const string FileName = "agentgrid.update";

    /// <summary>The product that this program updates.</summary>
    internal const string Product = "AgentGrid";

    /// <summary>The largest list to accept.</summary>
    internal const int MaxSize = 1024 * 1024;

    /// <summary>The largest file to accept.</summary>
    private const long MaxFile = 512L * 1024 * 1024;

    /// <summary>The most characters in the name of a file.</summary>
    private const int MaxName = 100;

    /// <summary>The digits in a hash.</summary>
    private const int HashLength = 64;

    /// <summary>The characters in the name of a file. None of them can lead to another folder.</summary>
    private static readonly SearchValues<char> _nameCharacters = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789._-");

    /// <summary>The digits of a hash.</summary>
    private static readonly SearchValues<char> _digits = SearchValues.Create("0123456789abcdef");

    /// <summary>Initializes a new instance of the <see cref="UpdatePackage"/> class.</summary>
    /// <param name="content">The signed list as it is stored and sent.</param>
    /// <param name="list">The list.</param>
    private UpdatePackage(byte[] content, UpdateList list) => (Content, List) = (content, list);

    /// <summary>Gets the signed list as it is stored and sent.</summary>
    public byte[] Content { get; }

    /// <summary>Gets the list.</summary>
    public UpdateList List { get; }

    /// <summary>Gets the version.</summary>
    public string Version => List.Version;

    /// <summary>Reads a signed list.</summary>
    /// <param name="content">The signed list.</param>
    /// <param name="trust">Knows who may sign it.</param>
    /// <returns>The list.</returns>
    /// <exception cref="InvalidDataException">The list is damaged, or somebody else signed it.</exception>
    internal static UpdatePackage Read(byte[] content, UpdateTrust trust)
    {
        try
        {
            var signed = content.Length <= MaxSize ? JsonSerializer.Deserialize(content, UpdateJsonContext.Default.SignedList) : null;
            if (signed is not { Content: not null, Signature: not null, Certificates: not null } || !trust.IsSatisfiedBy(signed))
            {
                throw new InvalidDataException("The update was not signed by the publisher of AgentGrid.");
            }

            var list = JsonSerializer.Deserialize(signed.Content, UpdateJsonContext.Default.UpdateList);
            return list is { Product: Product, Files: not null } && ReleaseVersion.TryParse(list.Version ?? string.Empty, out _) && AreValid(list.Files)
                ? new(content, list)
                : throw new InvalidDataException("The list of files is not one of AgentGrid.");
        }
        catch (Exception exception) when (exception is JsonException or CryptographicException)
        {
            throw new InvalidDataException("The list of files is damaged.", exception);
        }
    }

    /// <summary>Finds the list next to the programs in a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="trust">Knows who may sign it.</param>
    /// <returns>The list, or <see langword="null"/> when there is none, as in a build that is not a release.</returns>
    internal static UpdatePackage? Find(string folder, UpdateTrust trust)
    {
        var path = Path.Combine(folder, FileName);
        return File.Exists(path) ? Read(File.ReadAllBytes(path), trust) : null;
    }

    /// <summary>Finds the files an installation consists of.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="hasApp">Whether the installation has the desktop application.</param>
    /// <returns>The files, or none when the version does not exist for the platform.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal UpdateFile[] FindFiles(string platform, bool hasApp) =>
        Array.FindAll(List.Files, file => file.Platform == platform && (file.IsNode || hasApp));

    /// <summary>Checks that the names of files stay inside their folder and that their hashes are hashes.</summary>
    /// <param name="files">The files.</param>
    /// <returns>Whether they are valid.</returns>
    private static bool AreValid(UpdateFile[] files)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return Array.TrueForAll(files, file => IsValid(file) && known.Add($"{file.Platform}/{file.Name}"));
    }

    /// <summary>Checks one file.</summary>
    /// <param name="file">The file.</param>
    /// <returns>Whether it is valid.</returns>
    private static bool IsValid(UpdateFile file) =>
        file is { Platform: not null, Name.Length: > 0 and <= MaxName, Size: > 0 and <= MaxFile, Hash.Length: HashLength }
        && file.Name[0] != '.'
        && !string.Equals(file.Name, FileName, StringComparison.OrdinalIgnoreCase)
        && !file.Name.AsSpan().ContainsAnyExcept(_nameCharacters)
        && !file.Hash.AsSpan().ContainsAnyExcept(_digits);
}
