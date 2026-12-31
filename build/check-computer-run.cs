// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Checks the bundled executable's hash, self-contained startup and restricted MCP catalog without controlling the desktop.
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

const int TimeoutSeconds = 30;

const int CatalogRequest = 2;

const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{ """
    + "\"name\":\"AgentGrid packaging check\",\"version\":\"1.0.0\"}}}";

if (args is not [var runtime])
{
    await Console.Error.WriteLineAsync("Write dotnet run build/check-computer-run.cs <runtime identifier>.");
    return 1;
}

var root = Path.GetFullPath(Path.Combine(GetFolder(), ".."));

var bundle = Path.Combine(root, "artifacts", "computer-run", runtime);

using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(bundle, "manifest.json")));

using var pin = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "build", "computer-run.json")));

var manifest = metadata.RootElement;

CheckResources(root, runtime, bundle);

await using var payload = File.OpenRead(Path.Combine(bundle, "payload"));

if (manifest.GetProperty("schemaVersion").GetInt32() != 1 || manifest.GetProperty("runtimeIdentifier").GetString() != runtime
    || manifest.GetProperty("sourceRevision").GetString() != pin.RootElement.GetProperty("revision").GetString()
    || manifest.GetProperty("sourceRepository").GetString() != pin.RootElement.GetProperty("repository").GetString()
    || manifest.GetProperty("sha256").GetString() != Convert.ToHexStringLower(await SHA256.HashDataAsync(payload)))
{
    throw new InvalidDataException("The staged computer-run bundle does not match its pinned manifest.");
}

var directory = Directory.CreateTempSubdirectory("agentgrid-computer-run-check-");

try
{
    var executable = Path.Combine(directory.FullName, runtime.StartsWith("win-", StringComparison.Ordinal) ? "CodexComputerRunMCPServer.exe" : "CodexComputerRunMCPServer");
    File.Copy(payload.Name, executable);
    if (!OperatingSystem.IsWindows())
    {
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    var missingRuntime = Path.Combine(directory.FullName, "no-dotnet-runtime");
    _ = Directory.CreateDirectory(missingRuntime);
    var start = new ProcessStartInfo(executable, ["--agentgrid-testing"])
    {
        WorkingDirectory = directory.FullName,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };
    start.Environment["DOTNET_ROOT"] = missingRuntime;
    start.Environment["DOTNET_ROOT_X64"] = missingRuntime;
    start.Environment["DOTNET_ROOT_ARM64"] = missingRuntime;
    start.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
    using var process = Process.Start(start) ?? throw new IOException("The bundled computer server did not start.");
    var errors = process.StandardError.ReadToEndAsync();
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
    try
    {
        await process.StandardInput.WriteLineAsync(Initialize);
        using var initialized = await ResponseAsync(process, 1, deadline.Token);
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
        using var catalog = await ResponseAsync(process, CatalogRequest, deadline.Token);
        var tools = catalog.RootElement.GetProperty("result").GetProperty("tools");
        const int ExpectedTools = 6;
        if (tools.GetArrayLength() != ExpectedTools)
        {
            throw new InvalidDataException("The embedded server must expose only the six testing tools.");
        }

        foreach (var tool in tools.EnumerateArray())
        {
            var name = tool.GetProperty("name").GetString();
            if (name is not ("testing_windows" or "testing_window_capture" or "testing_window_invoke" or "testing_tabs" or "testing_tab_capture" or "testing_tab_invoke"))
            {
                throw new InvalidDataException("The embedded server exposed a tool outside the testing profile.");
            }
        }

        process.StandardInput.Close();
        var status = await process.WaitForExitStatusAsync(deadline.Token);
        if (status.ExitCode != 0)
        {
            throw new InvalidDataException($"The embedded server failed: {await errors}");
        }
    }
    finally
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
    }
}
finally
{
    const int SharingViolation = unchecked((int)0x80070020);
    const int LockViolation = unchecked((int)0x80070021);
    const int MaxCleanupAttempts = 5;
    const int RetryMilliseconds = 500;
    var attempt = 0;
    while (true)
    {
        attempt++;
        try
        {
            directory.Delete(recursive: true);
            break;
        }
        catch (IOException error) when (OperatingSystem.IsWindows()
            && attempt < MaxCleanupAttempts
            && error.HResult is SharingViolation or LockViolation)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(RetryMilliseconds));
        }
    }
}

await Console.Out.WriteLineAsync($"{runtime}: pinned self-contained computer-run bundle and restricted MCP catalog verified.");

return 0;

static string GetFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

static void CheckResources(string root, string runtime, string bundle)
{
    var assembly = Path.Combine(root, "src", "AgentGrid.App", "bin", "Release", "net11.0", runtime, "AgentGrid.dll");
    using var reader = new PEReader(File.OpenRead(assembly));
    var metadata = reader.GetMetadataReader();
    var section = reader.GetSectionData(reader.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress);
    var expected = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AgentGrid.ComputerRun.executable"] = "payload",
        ["AgentGrid.ComputerRun.manifest.json"] = "manifest.json",
        ["AgentGrid.ComputerRun.LICENSE"] = "LICENSE",
    };
    foreach (var handle in metadata.ManifestResources)
    {
        var resource = metadata.GetManifestResource(handle);
        if (!expected.Remove(metadata.GetString(resource.Name), out var file))
        {
            continue;
        }

        var content = section.GetReader(checked((int)resource.Offset), section.Length - checked((int)resource.Offset));
        var bytes = content.ReadBytes(content.ReadInt32());
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), SHA256.HashData(File.ReadAllBytes(Path.Combine(bundle, file)))))
        {
            throw new InvalidDataException("The compiled Master does not contain the staged computer-run resources.");
        }
    }

    if (expected.Count != 0)
    {
        throw new InvalidDataException("The compiled Master is missing computer-run resources.");
    }
}

static async Task<JsonDocument> ResponseAsync(Process process, int id, CancellationToken token)
{
    while (await process.StandardOutput.ReadLineAsync(token) is { } line)
    {
        var response = JsonDocument.Parse(line);
        if (response.RootElement.TryGetProperty(nameof(id), out var actual) && actual.TryGetInt32(out var number) && number == id)
        {
            if (!response.RootElement.TryGetProperty("result", out _))
            {
                response.Dispose();
                throw new InvalidDataException("The embedded server rejected its packaging verification request.");
            }

            return response;
        }

        response.Dispose();
    }

    throw new IOException("The embedded server closed its response stream.");
}
