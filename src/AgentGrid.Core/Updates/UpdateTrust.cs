// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentGrid.Core.Updates;

/// <summary>Knows who may publish AgentGrid.</summary>
/// <param name="root">The authority that vouches for the publisher.</param>
/// <param name="publisher">The publisher's name in its certificate.</param>
internal sealed class UpdateTrust(X509Certificate2 root, string publisher)
{
    /// <summary>The purpose a certificate needs to sign programs.</summary>
    private const string CodeSigning = "1.3.6.1.5.5.7.3.3";

    /// <summary>How long the authority may take to say whether a certificate was called back.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(5);

    /// <summary>Gets the trust that is built into this program. The build decides it, and no setting can change it.</summary>
    public static UpdateTrust BuiltIn { get; } = Load();

    /// <summary>Checks who signed something.</summary>
    /// <param name="signed">What was signed, and its signature.</param>
    /// <returns>Whether the publisher signed it.</returns>
    internal bool IsSatisfiedBy(SignedList signed)
    {
        if (signed.Certificates.Length == 0)
        {
            return false;
        }

        using var signer = X509CertificateLoader.LoadCertificate(signed.Certificates[0]);
        using var key = signer.GetRSAPublicKey();
        return key?.VerifyData(signed.Content, signed.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) == true
            && signer.GetNameInfo(X509NameType.SimpleName, forIssuer: false) == publisher
            && IsIssued(signer, signed.Certificates, X509RevocationMode.Offline)
            && IsIssued(signer, signed.Certificates, X509RevocationMode.Online);
    }

    /// <summary>Loads the built-in trust.</summary>
    /// <returns>The trust.</returns>
    private static UpdateTrust Load()
    {
        var assembly = typeof(UpdateTrust).Assembly;
        using var source = assembly.GetManifestResourceStream("update-root.cer")!;
        var content = new byte[source.Length];
        source.ReadExactly(content);
        var name = string.Empty;
        foreach (var item in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            name = item.Key == "UpdatePublisher" ? item.Value! : name;
        }

        return new(X509CertificateLoader.LoadCertificate(content), name);
    }

    /// <summary>Checks that a certificate comes from the authority.</summary>
    /// <param name="signer">The certificate.</param>
    /// <param name="certificates">The certificates in between.</param>
    /// <param name="mode">Whether to ask the authority if it has called the certificate back. A stranger's certificate must not choose whom to ask.</param>
    /// <returns>Whether it does.</returns>
    private bool IsIssued(X509Certificate2 signer, byte[][] certificates, X509RevocationMode mode)
    {
        using var chain = new X509Chain();
        var policy = chain.ChainPolicy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        _ = policy.CustomTrustStore.Add(root);
        _ = policy.ApplicationPolicy.Add(new(CodeSigning));

        // A certificate that was called back is refused, but a host without a way to the internet cannot find out. A host may also have
        // been off for a year. The list was signed while the certificate was valid, because the authority keeps the key and ends its use then.
        policy.RevocationMode = mode;
        policy.UrlRetrievalTimeout = _patience;
        policy.DisableCertificateDownloads = true;
        policy.VerificationFlags = X509VerificationFlags.IgnoreNotTimeValid
            | X509VerificationFlags.IgnoreEndRevocationUnknown
            | X509VerificationFlags.IgnoreCertificateAuthorityRevocationUnknown;
        foreach (var certificate in certificates.AsSpan(1))
        {
            _ = policy.ExtraStore.Add(X509CertificateLoader.LoadCertificate(certificate));
        }

        try
        {
            return chain.Build(signer);
        }
        finally
        {
            foreach (var certificate in policy.ExtraStore)
            {
                certificate.Dispose();
            }

            foreach (var element in chain.ChainElements)
            {
                element.Certificate.Dispose();
            }
        }
    }
}
