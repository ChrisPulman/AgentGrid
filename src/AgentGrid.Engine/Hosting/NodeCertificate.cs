// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Hosting;

/// <summary>Provides the certificate that identifies this node.</summary>
internal static class NodeCertificate
{
    /// <summary>How long the certificate is valid. Masters pin it, so it outlives the installation.</summary>
    private const int ValidYears = 20;

    /// <summary>How often a refused key store is asked. Windows refuses it for a moment when several programs use it at once.</summary>
    private const int Attempts = 5;

    /// <summary>The pause after the first refusal, in milliseconds. It grows with each one.</summary>
    private const int PauseMilliseconds = 20;

    /// <summary>Loads the certificate and creates it on first use.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="forPinOnly">Whether the caller only needs the certificate fingerprint.</param>
    /// <returns>The certificate with its private key.</returns>
    internal static X509Certificate2 Load(NodeStore store, bool forPinOnly = false)
    {
        if (!File.Exists(store.CertificatePath))
        {
            _ = PrivateFile.TryCreate(store.CertificatePath, Create());
        }

        // Reading the service identity needs no Windows key container. Schannel still needs one for TLS.
        if (forPinOnly && OperatingSystem.IsWindows())
        {
            return X509CertificateLoader.LoadPkcs12FromFile(store.CertificatePath, null, X509KeyStorageFlags.EphemeralKeySet);
        }

        var place = X509KeyStorageFlags.DefaultKeySet;
        var attempt = 1;
        while (true)
        {
            try
            {
                return X509CertificateLoader.LoadPkcs12FromFile(store.CertificatePath, null, place);
            }
            catch (CryptographicException) when (OperatingSystem.IsWindows() && attempt < Attempts)
            {
                // Windows locks the user's own key store until the user has signed in. The key goes to the one of the computer then, where only this user can read it.
                place ^= X509KeyStorageFlags.MachineKeySet;
                Thread.Sleep(PauseMilliseconds * attempt);
                attempt++;
            }
        }
    }

    /// <summary>Creates a certificate.</summary>
    /// <returns>The certificate and its private key as PKCS#12.</returns>
    private static byte[] Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(NodeProbe.Subject, key, HashAlgorithmName.SHA256);
        var now = TimeProvider.System.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(ValidYears));
        return certificate.Export(X509ContentType.Pkcs12);
    }
}
