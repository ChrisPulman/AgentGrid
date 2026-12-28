// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Memory;

/// <summary>Provisions an isolated tool and runtime for the orchestrator account without requiring an SDK.</summary>
internal static class MemoryInstaller
{
    /// <summary>Tool package version.</summary>
    private const string Version = "1.2.0";

    /// <summary>Servicing release containing both required shared frameworks.</summary>
    private const string RuntimeVersion = "10.0.16";

    /// <summary>SHA-512 of the signed NuGet package.</summary>
    private const string PackageHash = "A14FBD14392DA9A975E4BDC94CCAAE662AD9954D338A912D7326A896AD5EF4A39C4241CBBA197E316FF376FE268DE73E6F92449263C0B89B171B367C7C0FB450";

    /// <summary>Limit for each compressed artifact.</summary>
    private const int MaxBytes = 80 * 1024 * 1024;

    /// <summary>Maximum time for first use.</summary>
    private const int TimeoutMinutes = 4;

    /// <summary>Per-process single flight, with atomic directory publication across processes.</summary>
    private static readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Downloads only the pinned public artifacts.</summary>
    private static readonly HttpClient _client = new() { MaxResponseContentBufferSize = MaxBytes, Timeout = TimeSpan.FromMinutes(TimeoutMinutes) };

    /// <summary>Gets the executable host beside the managed tool.</summary>
    /// <param name="folder">The versioned installation.</param>
    /// <returns>The private host.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Host(string folder) => Path.Combine(folder, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");

    /// <summary>Resolves a trusted local override or provisions the selected leader's private server.</summary>
    /// <param name="token">Cancels provisioning.</param>
    /// <returns>Absolute executable or private managed entry point.</returns>
    /// <exception cref="IOException">The override is invalid or provisioning failed.</exception>
    internal static async Task<string> EnsureAsync(CancellationToken token)
    {
        var program = Environment.GetEnvironmentVariable("AGENTGRID_REACTIVEMEMORY_PATH");
        if (!string.IsNullOrWhiteSpace(program))
        {
            return Path.IsPathFullyQualified(program) && File.Exists(program)
                ? program
                : throw new IOException("Remove AGENTGRID_REACTIVEMEMORY_PATH for automatic setup or specify an absolute executable path.");
        }

        var cache = Environment.GetEnvironmentVariable("AGENTGRID_REACTIVEMEMORY_CACHE")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "AgentGrid", "ReactiveMemory");
        if (!Path.IsPathFullyQualified(cache))
        {
            throw new IOException("The orchestrator needs a writable absolute ReactiveMemory cache directory.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(TimeoutMinutes));
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await ProvisionAsync(cache, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsSetupFailure(error))
        {
            throw new IOException("Automatic ReactiveMemory setup failed. Check orchestrator cache permissions and access to api.nuget.org and builds.dotnet.microsoft.com. Retry setup.", error);
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>Checks the complete artifact before any files are extracted.</summary>
    /// <param name="bytes">The downloaded archive.</param>
    /// <param name="hash">The pinned SHA-512 digest.</param>
    /// <exception cref="InvalidDataException">The artifact is not the approved release.</exception>
    internal static void Verify(byte[] bytes, string hash)
    {
        if (!SHA512.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(hash)))
        {
            throw new InvalidDataException("ReactiveMemory artifact integrity verification failed.");
        }
    }

    /// <summary>Checks for recoverable provisioning failures.</summary>
    /// <param name="error">The installation failure.</param>
    /// <returns>Whether an operator can retry setup.</returns>
    private static bool IsSetupFailure(Exception error) => error is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidDataException;

    /// <summary>Chooses a digest from Microsoft's .NET 10 release metadata for the native host.</summary>
    /// <param name="rid">The published runtime identifier.</param>
    /// <returns>The pinned digest.</returns>
    /// <exception cref="IOException">Unsupported runtime.</exception>
    private static string RuntimeHash(string rid) => rid switch
    {
        "linux-arm64" => "8f7b6d3350e9c7387fa55dc8deb19c8a797462714d38343f016ef6c388cc78c38bc9fc5dfa5e317f2098dcd968a43dd1792dfdcdf25d29bd1587e6b1fbd3d0f6",
        "linux-x64" => "83b3fb5c730d118e3dfc23b3ec3bc52b3340bf793a73ed16c1e4d15fc8baf85ebe4b4d52f5ca2dc542dda67a55c060bc8911204ba2f3217d4b644b966cf1aa72",
        "osx-arm64" => "4e41877a87158cb2867de438227471a1afcdcb3e7ec042d89d458b5e0b35191f694346be7ff85dcac31cbd0dc6467aba2381c18b86f9b87e99c956db40ef84ea",
        "osx-x64" => "7eef701dbcc5af6093e58375dbd369050c5e53e3e3ab4a6c8fac609d1d8bb8cf8ec9c525074dafb58fc7d0d0829bbddf40a644e96b16b73a4202b2cc80afbbba",
        "win-arm64" => "fab895e6b7eec9fd0c09aa3def1d0f39178648257b9641026a4963249229309fb0681c0016a3bf8514f156dc492dfa39774ec49eb3295c19b9246ea9445400c9",
        "win-x64" => "f269067d5c062825b6fde8a098fe04454827dc33f61a553214526b436199d717dd800e601e4c357deb49662614ce30a1cc7e809b6d12ee0e6c8bacf94beb6c8f",
        _ => throw new IOException("No approved ReactiveMemory runtime for this platform."),
    };

    /// <summary>Computes the private managed server entry point.</summary>
    /// <param name="folder">Versioned installation.</param>
    /// <returns>The path in the tool package.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Entry(string folder) => Path.Combine(folder, "tools", "net10.0", "any", "CP.ReactiveMemory.MCP.Server.dll");

    /// <summary>Checks the essential parts of an atomically published installation.</summary>
    /// <param name="folder">Versioned installation.</param>
    /// <returns>Whether the runtime and tool are present.</returns>
    private static bool Ready(string folder) =>
        File.Exists(Host(folder)) && File.Exists(Entry(folder)) && File.Exists(Path.ChangeExtension(Entry(folder), "runtimeconfig.json"))
        && File.Exists(Path.Combine(folder, "shared", "Microsoft.AspNetCore.App", RuntimeVersion, "Microsoft.AspNetCore.dll"));

    /// <summary>Installs into staging and makes only a fully verified installation visible to concurrent nodes.</summary>
    /// <param name="cache">Account-private directory.</param>
    /// <param name="token">Cancels first use.</param>
    /// <returns>The managed program.</returns>
    /// <exception cref="InvalidDataException">The package was incomplete.</exception>
    private static async Task<string> ProvisionAsync(string cache, CancellationToken token)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        var target = Path.Combine(cache, $"{Version}-{RuntimeVersion}-{rid}");
        if (Ready(target))
        {
            return Entry(target);
        }

        PrivateFile.CreateFolder(cache);
        var stage = Path.Combine(cache, Guid.NewGuid().ToString("N"));
        PrivateFile.CreateFolder(stage);
        try
        {
            await ExtractAsync(stage, rid, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!Ready(stage))
            {
                throw new InvalidDataException("The ReactiveMemory installation was incomplete.");
            }

            if (Directory.Exists(target) && !Ready(target))
            {
                Directory.Move(target, $"{stage}.incomplete");
            }

            try
            {
                Directory.Move(stage, target);
            }
            catch (IOException) when (Ready(target))
            {
                // Another node sharing this account published the same verified version.
            }

            return Entry(target);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    /// <summary>Unpacks pinned tool and runtime archives without a shell, package feeds or global installation.</summary>
    /// <param name="stage">Empty private staging folder.</param>
    /// <param name="rid">The current platform.</param>
    /// <param name="token">Cancels downloads.</param>
    /// <returns>Completion of the installation.</returns>
    private static async Task ExtractAsync(string stage, string rid, CancellationToken token)
    {
        var digest = RuntimeHash(rid);
        var extension = OperatingSystem.IsWindows() ? "zip" : "tar.gz";
        var address = $"https://builds.dotnet.microsoft.com/dotnet/aspnetcore/Runtime/{RuntimeVersion}/aspnetcore-runtime-{RuntimeVersion}-{rid}.{extension}";
        var runtime = await _client.GetByteArrayAsync(new Uri(address), token).ConfigureAwait(false);
        Verify(runtime, digest);
        await using var archive = new MemoryStream(runtime, false);
        if (OperatingSystem.IsWindows())
        {
            await ZipFile.ExtractToDirectoryAsync(archive, stage, token).ConfigureAwait(false);
        }
        else
        {
            await using var gzip = new GZipStream(archive, CompressionMode.Decompress);
            await TarFile.ExtractToDirectoryAsync(gzip, stage, false, token).ConfigureAwait(false);
        }

        var uri = new Uri($"https://api.nuget.org/v3-flatcontainer/cp.reactivememory.mcp.server/{Version}/cp.reactivememory.mcp.server.{Version}.nupkg");
        var package = await _client.GetByteArrayAsync(uri, token).ConfigureAwait(false);
        Verify(package, PackageHash);
        await using var content = new MemoryStream(package, false);
        await ZipFile.ExtractToDirectoryAsync(content, stage, token).ConfigureAwait(false);
    }
}
