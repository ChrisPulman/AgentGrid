// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Makes an authority and a publisher for tests: dotnet run build/test-certificate.cs <folder> <name of the publisher>
// The folder gets root.cer and publisher.pfx. No released program trusts them, whatever name the publisher has.
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

const int FolderPart = 0;

const int NamePart = 1;

const int Parts = 2;

const int KeySize = 3072;

const int SerialBytes = 16;

const string CodeSigning = "1.3.6.1.5.5.7.3.3";

if (args.Length != Parts)
{
    await Console.Error.WriteLineAsync("Write dotnet run build/test-certificate.cs <folder> <name of the publisher>.");
    return 1;
}

var folder = Directory.CreateDirectory(args[FolderPart]).FullName;

var from = DateTimeOffset.UtcNow.AddDays(-1);

var until = from.AddDays(Parts);

// A certificate in between shows that the whole way to the root reaches the programs.
using var rootKey = RSA.Create(KeySize);

using var middleKey = RSA.Create(KeySize);

using var key = RSA.Create(KeySize);

using var root = CreateAuthority("AgentGrid test root", rootKey).CreateSelfSigned(from, until);

using var middle = Issue(CreateAuthority("AgentGrid test authority", middleKey), root, middleKey);

var request = CreateRequest(args[NamePart], key);

request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, 0, critical: true));

request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));

request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new(CodeSigning)], critical: false));

using var publisher = Issue(request, middle, key);

using var rootOnly = X509CertificateLoader.LoadCertificate(root.RawData);

using var middleOnly = X509CertificateLoader.LoadCertificate(middle.RawData);

await File.WriteAllBytesAsync(Path.Combine(folder, "root.cer"), root.RawData);

X509Certificate2Collection bundle = [publisher, middleOnly, rootOnly];

await File.WriteAllBytesAsync(Path.Combine(folder, "publisher.pfx"), bundle.Export(X509ContentType.Pkcs12)!);

return 0;

static CertificateRequest CreateRequest(string name, RSA key)
{
    var subject = new X500DistinguishedNameBuilder();
    subject.AddCommonName(name);
    return new(subject.Build(), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
}

static CertificateRequest CreateAuthority(string name, RSA key)
{
    var request = CreateRequest(name, key);
    request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
    request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
    request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
    return request;
}

static X509Certificate2 Issue(CertificateRequest request, X509Certificate2 issuer, RSA key)
{
    using var certificate = request.Create(issuer, issuer.NotBefore, issuer.NotAfter, RandomNumberGenerator.GetBytes(SerialBytes));
    return certificate.CopyWithPrivateKey(key);
}
