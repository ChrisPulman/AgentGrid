// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace AgentGrid.App.Desktop;

/// <summary>Extracts and verifies the computer server shipped with this application.</summary>
internal static class ComputerUseBundle
{
    /// <summary>The embedded resource namespace.</summary>
    private const string ResourcePrefix = "AgentGrid.ComputerRun.";

    /// <summary>The license resource and output name.</summary>
    private const string LicenseName = "LICENSE";

    /// <summary>The maximum manifest nesting depth.</summary>
    private const int ManifestMaxDepth = 8;

    /// <summary>The pinned revision length.</summary>
    private const int RevisionLength = 40;

    /// <summary>The hexadecimal digest length.</summary>
    private const int DigestLength = 64;

    /// <summary>The sequential stream buffer size.</summary>
    private const int CopyBufferSize = 81_920;

    /// <summary>Serializes extraction and validation.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Private directories owned by this process.</summary>
    private static readonly List<string> Directories = [];

    /// <summary>The extracted executable path.</summary>
    private static string? _path;

    /// <summary>Registers process cleanup.</summary>
    static ComputerUseBundle() => AppDomain.CurrentDomain.ProcessExit += static (_, _) => Cleanup();

    /// <summary>Gets whether all bundle resources are embedded.</summary>
    internal static bool IsInstalled => HasResource("executable") && HasResource("manifest.json") && HasResource(LicenseName);

    /// <summary>Gets the verified executable path.</summary>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The verified executable path.</returns>
    internal static async Task<string> GetPathAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await using var manifest = OpenResource("manifest.json");
            var hash = ReadManifest(manifest, RuntimeInformation.RuntimeIdentifier);
            if (_path is null)
            {
                await using var executable = OpenResource("executable");
                await using var license = OpenResource(LicenseName);
                _path = await ExtractAsync(executable, license, hash, token).ConfigureAwait(false);
            }

            await VerifyAsync(_path, hash, token).ConfigureAwait(false);
            return _path;
        }
        finally
        {
            _ = Gate.Release();
        }
    }

    /// <summary>Validates the embedded manifest.</summary>
    /// <param name="stream">The manifest stream.</param>
    /// <param name="runtimeIdentifier">The required runtime.</param>
    /// <returns>The expected digest.</returns>
    /// <exception cref="InvalidDataException">The packaged server or its private directory failed validation.</exception>
    internal static string ReadManifest(Stream stream, string runtimeIdentifier)
    {
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = ManifestMaxDepth });
        var root = document.RootElement;
        var expectedName = runtimeIdentifier.StartsWith("win-", StringComparison.Ordinal)
            ? "CodexComputerRunMCPServer.exe"
            : "CodexComputerRunMCPServer";
        if (root.ValueKind != JsonValueKind.Object || !ValidSchema(root))
        {
            throw new InvalidDataException("The bundled computer server manifest has an unsupported schema.");
        }

        if (ReadString(root, nameof(runtimeIdentifier)) != runtimeIdentifier
            || ReadString(root, "fileName") != expectedName
            || ReadString(root, "sourceRepository") != "https://github.com/ChrisPulman/CodexComputerRunMCPServer.git"
            || !IsHex(ReadString(root, "sourceRevision"), RevisionLength)
            || !IsHex(ReadString(root, "sha256"), DigestLength))
        {
            throw new InvalidDataException("The bundled computer server manifest is invalid for this runtime.");
        }

        return ReadString(root, "sha256");
    }

    /// <summary>Creates a private verified executable copy.</summary>
    /// <param name="executable">The executable bytes.</param>
    /// <param name="license">The license bytes.</param>
    /// <param name="hash">The expected digest.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The verified executable path.</returns>
    /// <exception cref="IOException">The packaged server or its private directory failed validation.</exception>
    internal static async Task<string> ExtractAsync(Stream executable, Stream license, string hash, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var directory = Directory.CreateTempSubdirectory("AgentGrid-ComputerRun-");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var identity = WindowsIdentity.GetCurrent();
                var owner = identity.User ?? throw new IOException("The current user has no security identifier.");
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                security.SetOwner(owner);
                security.AddAccessRule(new(owner, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                directory.SetAccessControl(security);
            }
            else
            {
                File.SetUnixFileMode(directory.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            RejectLinks(directory.FullName);
            var path = Path.Combine(directory.FullName, OperatingSystem.IsWindows() ? "CodexComputerRunMCPServer.exe" : "CodexComputerRunMCPServer");
            await WriteAsync(path, executable, token).ConfigureAwait(false);
            await VerifyAsync(path, hash, token).ConfigureAwait(false);
            await WriteAsync(Path.Combine(directory.FullName, LicenseName), license, token).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            lock (Directories)
            {
                Directories.Add(directory.FullName);
            }

            return path;
        }
        catch
        {
            DeleteDirectory(directory.FullName);
            throw;
        }
    }

    /// <summary>Rejects substituted or corrupted executables.</summary>
    /// <param name="path">The executable path.</param>
    /// <param name="hash">The expected digest.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The verification task.</returns>
    /// <exception cref="InvalidDataException">The packaged server or its private directory failed validation.</exception>
    internal static async Task VerifyAsync(string path, string hash, CancellationToken token)
    {
        if (!IsHex(hash, DigestLength))
        {
            throw new InvalidDataException("The bundled computer server digest is invalid.");
        }

        RejectLinks(path);
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var actual = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(hash)))
        {
            throw new InvalidDataException("The bundled computer server failed SHA256 verification.");
        }
    }

    /// <summary>Checks resource presence.</summary>
    /// <param name="name">The resource suffix.</param>
    /// <returns>Whether the resource exists.</returns>
    private static bool HasResource(string name)
    {
        using var stream = typeof(ComputerUseBundle).Assembly.GetManifestResourceStream(ResourcePrefix + name);
        return stream is not null;
    }

    /// <summary>Opens a required resource.</summary>
    /// <param name="name">The resource suffix.</param>
    /// <returns>The resource stream.</returns>
    /// <exception cref="FileNotFoundException">The packaged server or its private directory failed validation.</exception>
    private static Stream OpenResource(string name) => typeof(ComputerUseBundle).Assembly.GetManifestResourceStream(ResourcePrefix + name)
        ?? throw new FileNotFoundException("This application does not contain the bundled computer server.");

    /// <summary>Reads a manifest text field.</summary>
    /// <param name="root">The manifest object.</param>
    /// <param name="name">The field name.</param>
    /// <returns>The field text or empty text.</returns>
    private static string ReadString(JsonElement root, string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
        ? value.GetString() ?? string.Empty
        : string.Empty;

    /// <summary>Checks the manifest schema version.</summary>
    /// <param name="root">The manifest object.</param>
    /// <returns>Whether the version is supported.</returns>
    private static bool ValidSchema(JsonElement root) => root.TryGetProperty("schemaVersion", out var schema)
        && schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var version) && version == 1;

    /// <summary>Checks lowercase hexadecimal text.</summary>
    /// <param name="value">The candidate text.</param>
    /// <param name="length">The expected length.</param>
    /// <returns>Whether the candidate is valid.</returns>
    private static bool IsHex(string value, int length)
    {
        if (value.Length != length)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Writes a new file without replacing an existing entry.</summary>
    /// <param name="path">The destination.</param>
    /// <param name="source">The bundled bytes.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The write task.</returns>
    private static async Task WriteAsync(string path, Stream source, CancellationToken token)
    {
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous);
        await source.CopyToAsync(destination, token).ConfigureAwait(false);
    }

    /// <summary>Rejects linked owned files and directories.</summary>
    /// <param name="path">The owned path.</param>
    /// <exception cref="IOException">The packaged server or its private directory failed validation.</exception>
    private static void RejectLinks(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The bundled computer server path contains a symbolic link or reparse point.");
        }

        // Check the owned directory too, while allowing OS-managed temp ancestors such as macOS /var.
        if ((attributes & FileAttributes.Directory) == 0
            && (File.GetAttributes(Path.GetDirectoryName(path)!) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The bundled computer server directory contains a symbolic link or reparse point.");
        }
    }

    /// <summary>Cleans up directories owned by this process.</summary>
    private static void Cleanup()
    {
        lock (Directories)
        {
            foreach (var directory in Directories)
            {
                DeleteDirectory(directory);
            }
        }
    }

    /// <summary>Removes an owned extraction directory when possible.</summary>
    /// <param name="path">The owned directory.</param>
    private static void DeleteDirectory(string path)
    {
        try
        {
            RejectLinks(path);
            Directory.Delete(path, true);
        }
        catch (IOException)
        {
            // A running child may still hold the executable when the process exits.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup is best effort during process shutdown.
        }
    }
}
