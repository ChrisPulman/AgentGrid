// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;

namespace AgentGrid.Engine.Updates;

/// <summary>Puts the files of a new version into a folder and checks each of them on the way.</summary>
internal static class UpdateStage
{
    /// <summary>What everybody may do with a program, and what only its owner may do.</summary>
    private const UnixFileMode ProgramMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>The size of the pieces in which a file is copied.</summary>
    private const int PieceSize = 128 * 1024;

    /// <summary>Finds the files of a version that differ from the installed ones.</summary>
    /// <param name="package">The version.</param>
    /// <param name="platform">The platform of this host.</param>
    /// <param name="program">The installed files.</param>
    /// <returns>The files.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UpdateFile[] FindChanged(UpdatePackage package, string platform, ProgramFolder program) =>
        Array.FindAll(package.FindFiles(platform, program.HasApp), file => !IsInstalled(file, Path.Combine(program.Location, file.Name)));

    /// <summary>Writes the files of a version into an empty folder, and at last the signed list. A folder without the list is not complete.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="package">The version.</param>
    /// <param name="files">The files.</param>
    /// <param name="open">Opens the source of a file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when all files are there.</returns>
    /// <exception cref="InvalidDataException">A file is not the one of the list.</exception>
    internal static async Task WriteAsync(string folder, UpdatePackage package, UpdateFile[] files, Func<string, Stream> open, CancellationToken cancellationToken)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        PrivateFile.CreateFolder(folder);
        foreach (var file in files)
        {
            await using var source = open(file.Name);
            await CopyAsync(source, file, Path.Combine(folder, file.Name), cancellationToken).ConfigureAwait(false);
        }

        PrivateFile.Write(Path.Combine(folder, UpdatePackage.FileName), package.Content);
    }

    /// <summary>Reads the signed list from a folder that the user of the node can change, without trusting its size.</summary>
    /// <param name="trust">Knows who may publish a version.</param>
    /// <param name="open">Opens a file of that folder.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The version.</returns>
    /// <exception cref="InvalidDataException">The list is not the one of a newer version.</exception>
    internal static async Task<UpdatePackage> ReadAsync(UpdateTrust trust, Func<string, Stream> open, CancellationToken cancellationToken)
    {
        await using var source = open(UpdatePackage.FileName);
        var content = source.Length <= UpdatePackage.MaxSize ? new byte[source.Length] : throw new InvalidDataException("The list of files is too large.");
        await source.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
        var package = UpdatePackage.Read(content, trust);
        return ReleaseVersion.IsNewer(package.Version, ProgramVersion.Current)
            ? package
            : throw new InvalidDataException($"Version {package.Version} is not newer than the installed one.");
    }

    /// <summary>Copies the files of a version from such a folder, checks what it copies and installs that.</summary>
    /// <param name="program">The programs to replace.</param>
    /// <param name="package">The version.</param>
    /// <param name="open">Opens a file of the folder.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the version is in place.</returns>
    internal static async Task InstallAsync(ProgramFolder program, UpdatePackage package, Func<string, Stream> open, CancellationToken cancellationToken)
    {
        var files = FindChanged(package, RuntimeInformation.RuntimeIdentifier, program);
        await WriteAsync(program.NextPath, package, files, open, cancellationToken).ConfigureAwait(false);
        await program.SwitchAsync(package.Version).ConfigureAwait(false);
    }

    /// <summary>Checks whether a file is installed already.</summary>
    /// <param name="file">The file of the new version.</param>
    /// <param name="path">The installed one.</param>
    /// <returns>Whether both are the same.</returns>
    private static bool IsInstalled(UpdateFile file, string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != file.Size)
        {
            return false;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Secrets.AreEqual(Convert.ToHexStringLower(SHA256.HashData(stream)), file.Hash);
    }

    /// <summary>Copies a file. What is checked is what is written, so nobody can change it in between.</summary>
    /// <param name="source">The source.</param>
    /// <param name="file">What it has to be.</param>
    /// <param name="path">The target.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the copy is on the disk.</returns>
    /// <exception cref="InvalidDataException">The source is another file.</exception>
    private static async Task CopyAsync(Stream source, UpdateFile file, string path, CancellationToken cancellationToken)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = ProgramMode;
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var piece = ArrayPool<byte>.Shared.Rent(PieceSize);
        try
        {
            await using var target = new FileStream(path, options);
            for (var left = file.Size; left > 0;)
            {
                var size = await source.ReadAsync(piece.AsMemory(0, (int)Math.Min(left, piece.Length)), cancellationToken).ConfigureAwait(false);
                if (size == 0)
                {
                    throw new InvalidDataException($"The file {file.Name} of the new version is damaged.");
                }

                hash.AppendData(piece, 0, size);
                await target.WriteAsync(piece.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                left -= size;
            }

            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
            RandomAccess.FlushToDisk(target.SafeFileHandle);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(piece);
        }

        if (!Secrets.AreEqual(Convert.ToHexStringLower(hash.GetHashAndReset()), file.Hash))
        {
            throw new InvalidDataException($"The file {file.Name} of the new version is damaged.");
        }
    }
}
