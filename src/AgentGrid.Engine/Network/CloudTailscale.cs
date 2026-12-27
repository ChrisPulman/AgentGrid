// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Network;

/// <summary>
/// Runs Tailscale in a cloud environment. Those have no services, often no network device for it, and only let web traffic out.
/// So it runs as a plain program of this user that hands incoming connections to the node, and its files are in the node's own folder.
/// </summary>
/// <param name="folder">The folder for its programs, its state and its log.</param>
/// <param name="download">Loads a file of the maker by its name.</param>
/// <param name="key">A key of the user's network that connects without a sign-in, or an empty string.</param>
internal sealed class CloudTailscale(string folder, Func<string, CancellationToken, Task<byte[]>> download, string key) : ICloudNetwork
{
    /// <summary>The variable with the key, as Tailscale calls it as well.</summary>
    internal const string KeyVariable = "TS_AUTHKEY";

    /// <summary>The program that controls the other one.</summary>
    private const string Control = "tailscale";

    /// <summary>The program that connects the computer.</summary>
    private const string Daemon = "tailscaled";

    /// <summary>The largest file to load.</summary>
    private const int MaxSize = 256 * 1024 * 1024;

    /// <summary>How often the state is read while something starts.</summary>
    private const int Attempts = 60;

    /// <summary>Loads the files. It uses the proxy of the environment.</summary>
    private static readonly HttpClient _client = new() { BaseAddress = new("https://pkgs.tailscale.com/stable/"), Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = MaxSize };

    /// <summary>The pause between two looks at the state.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets the file through which the two programs talk.</summary>
    private string SocketPath => Path.Combine(folder, "tailscaled.sock");

    /// <summary>Gets the file with the output of the programs.</summary>
    private string LogPath => Path.Combine(folder, "tailscaled.log");

    /// <inheritdoc/>
    public async Task<(TailnetStatus Status, string Link)> ConnectAsync(string name, TextWriter output, CancellationToken cancellationToken)
    {
        PrivateFile.CreateFolder(folder);
        if (!File.Exists(Path.Combine(folder, Daemon)) || !File.Exists(Path.Combine(folder, Control)))
        {
            await output.WriteLineAsync("Getting Tailscale…".AsMemory(), cancellationToken).ConfigureAwait(false);
            await InstallAsync(cancellationToken).ConfigureAwait(false);
        }

        var content = await ReadAsync(cancellationToken).ConfigureAwait(false);
        if (content.Length == 0)
        {
            // The program does not survive a pause of the environment, but its state does.
            string[] daemon = [Path.Combine(folder, Daemon), "--tun=userspace-networking", $"--statedir={folder}", $"--socket={SocketPath}"];
            await BackgroundProgram.StartAsync(LogPath, daemon).ConfigureAwait(false);
            content = await WaitAsync(static content => content.Length > 0 && !IsStarting(content), cancellationToken).ConfigureAwait(false);
        }

        if (content.Length == 0)
        {
            throw new IOException($"Tailscale does not start. {LogPath} says why.");
        }

        if (Tailscale.Read(content).State != TailnetState.Connected)
        {
            await SignInAsync(name).ConfigureAwait(false);
            content = await WaitAsync(static content => Tailscale.Read(content).State != TailnetState.Disconnected || ReadLink(content).Length > 0, cancellationToken).ConfigureAwait(false);
        }

        return (Tailscale.Read(content), ReadLink(content));
    }

    /// <summary>Loads a file of the maker.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The content.</returns>
    /// <exception cref="IOException">It cannot be loaded.</exception>
    internal static async Task<byte[]> DownloadAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.GetByteArrayAsync(new Uri(name, UriKind.Relative), cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            throw new IOException($"Tailscale could not be loaded from {_client.BaseAddress}. The environment needs access to pkgs.tailscale.com and *.tailscale.com. {exception.Message}", exception);
        }
    }

    /// <summary>Loads the newest version, checks it and keeps its two programs.</summary>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when they are there.</returns>
    /// <exception cref="IOException">There is none for this computer, or the file is damaged.</exception>
    internal async Task InstallAsync(CancellationToken cancellationToken)
    {
        var list = await download("?mode=json", cancellationToken).ConfigureAwait(false);
        var name = FindPackage(list, RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64"u8 : "amd64"u8);
        if (name.Length == 0)
        {
            throw new IOException("Tailscale has no version for this computer.");
        }

        var package = await download(name, cancellationToken).ConfigureAwait(false);
        var hash = Encoding.ASCII.GetString(await download($"{name}.sha256", cancellationToken).ConfigureAwait(false)).Trim();
        if (!Secrets.AreEqual(Convert.ToHexStringLower(SHA256.HashData(package)), hash))
        {
            throw new IOException($"{name} is damaged. Run the command again.");
        }

        await using var compressed = new GZipStream(new MemoryStream(package), CompressionMode.Decompress);
        await using var archive = new TarReader(compressed);
        while (await archive.GetNextEntryAsync(cancellationToken: cancellationToken).ConfigureAwait(false) is { } entry)
        {
            // Only the names are used, so a file never gets to another folder.
            if (Path.GetFileName(entry.Name) is Control or Daemon && entry.DataStream is not null)
            {
                await entry.ExtractToFileAsync(Path.Combine(folder, Path.GetFileName(entry.Name)), overwrite: true, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Finds the package for a processor in the list of the maker.</summary>
    /// <param name="list">The list.</param>
    /// <param name="processor">The processor as the maker calls it.</param>
    /// <returns>The name of the file, or an empty string.</returns>
    private static string FindPackage(byte[] list, ReadOnlySpan<byte> processor)
    {
        var name = new JsonCursor(list)["Tarballs"u8][processor].GetString();
        return name.AsSpan().ContainsAny('/', '\\') ? string.Empty : name;
    }

    /// <summary>Reads the sign-in page that Tailscale waits for.</summary>
    /// <param name="content">The state as Tailscale describes it.</param>
    /// <returns>The address, or an empty string.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ReadLink(byte[] content) => new JsonCursor(content)["AuthURL"u8].GetString();

    /// <summary>Checks whether Tailscale does not know yet whether it is signed in.</summary>
    /// <param name="content">The state as Tailscale describes it.</param>
    /// <returns>Whether that is so.</returns>
    private static bool IsStarting(byte[] content) => new JsonCursor(content)["BackendState"u8].GetString() is "NoState" or "Starting";

    /// <summary>Asks for the sign-in, or uses the key. The program waits for the user in the background, because nobody sees its output before it ends.</summary>
    /// <param name="name">The name of the computer in the network.</param>
    /// <returns>A task that ends when the request is on its way.</returns>
    private async Task SignInAsync(string name)
    {
        List<string> arguments = [Path.Combine(folder, Control), $"--socket={SocketPath}", "up", "--reset", $"--hostname={name}"];
        if (key.Length > 0)
        {
            // Other programs can see the arguments, so they only name the file.
            var path = Path.Combine(folder, "key");
            PrivateFile.Write(path, Encoding.UTF8.GetBytes(key));
            arguments.Add($"--auth-key=file:{path}");
        }

        await BackgroundProgram.StartAsync(LogPath, [.. arguments]).ConfigureAwait(false);
    }

    /// <summary>Waits for a state.</summary>
    /// <param name="isReached">Checks the state as Tailscale describes it.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The last state, which can be another one when it takes too long.</returns>
    private async Task<byte[]> WaitAsync(Func<byte[], bool> isReached, CancellationToken cancellationToken)
    {
        byte[] content = [];
        for (var attempt = 0; attempt < Attempts && !isReached(content); attempt++)
        {
            await Task.Delay(_pause, cancellationToken).ConfigureAwait(false);
            content = await ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        return content;
    }

    /// <summary>Reads the state.</summary>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The state as Tailscale describes it, or nothing when it does not run.</returns>
    /// <exception cref="IOException">The program cannot be started.</exception>
    private async Task<byte[]> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(folder, Control), [$"--socket={SocketPath}", "status", "--json"]) { RedirectStandardOutput = true, RedirectStandardError = true };
            var result = await ToolProcess.RunAsync(start, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? Encoding.UTF8.GetBytes(result.Output) : [];
        }
        catch (Win32Exception exception)
        {
            throw new IOException($"Tailscale does not start. {exception.Message}", exception);
        }
    }
}
