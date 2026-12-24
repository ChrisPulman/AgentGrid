// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Signs programs, libraries and installers with SafeSign: dotnet run build/sign.cs <file or folder>...
// Certum's cloud needs CERTUM_USER_ID and CERTUM_OTP_URI. CERTUM_CERT_FINGERPRINT chooses one of several certificates.
// SAFESIGN_PROVIDER chooses another provider of SafeSign, such as a certificate file for a test.
using System.Diagnostics;
using System.Reflection.PortableExecutable;

const string Certum = "certum";

const string UserVariable = "CERTUM_USER_ID";

const string CodeVariable = "CERTUM_OTP_URI";

const string FingerprintVariable = "CERTUM_CERT_FINGERPRINT";

const int CodeSeconds = 30;

var provider = Environment.GetEnvironmentVariable("SAFESIGN_PROVIDER") is { Length: > 0 } chosen ? chosen : Certum;

// Secrets that are pasted often end with a space or a line break.
var user = Read(UserVariable);

var code = Read(CodeVariable);

var fingerprint = Read(FingerprintVariable);

if (provider == Certum && (user.Length == 0 || code.Length == 0))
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

string[] arguments =
[
    "tool", "run", "safesign", "sign", .. files, "--provider", provider, "--hash", "SHA256", "--timestamp-url", "http://time.certum.pl",
    "--description", "AgentGrid", "--description-url", "https://github.com/ChrisPulman/AgentGrid",
];

var start = new ProcessStartInfo("dotnet", arguments);

if (provider == Certum)
{
    // GitHub hides the secrets as they are stored. Without the spaces they are other texts.
    if (Read("GITHUB_ACTIONS") == "true")
    {
        foreach (var secret in Array.FindAll([user, code, fingerprint], static secret => secret.Length > 0))
        {
            await Console.Out.WriteLineAsync($"::add-mask::{secret}");
        }
    }

    // SafeSign looks for the variable "username" before CERTUM_USER_ID. On Windows that is USERNAME, the account of the computer, so the user is an option.
    start.ArgumentList.Add("--provider-option");
    start.ArgumentList.Add($"email={user}");
    start.Environment[CodeVariable] = code;
    start.Environment[FingerprintVariable] = fingerprint;

    // Every run signs in with a code that is valid for half a minute and works once. The run before may have used the current one.
    await Task.Delay(TimeSpan.FromSeconds(CodeSeconds - (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % CodeSeconds)));
}

var status = await Process.RunAsync(start);

return status.ExitCode;

static string Read(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? string.Empty;

static bool IsSigned(string file)
{
    if (Path.GetExtension(file) == ".msi")
    {
        return false;
    }

    using var reader = new PEReader(File.OpenRead(file));
    return reader.PEHeaders.PEHeader is { CertificateTableDirectory.Size: > 0 };
}
