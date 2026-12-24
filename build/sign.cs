// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Signs programs, libraries and installers with SafeSign: dotnet run build/sign.cs <file or folder>...
// Certum's cloud needs CERTUM_USER_ID and CERTUM_OTP_URI. CERTUM_CERT_FINGERPRINT chooses one of several certificates.
// SAFESIGN_PROVIDER chooses another provider of SafeSign, such as a certificate file for a test.
using System.Diagnostics;
using System.Reflection.PortableExecutable;

const string Certum = "certum";

const int CodeSeconds = 30;

var provider = Environment.GetEnvironmentVariable("SAFESIGN_PROVIDER") is { Length: > 0 } chosen ? chosen : Certum;

if (provider == Certum && (!IsSet("CERTUM_USER_ID") || !IsSet("CERTUM_OTP_URI")))
{
    await Console.Error.WriteLineAsync("Certum needs the secrets CERTUM_USER_ID and CERTUM_OTP_URI. docs/release.md explains where to find them.");
    return 1;
}

var files = new List<string>();

foreach (var item in args)
{
    files.AddRange(Directory.Exists(item) ? Array.FindAll(Directory.GetFiles(item), static file => Path.GetExtension(file) is ".exe" or ".dll" or ".msi") : [item]);
}

// Libraries from other makers keep the signature of their maker.
foreach (var file in files.FindAll(IsSigned))
{
    await Console.Out.WriteLineAsync($"{file} is already signed.");
    _ = files.Remove(file);
}

if (files.Count == 0)
{
    return 0;
}

if (provider == Certum)
{
    // Every run signs in with a code that is valid for half a minute and works once. The run before may have used the current one.
    await Task.Delay(TimeSpan.FromSeconds(CodeSeconds - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % CodeSeconds)));
}

string[] arguments =
[
    "tool", "run", "safesign", "sign", .. files, "--provider", provider, "--hash", "SHA256", "--timestamp-url", "http://time.certum.pl",
    "--description", "AgentGrid", "--description-url", "https://github.com/ChrisPulman/AgentGrid",
];

var status = await Process.RunAsync("dotnet", arguments);

return status.ExitCode;

static bool IsSet(string name) => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name));

static bool IsSigned(string file)
{
    if (Path.GetExtension(file) == ".msi")
    {
        return false;
    }

    using var reader = new PEReader(File.OpenRead(file));
    return reader.PEHeaders.PEHeader is { CertificateTableDirectory.Size: > 0 };
}
