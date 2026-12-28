// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Plugins;

/// <summary>Reads a declarative manifest from an explicitly pinned HTTPS repository without checkout.</summary>
internal static class PluginGit
{
    /// <summary>The only repository file exposed to the plugin importer.</summary>
    private const string ManifestName = "agentgrid-plugin.json";

    /// <summary>The maximum manifest size in bytes.</summary>
    private const int MaximumBytes = 65_536;

    /// <summary>The literal option selecting an isolated repository.</summary>
    private const string GitDirectoryOption = "--git-dir";

    /// <summary>The Git object inspection command.</summary>
    private const string CatFileCommand = "cat-file";

    /// <summary>The bounded process I/O buffer size.</summary>
    private const int BufferBytes = 4_096;

    /// <summary>The maximum scalar metadata output size.</summary>
    private const int MetadataBytes = 128;

    /// <summary>The maximum tree entry output size.</summary>
    private const int TreeEntryBytes = 256;

    /// <summary>The overall network operation timeout in seconds.</summary>
    private const int TimeoutSeconds = 45;

    /// <summary>The required SHA-1 pin length.</summary>
    private const int PinLength = 40;

    /// <summary>Fetches a pinned commit into an isolated temporary bare repository.</summary>
    /// <param name="url">The credential-free HTTPS repository URL.</param>
    /// <param name="commit">The full forty-digit hexadecimal commit identifier.</param>
    /// <param name="token">The operation cancellation token.</param>
    /// <returns>The manifest text.</returns>
    /// <exception cref="IOException">The URL or manifest is invalid or unavailable.</exception>
    internal static async Task<string> ReadAsync(string url, string commit, CancellationToken token)
    {
        ValidateCommit(commit);
        var uri = ValidateUrl(url);

        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        var root = Directory.CreateTempSubdirectory("agentgrid-plugin-").FullName;
        try
        {
            var repository = Path.Combine(root, "repository.git");
            await RunAsync(root, ["init", "--bare", "--template=", repository], BufferBytes, timeout.Token);
            await RunAsync(root, [GitDirectoryOption, repository, "fetch", "--no-tags", "--no-recurse-submodules", "--depth=1", "--", uri.AbsoluteUri, commit], BufferBytes, timeout.Token);
            return await ReadFromBareRepositoryAsync(repository, commit, timeout.Token);
        }
        finally
        {
            Workspaces.DeleteFolder(new(root));
        }
    }

    /// <summary>Reads a regular manifest blob from a trusted local bare repository without materializing files.</summary>
    /// <param name="repository">The trusted bare repository directory.</param>
    /// <param name="commit">The full commit identifier.</param>
    /// <param name="token">The operation cancellation token.</param>
    /// <returns>The bounded UTF-8 manifest content.</returns>
    /// <exception cref="IOException">The pin or manifest is invalid or unavailable.</exception>
    internal static async Task<string> ReadFromBareRepositoryAsync(string repository, string commit, CancellationToken token)
    {
        ValidateCommit(commit);
        var root = Path.GetFullPath(repository);
        var type = await RunAsync(root, [GitDirectoryOption, root, CatFileCommand, "-t", commit], MetadataBytes, token);
        if (type.Trim() != "commit")
        {
            throw new IOException("The plugin pin must identify a commit.");
        }

        var entry = await RunAsync(root, [GitDirectoryOption, root, "ls-tree", commit, "--", ManifestName], TreeEntryBytes, token);
        if (!entry.StartsWith("100644 blob ", StringComparison.Ordinal) && !entry.StartsWith("100755 blob ", StringComparison.Ordinal))
        {
            throw new IOException("The pinned plugin manifest must be a regular file.");
        }

        var objectName = $"{commit}:{ManifestName}";
        var size = await RunAsync(root, [GitDirectoryOption, root, CatFileCommand, "-s", objectName], MetadataBytes, token);
        if (!long.TryParse(size.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > MaximumBytes)
        {
            throw new IOException("The plugin manifest exceeds 64 KiB.");
        }

        return await RunAsync(root, [GitDirectoryOption, root, CatFileCommand, "blob", objectName], MaximumBytes, token);
    }

    /// <summary>Rejects ambiguous or option-like revision expressions.</summary>
    /// <param name="commit">The proposed commit pin.</param>
    /// <exception cref="IOException">The pin is not a full hexadecimal SHA-1 identifier.</exception>
    private static void ValidateCommit(string commit)
    {
        if (commit is null || commit.Length != PinLength)
        {
            throw new IOException("A full forty-digit hexadecimal Git commit is required.");
        }

        foreach (var digit in commit)
        {
            if (!char.IsAsciiHexDigit(digit))
            {
                throw new IOException("The Git commit contains a non-hexadecimal digit.");
            }
        }
    }

    /// <summary>Validates a credential-free HTTPS repository location.</summary>
    /// <param name="url">The proposed repository URL.</param>
    /// <returns>The validated absolute URI.</returns>
    /// <exception cref="IOException">The URL permits an unsafe transport or includes credentials or suffixes.</exception>
    private static Uri ValidateUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0)
        {
            throw new IOException("A credential-free HTTPS Git URL without a query or fragment is required.");
        }

        foreach (var character in url)
        {
            if (character is '\\' or '?' or '#' || char.IsControl(character))
            {
                throw new IOException("The Git URL includes a forbidden character.");
            }
        }

        return uri;
    }

    /// <summary>Prepares Git without inherited configuration or interaction.</summary>
    /// <param name="root">Temporary repository directory.</param>
    /// <param name="arguments">Literal arguments.</param>
    /// <returns>The isolated start information.</returns>
    private static ProcessStartInfo Prepare(string root, string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        var keys = new List<string>(start.Environment.Keys);
        foreach (var key in keys)
        {
            if (key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
            {
                _ = start.Environment.Remove(key);
            }
        }

        GitInteraction.Configure(start);
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        start.Environment["GIT_ALLOW_PROTOCOL"] = "https";
        start.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        string[] settings =
        [
            $"core.hooksPath={Path.Combine(root, "disabled-hooks")}", "credential.helper=", "http.followRedirects=false",
            "http.sslVerify=true", "protocol.allow=never", "protocol.https.allow=always", "maintenance.auto=false", "gc.auto=0",
        ];
        foreach (var setting in settings)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(setting);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    /// <summary>Runs Git with isolated configuration and bounded output, awaiting termination before cleanup.</summary>
    /// <param name="root">The isolated working directory.</param>
    /// <param name="arguments">The literal Git arguments.</param>
    /// <param name="maximum">The output byte limit.</param>
    /// <param name="token">The operation cancellation token.</param>
    /// <returns>The UTF-8 standard output.</returns>
    /// <exception cref="IOException">Git fails or produces oversized output.</exception>
    private static async Task<string> RunAsync(string root, string[] arguments, int maximum, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = Prepare(root, arguments);
        Process? started;
        try
        {
            started = Process.Start(start);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            throw new IOException("Git could not be started.");
        }

        using var process = started ?? throw new IOException("Git could not be started.");
        process.StandardInput.Close();
        try
        {
            var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            await using var output = new MemoryStream();
            var buffer = new byte[BufferBytes];
            int count;
            while ((count = await process.StandardOutput.BaseStream.ReadAsync(buffer, token)) != 0)
            {
                if (output.Length + count > maximum)
                {
                    throw new IOException("Git output exceeds the permitted size.");
                }

                await output.WriteAsync(buffer.AsMemory(0, count), token);
            }

            var status = await process.WaitForExitStatusAsync(token);
            await error;
            if (status.ExitCode != 0)
            {
                throw new IOException("Git could not retrieve the pinned plugin manifest.");
            }

            return new UTF8Encoding(false, true).GetString(output.GetBuffer(), 0, (int)output.Length);
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(true);
                }
                catch (InvalidOperationException)
                {
                    // The process exited between the status check and termination.
                }

                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
