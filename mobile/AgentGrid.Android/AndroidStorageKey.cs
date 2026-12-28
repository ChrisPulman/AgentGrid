// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace AgentGrid.Android;

/// <summary>Wraps a random persistent storage key using Android Keystore AES-GCM.</summary>
internal static class AndroidStorageKey
{
    /// <summary>Identifies the wrapping key.</summary>
    private const string Alias = "agentgrid-storage-wrap-v1";

    /// <summary>Size of the GCM authentication tag in bits.</summary>
    private const int TagBits = 128;

    /// <summary>Size of the authentication tag in bytes.</summary>
    private const int TagBytes = 16;

    /// <summary>Size of the GCM nonce in bytes.</summary>
    private const int NonceBytes = 12;

    /// <summary>Size of the protected key in bytes.</summary>
    private const int KeyBytes = 32;

    /// <summary>Size of the Android wrapping key in bits.</summary>
    private const int WrappingKeyBits = 256;

    /// <summary>Loads or creates the protected phone key.</summary>
    /// <param name="folder">The no-backup storage directory.</param>
    /// <returns>The unwrapped phone key.</returns>
    /// <exception cref="CryptographicException">The existing key cannot be safely unwrapped.</exception>
    internal static byte[] Load(string folder)
    {
        _ = Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "storage-key.v1");
        using var keyStore = KeyStore.GetInstance("AndroidKeyStore")!;
        keyStore.Load(null);
        EnsureWrappingKey(keyStore);
        using var key = keyStore.GetKey(Alias, null) ?? throw new CryptographicException("Storage key unavailable.");
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        if (File.Exists(path))
        {
            var envelope = File.ReadAllBytes(path);
            if (envelope.Length != NonceBytes + KeyBytes + TagBytes)
            {
                throw new CryptographicException("Invalid storage key envelope.");
            }

            using var parameters = new GCMParameterSpec(TagBits, envelope[..NonceBytes]);
            cipher.Init(Javax.Crypto.CipherMode.DecryptMode, key, parameters);
            var plaintext = cipher.DoFinal(envelope[NonceBytes..])!;
            return plaintext.Length == KeyBytes ? plaintext : throw new CryptographicException("Invalid storage key.");
        }

        var randomKey = RandomNumberGenerator.GetBytes(KeyBytes);
        cipher.Init(Javax.Crypto.CipherMode.EncryptMode, key);
        var encrypted = cipher.DoFinal(randomKey)!;
        var temporary = $"{path}.tmp";
        File.WriteAllBytes(temporary, [.. cipher.GetIV()!, .. encrypted]);
        File.Move(temporary, path, true);
        return randomKey;
    }

    /// <summary>Creates a non-exportable wrapping key when absent.</summary>
    /// <param name="keyStore">The Android key store.</param>
    private static void EnsureWrappingKey(KeyStore keyStore)
    {
        if (keyStore.ContainsAlias(Alias))
        {
            return;
        }

        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        using var builder = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        using var specification = builder.SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!.SetKeySize(WrappingKeyBits)!.Build();
        generator.Init(specification);
        using var generated = generator.GenerateKey();
    }
}
