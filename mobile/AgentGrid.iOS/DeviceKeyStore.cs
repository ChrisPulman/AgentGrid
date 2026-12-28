// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using Foundation;
using Security;

namespace AgentGrid.iOS;

/// <summary>Stores the local encryption key in this app's private, device-only Keychain.</summary>
internal static class DeviceKeyStore
{
    /// <summary>The required encryption key length.</summary>
    private const int KeyLength = 32;

    /// <summary>Loads the persistent device key or creates its first value.</summary>
    /// <returns>The private local key.</returns>
    /// <exception cref="CryptographicException">The stored key is invalid or the Keychain cannot be accessed securely.</exception>
    internal static byte[] LoadOrCreate()
    {
        using var query = new SecRecord(SecKind.GenericPassword)
        { Service = "com.chrispulman.agentgrid.local-encryption", Account = "device-key-v1", Synchronizable = false };
        using var existing = SecKeyChain.QueryAsData(query, false, out var status);
        if (status == SecStatusCode.Success && existing is not null)
        {
            var key = existing.ToArray();
            return key.Length == KeyLength ? key : throw new CryptographicException("The local device key is invalid.");
        }

        if (status != SecStatusCode.ItemNotFound)
        {
            throw new CryptographicException("The local device key is unavailable. Unlock the device and restart AgentGrid.");
        }

        var created = RandomNumberGenerator.GetBytes(KeyLength);
        using var data = NSData.FromArray(created);
        query.ValueData = data;
        query.Accessible = SecAccessible.WhenUnlockedThisDeviceOnly;
        if (SecKeyChain.Add(query) == SecStatusCode.Success)
        {
            return created;
        }

        CryptographicOperations.ZeroMemory(created);
        throw new CryptographicException("The local device key could not be saved securely.");
    }
}
