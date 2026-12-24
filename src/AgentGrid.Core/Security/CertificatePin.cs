// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentGrid.Core.Security;

/// <summary>Trusts exactly one certificate, identified by its fingerprint.</summary>
internal static class CertificatePin
{
    /// <summary>Computes a certificate's fingerprint.</summary>
    /// <param name="certificate">The certificate.</param>
    /// <returns>The fingerprint as URL-safe text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string GetFingerprint(X509Certificate certificate) =>
        Base64Url.EncodeToString(SHA256.HashData(certificate.GetRawCertData()));

    /// <summary>Checks a certificate against a fingerprint.</summary>
    /// <param name="certificate">The certificate the peer presented.</param>
    /// <param name="fingerprint">The fingerprint to expect.</param>
    /// <returns>Whether the peer is the expected node.</returns>
    internal static bool Matches(X509Certificate? certificate, string fingerprint) =>
        certificate is not null && Secrets.AreEqual(GetFingerprint(certificate), fingerprint);
}
