// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Browsing;

/// <summary>Stores only explicitly owned browser directories and reviewed preferences.</summary>
internal sealed class BrowserProfiles
{
    /// <summary>The maximum serialized payload length.</summary>
    private const int MaximumBytes = 65_536;

    /// <summary>The maximum import nesting depth.</summary>
    private const int MaximumDepth = 4;

    /// <summary>The smallest supported viewport dimension.</summary>
    private const int MinimumDimension = 240;

    /// <summary>The largest supported viewport dimension.</summary>
    private const int MaximumDimension = 2560;

    /// <summary>The maximum owner-visible name length.</summary>
    private const int MaximumName = 80;

    /// <summary>The maximum bookmark count.</summary>
    private const int MaximumBookmarks = 100;

    /// <summary>The maximum bookmark character count.</summary>
    private const int MaximumAddress = 2048;

    /// <summary>The ownership file name.</summary>
    private const string Marker = ".agentgrid-profile";

    /// <summary>The profile preferences file name.</summary>
    private const string Preferences = "profile.json";

    /// <summary>The browser lifetime lock file name.</summary>
    private const string BrowserLock = ".agentgrid-browser.lock";

    /// <summary>Exact snapshots of reviewed objects, held without extending their lifetime.</summary>
    private static readonly ConditionalWeakTable<BrowserImport, string> _reviews = new();

    /// <summary>The dedicated profile root.</summary>
    private readonly string _root;

    /// <summary>Initializes a new instance of the <see cref="BrowserProfiles"/> class.</summary>
    /// <param name="folder">The dedicated profile root.</param>
    internal BrowserProfiles(string folder)
    {
        _root = Path.GetFullPath(folder);
        VerifyPath(_root);
        PrivateFile.CreateFolder(_root);
        VerifyPath(_root);
    }

    /// <summary>Parses a bounded allowlisted payload without touching profile storage.</summary>
    /// <param name="json">The owner-supplied JSON.</param>
    /// <returns>The exact reviewable import.</returns>
    /// <exception cref="ArgumentException">The input contains unsupported fields or invalid preferences.</exception>
    internal static BrowserImport Review(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes)
        {
            throw new ArgumentException("Browser import exceeds 64 KiB.", nameof(json));
        }

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Browser import must be an object.", nameof(json));
        }

        string[] bookmarks = [];
        var width = 1280;
        var height = 800;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in document.RootElement.EnumerateObject())
        {
            if (!seen.Add(field.Name))
            {
                throw new ArgumentException("Duplicate browser import field.", nameof(json));
            }

            switch (field.Name)
            {
                case "bookmarks" when field.Value.ValueKind == JsonValueKind.Array:
                {
                    bookmarks = ReadBookmarks(field.Value);
                    break;
                }

                case "width" when field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out var value):
                {
                    width = value;
                    break;
                }

                case "height" when field.Value.ValueKind == JsonValueKind.Number && field.Value.TryGetInt32(out var heightValue):
                {
                    height = heightValue;
                    break;
                }

                default:
                    throw new ArgumentException("Unsupported browser import field or value.", nameof(json));
            }
        }

        Validate(new(Guid.NewGuid(), nameof(Import)) { Bookmarks = bookmarks, Width = width, Height = height });
        var preview = new BrowserImport(bookmarks, width, height);
        _reviews.Add(preview, Snapshot(preview));
        return preview;
    }

    /// <summary>Lists verified owned profiles.</summary>
    /// <returns>The stored profiles.</returns>
    /// <exception cref="InvalidDataException">A stored profile is missing or has a mismatched identity.</exception>
    internal BrowserProfile[] List()
    {
        VerifyPath(_root);
        var result = new List<BrowserProfile>();
        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var id))
            {
                continue;
            }

            var profile = new BrowserProfile(id, string.Empty);
            var path = DirectoryFor(profile);
            var bytes = ReadBounded(Path.Combine(path, Preferences));
            var stored = JsonSerializer.Deserialize(bytes, BrowserProfilesJsonContext.Default.BrowserProfile) ?? throw new InvalidDataException("Missing browser profile.");
            Validate(stored);
            if (stored.Id != id)
            {
                throw new InvalidDataException("Browser profile identity does not match its directory.");
            }

            result.Add(stored);
        }

        result.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));
        return result.ToArray();
    }

    /// <summary>Creates a new owned profile without copying any external browser state.</summary>
    /// <param name="name">The owner-visible name.</param>
    /// <returns>The new profile.</returns>
    internal BrowserProfile Create(string name)
    {
        var profile = new BrowserProfile(Guid.NewGuid(), name);
        Validate(profile);
        VerifyPath(_root);
        var path = Path.Combine(_root, profile.Id.ToString("N"));
        PrivateFile.CreateFolder(path);
        PrivateFile.Write(Path.Combine(path, Marker), Encoding.UTF8.GetBytes(profile.Id.ToString("N")));
        var defaults = Path.Combine(path, "Default");
        PrivateFile.CreateFolder(defaults);
        PrivateFile.Write(Path.Combine(defaults, "Preferences"), "{\"credentials_enable_service\":false,\"profile\":{\"password_manager_enabled\":false}}"u8);
        Save(profile);
        return profile;
    }

    /// <summary>Resolves an existing owned profile, rejecting symbolic links in its ancestry.</summary>
    /// <param name="profile">The profile identity.</param>
    /// <returns>The verified dedicated directory.</returns>
    /// <exception cref="ArgumentException">The profile identity is empty.</exception>
    /// <exception cref="InvalidDataException">The directory ownership marker is invalid.</exception>
    internal string DirectoryFor(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Id == Guid.Empty)
        {
            throw new ArgumentException("A browser profile identity is required.", nameof(profile));
        }

        var path = Path.Combine(_root, profile.Id.ToString("N"));
        VerifyPath(path);
        if (Encoding.UTF8.GetString(ReadBounded(Path.Combine(path, Marker))) != profile.Id.ToString("N"))
        {
            throw new InvalidDataException("This browser directory is not owned by AgentGrid.");
        }

        return path;
    }

    /// <summary>Saves validated owner preferences atomically.</summary>
    /// <param name="profile">The owned profile.</param>
    /// <exception cref="ArgumentException">The serialized preferences exceed the size limit.</exception>
    internal void Save(BrowserProfile profile)
    {
        Validate(profile);
        var path = Path.Combine(DirectoryFor(profile), Preferences);
        VerifyPath(path);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(profile, BrowserProfilesJsonContext.Default.BrowserProfile);
        if (bytes.Length > MaximumBytes)
        {
            throw new ArgumentException("Browser preferences exceed 64 KiB.", nameof(profile));
        }

        PrivateFile.Write(path, bytes);
    }

    /// <summary>Deletes only an inactive, verified owned directory without following links.</summary>
    /// <param name="profile">The owned profile.</param>
    internal void Delete(BrowserProfile profile)
    {
        var directory = DirectoryFor(profile);
        var lockPath = Path.Combine(directory, BrowserLock);
        VerifyPath(lockPath);
        using (var lease = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            _ = DirectoryFor(profile);
            var entries = new List<string>(Entries(directory));
            foreach (var entry in entries)
            {
                VerifyPath(entry);
            }

            var metadata = Path.Combine(directory, Preferences);
            entries.Sort(static (left, right) => right.Length.CompareTo(left.Length));
            foreach (var entry in entries)
            {
                if (entry == lockPath || entry == metadata || entry == Path.Combine(directory, Marker))
                {
                    continue;
                }

                VerifyPath(entry);
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry);
                }
                else
                {
                    File.Delete(entry);
                }
            }

            // Leave the profile discoverable for retry if Chromium still holds a data file.
            File.Delete(metadata);
            File.Delete(Path.Combine(directory, Marker));
        }

        File.Delete(lockPath);
        Directory.Delete(directory);
    }

    /// <summary>Applies exactly the reviewed payload after explicit owner consent.</summary>
    /// <param name="profile">The destination owned profile.</param>
    /// <param name="preview">The unchanged object returned by review.</param>
    /// <param name="consent">Whether its owner approved this exact payload.</param>
    /// <returns>The saved profile.</returns>
    /// <exception cref="InvalidOperationException">The exact reviewed payload has not been approved.</exception>
    internal BrowserProfile Import(BrowserProfile profile, BrowserImport preview, bool consent)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!consent || !_reviews.TryGetValue(preview, out var reviewed) || reviewed != Snapshot(preview))
        {
            throw new InvalidOperationException("The owner must approve the exact reviewed browser import.");
        }

        var updated = profile with { Bookmarks = [.. preview.Bookmarks], Width = preview.Width, Height = preview.Height };
        Save(updated);
        return updated;
    }

    /// <summary>Creates an unambiguous snapshot of the review fields.</summary>
    /// <param name="preview">The review fields.</param>
    /// <returns>The serialized snapshot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Snapshot(BrowserImport preview) => JsonSerializer.Serialize(preview, BrowserProfilesJsonContext.Default.BrowserImport);

    /// <summary>Reads string-only bookmark entries.</summary>
    /// <param name="array">The JSON array.</param>
    /// <returns>The bookmark strings.</returns>
    /// <exception cref="ArgumentException">An entry is not a string.</exception>
    private static string[] ReadBookmarks(JsonElement array)
    {
        var addresses = new List<string>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new ArgumentException("Bookmarks must be strings.", nameof(array));
            }

            addresses.Add(item.GetString()!);
        }

        return addresses.ToArray();
    }

    /// <summary>Enumerates descendants only after checking each directory for links.</summary>
    /// <param name="directory">The verified directory.</param>
    /// <returns>The verified descendants.</returns>
    private static IEnumerable<string> Entries(string directory)
    {
        VerifyPath(directory);
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            VerifyPath(entry);
            yield return entry;
            if (Directory.Exists(entry))
            {
                foreach (var child in Entries(entry))
                {
                    yield return child;
                }
            }
        }
    }

    /// <summary>Checks bounds and excludes credential-bearing or active URL components.</summary>
    /// <param name="profile">The preferences.</param>
    /// <exception cref="ArgumentException">The profile contains invalid preferences.</exception>
    private static void Validate(BrowserProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Id == Guid.Empty || InvalidName(profile.Name) || InvalidDimensions(profile.Width, profile.Height))
        {
            throw new ArgumentException("Invalid browser profile preferences.", nameof(profile));
        }

        if (profile.Bookmarks is null || profile.Bookmarks.Length > MaximumBookmarks)
        {
            throw new ArgumentException("Invalid browser profile preferences.", nameof(profile));
        }

        foreach (var bookmark in profile.Bookmarks)
        {
            if (InvalidAddress(bookmark))
            {
                throw new ArgumentException("Bookmarks require clean HTTPS or loopback HTTP addresses.", nameof(profile));
            }
        }
    }

    /// <summary>Checks the display name without allocating an iterator.</summary>
    /// <param name="name">The display name.</param>
    /// <returns>Whether the name is invalid.</returns>
    private static bool InvalidName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaximumName)
        {
            return true;
        }

        foreach (var character in name)
        {
            if (char.IsControl(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks the engine's CSS viewport bounds.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>Whether either dimension is invalid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool InvalidDimensions(int width, int height) =>
        width is < MinimumDimension or > MaximumDimension || height is < MinimumDimension or > MaximumDimension;

    /// <summary>Checks a clean bookmark address.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether the address is invalid.</returns>
    private static bool InvalidAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Length > MaximumAddress || UnsafeCharacters(address))
        {
            return true;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0)
        {
            return true;
        }

        return uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback);
    }

    /// <summary>Checks characters that can obscure or carry private URL state.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether a prohibited character exists.</returns>
    private static bool UnsafeCharacters(string address)
    {
        foreach (var character in address)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character) || character is '\\' or '?' or '#')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads a bounded regular file without following symbolic links.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The content.</returns>
    /// <exception cref="InvalidDataException">The file exceeds the size limit.</exception>
    private static byte[] ReadBounded(string path)
    {
        VerifyPath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException("Browser profile file exceeds 64 KiB.");
        }

        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Rejects links in every existing component of a path.</summary>
    /// <param name="path">The absolute path.</param>
    /// <exception cref="InvalidDataException">The path contains a symbolic link or reparse point.</exception>
    private static void VerifyPath(string path)
    {
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Linked browser profile paths are not supported.");
            }
        }
    }
}
