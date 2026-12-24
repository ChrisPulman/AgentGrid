// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Tests.Fakes;

/// <summary>Publishes pretend versions with certificates of its own, just as the real publisher does.</summary>
internal sealed class TestPublisher : IDisposable
{
    /// <summary>The name in the certificate.</summary>
    internal const string Name = "Test Publisher";

    /// <summary>A version that is newer than every build.</summary>
    internal const string Newer = "99.1.0";

    /// <summary>The purpose of a certificate for programs.</summary>
    internal const string CodeSigning = "1.3.6.1.5.5.7.3.3";

    /// <summary>The size of a key.</summary>
    private const int KeySize = 2048;

    /// <summary>The days a certificate is valid.</summary>
    private const int Days = 30;

    /// <summary>The authority that everybody trusts.</summary>
    private readonly X509Certificate2 _root;

    /// <summary>The authority that signs for it.</summary>
    private readonly X509Certificate2 _middle;

    /// <summary>The certificate of the publisher.</summary>
    private readonly X509Certificate2 _signer;

    /// <summary>Initializes a new instance of the <see cref="TestPublisher"/> class.</summary>
    /// <param name="name">The name in the certificate.</param>
    /// <param name="purpose">What the certificate is for.</param>
    public TestPublisher(string name = Name, string purpose = CodeSigning)
    {
        _root = Issue("Test Root", null, null);
        _middle = Issue("Test Authority", _root, null);
        _signer = Issue(name, _middle, purpose);
        Trust = new(_root, Name);
    }

    /// <summary>Gets what trusts this publisher.</summary>
    public UpdateTrust Trust { get; }

    /// <summary>Gets this publisher's certificates, the one that signs first.</summary>
    public byte[][] Certificates => [_signer.RawData, _middle.RawData];

    /// <inheritdoc/>
    public void Dispose()
    {
        _signer.Dispose();
        _middle.Dispose();
        _root.Dispose();
    }

    /// <summary>Describes a file of this platform.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Its content.</param>
    /// <returns>The entry of the list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UpdateFile Describe(string name, string content) => Describe(RuntimeInformation.RuntimeIdentifier, name, Encoding.UTF8.GetBytes(content));

    /// <summary>Describes a file of any platform.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="name">Its name.</param>
    /// <param name="content">Its content.</param>
    /// <returns>The entry of the list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static UpdateFile Describe(string platform, string name, ReadOnlySpan<byte> content) =>
        new(platform, name, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)), name == ProgramFolder.NodeName);

    /// <summary>Signs any content.</summary>
    /// <param name="content">The content.</param>
    /// <returns>What is stored and sent.</returns>
    internal byte[] Sign(byte[] content)
    {
        using var key = _signer.GetRSAPrivateKey()!;
        var signature = key.SignData(content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return JsonSerializer.SerializeToUtf8Bytes(new(content, signature, Certificates), UpdateJsonContext.Default.SignedList);
    }

    /// <summary>Signs a list of files.</summary>
    /// <param name="version">The version.</param>
    /// <param name="files">The files.</param>
    /// <returns>The signed list as a file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal byte[] Sign(string version, params UpdateFile[] files) =>
        Sign(JsonSerializer.SerializeToUtf8Bytes(new(UpdatePackage.Product, version, ProtocolLimits.Version, files), UpdateJsonContext.Default.UpdateList));

    /// <summary>Signs a list of files and reads it.</summary>
    /// <param name="version">Its version.</param>
    /// <param name="files">What it lists.</param>
    /// <returns>The version.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal UpdatePackage Pack(string version, params UpdateFile[] files) => UpdatePackage.Read(Sign(version, files), Trust);

    /// <summary>Issues a certificate.</summary>
    /// <param name="name">The name.</param>
    /// <param name="issuer">Who issues it, or <see langword="null"/> for a root.</param>
    /// <param name="purpose">What it is for, or <see langword="null"/> for an authority.</param>
    /// <returns>The certificate with its key.</returns>
    private static X509Certificate2 Issue(string name, X509Certificate2? issuer, string? purpose)
    {
        using var key = RSA.Create(KeySize);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(purpose is null, hasPathLengthConstraint: false, 0, critical: true));
        if (purpose is not null)
        {
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new(purpose)], critical: false));
        }

        var start = TimeProvider.System.GetUtcNow().AddDays(-1);
        if (issuer is null)
        {
            return request.CreateSelfSigned(start, start.AddDays(Days));
        }

        using var plain = request.Create(issuer, issuer.NotBefore, issuer.NotAfter, Guid.NewGuid().ToByteArray());
        return plain.CopyWithPrivateKey(key);
    }
}
