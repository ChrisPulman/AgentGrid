// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Writes the signed list of files with which masters update their nodes: dotnet run build/list-update.cs <version> <folder>...
// Each folder holds the finished programs of one platform and has its name, such as artifacts/win-x64. All of them get the same list.
// The signature comes from the same place as the ones of build/sign.cs, with the same variables. For a test with another provider,
// UPDATE_ROOT is the file with the authority that vouches for its certificate.
#:package SafeSign.Providers
#:project ../src/AgentGrid.Core/AgentGrid.Core.csproj
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using SafeSign.Providers;

const string Certum = "certum";

const string NodeName = "agentgrid-node";

const int CodeSeconds = 30;

if (args is not [{ Length: > 0 } version, .. { Length: > 0 } folders])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/list-update.cs <version> <folder>...");
    return 1;
}

var files = new List<UpdateFile>();

foreach (var folder in folders)
{
    // Files for debuggers stay out, as in build/package.cs.
    foreach (var path in Array.FindAll(Directory.GetFiles(folder), static path => Path.GetExtension(path) is not (".pdb" or ".dbg" or ".update")))
    {
        var name = Path.GetFileName(path);
        files.Add(new(new DirectoryInfo(folder).Name, name, new FileInfo(path).Length, await HashAsync(path), Path.GetFileNameWithoutExtension(name) == NodeName));
    }
}

var list = new UpdateList(UpdatePackage.Product, version, ProtocolLimits.Version, [.. files]);

var content = JsonSerializer.SerializeToUtf8Bytes(list, UpdateJsonContext.Default.UpdateList);

var provider = Read("SAFESIGN_PROVIDER") is { Length: > 0 } chosen ? chosen : Certum;

var options = new Dictionary<string, string>();

if (provider == Certum)
{
    // build/sign.cs explains why the user is an option and why the next code is needed.
    options["email"] = Read("CERTUM_USER_ID");
    foreach (var secret in Array.FindAll([options["email"], Read("CERTUM_OTP_URI"), Read("CERTUM_CERT_FINGERPRINT")], static secret => secret.Length > 0))
    {
        await Console.Out.WriteLineAsync($"::add-mask::{secret}");
    }

    await Task.Delay(TimeSpan.FromSeconds(CodeSeconds - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % CodeSeconds)));
}

var signer = ProviderCatalog.Find(provider)?.Create?.Invoke(new(options, Read), new()) ?? throw new InvalidOperationException($"SafeSign has no provider {provider}.");

var (certificate, chain) = await signer.GetCertificateAsync(CancellationToken.None);

var signature = await signer.SignDigestAsync(new(SHA256.HashData(content), HashAlgorithmName.SHA256), CancellationToken.None);

// The programs know the root themselves, but they never load a certificate that is missing in between.
var certificates = Array.FindAll([certificate, .. chain], static item => !item.SubjectName.RawData.AsSpan().SequenceEqual(item.IssuerName.RawData));

var signed = JsonSerializer.SerializeToUtf8Bytes(new(content, signature, Array.ConvertAll(certificates, static item => item.RawData)), UpdateJsonContext.Default.SignedList);

// Read it as the programs do.
var trust = provider == Certum
    ? UpdateTrust.BuiltIn
    : new(X509CertificateLoader.LoadCertificateFromFile(Read("UPDATE_ROOT")), certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false));

var package = UpdatePackage.Read(signed, trust);

foreach (var folder in folders)
{
    foreach (var file in package.FindFiles(new DirectoryInfo(folder).Name, hasApp: true))
    {
        if (!Secrets.AreEqual(await HashAsync(Path.Combine(folder, file.Name)), file.Hash))
        {
            throw new InvalidDataException($"{file.Name} for {file.Platform} has changed.");
        }

        await Console.Out.WriteLineAsync($"{file.Hash}  {file.Platform}/{file.Name}{(file.IsNode ? ", node" : string.Empty)}");
    }

    await File.WriteAllBytesAsync(Path.Combine(folder, UpdatePackage.FileName), package.Content);
}

await Console.Out.WriteLineAsync($"Version {package.Version}, {package.List.Files.Length} files, signed by {certificate.Subject}, {certificates.Length} certificates");

return 0;

static string Read(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? string.Empty;

static async Task<string> HashAsync(string path)
{
    await using var stream = File.OpenRead(path);
    return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
}
