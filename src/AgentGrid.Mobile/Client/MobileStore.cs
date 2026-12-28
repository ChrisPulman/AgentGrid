// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace AgentGrid.Mobile.Client;

/// <summary>Stores one authenticated encrypted snapshot in an application-private folder.</summary>
internal sealed class MobileStore : IDisposable
{
    /// <summary>The nonce size.</summary>
    private const int NonceSize = 12;

    /// <summary>The authentication tag size.</summary>
    private const int TagSize = 16;

    /// <summary>The encrypted envelope overhead.</summary>
    private const int HeaderSize = NonceSize + TagSize;

    /// <summary>The private state path.</summary>
    private readonly string _path;

    /// <summary>The platform-keystore protected encryption key.</summary>
    private readonly byte[] _key;

    /// <summary>Initializes a new instance of the <see cref="MobileStore"/> class.</summary>
    /// <param name="folder">The application-private folder.</param>
    /// <param name="key">The 256-bit platform-protected key.</param>
    /// <exception cref="ArgumentException">The key is not 256 bits.</exception>
    internal MobileStore(string folder, byte[] key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 32)
        {
            throw new ArgumentException("A 256-bit secure-storage key is required.", nameof(key));
        }

        _ = Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "session.bin");
        _key = (byte[])key.Clone();
    }

    /// <summary>Releases sensitive key material.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => CryptographicOperations.ZeroMemory(_key);

    /// <summary>Loads an authenticated snapshot without a plaintext fallback.</summary>
    /// <returns>The saved snapshot, or an empty initial state.</returns>
    /// <exception cref="InvalidDataException">The encrypted snapshot is incomplete.</exception>
    internal MobileState Load()
    {
        if (!File.Exists(_path))
        {
            return new();
        }

        var bytes = File.ReadAllBytes(_path);
        if (bytes.Length < HeaderSize)
        {
            throw new InvalidDataException("The saved mobile session is incomplete.");
        }

        var plain = new byte[bytes.Length - HeaderSize];
        try
        {
            using var cipher = new AesGcm(_key, TagSize);
            cipher.Decrypt(bytes.AsSpan(0, NonceSize), bytes.AsSpan(HeaderSize), bytes.AsSpan(NonceSize, TagSize), plain);
            return JsonSerializer.Deserialize(plain, MobileStateJson.Default.MobileState)
                ?? throw new InvalidDataException("The saved mobile session is empty.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Atomically replaces the snapshot after flushing encrypted bytes.</summary>
    /// <param name="state">The complete new state.</param>
    internal void Save(MobileState state)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(state, MobileStateJson.Default.MobileState);
        var bytes = new byte[plain.Length + HeaderSize];
        var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            RandomNumberGenerator.Fill(bytes.AsSpan(0, NonceSize));
            using var cipher = new AesGcm(_key, TagSize);
            cipher.Encrypt(bytes.AsSpan(0, NonceSize), plain, bytes.AsSpan(HeaderSize), bytes.AsSpan(NonceSize, TagSize));
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }

            File.Move(temporary, _path, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            File.Delete(temporary);
        }
    }

    /// <summary>Deletes credentials, cache, and pending submissions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Clear() => File.Delete(_path);
}
