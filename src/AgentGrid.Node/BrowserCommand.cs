// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using AgentGrid.Core.Client;

namespace AgentGrid.Node;

/// <summary>Controls the browser granted to this agent session.</summary>
internal static class BrowserCommand
{
    /// <summary>Explains the available browser commands.</summary>
    private const string Usage = "Use browser status|inspect|navigate <http(s)-url>|click <x> <y>|type|screenshot. Type reads text from standard input.";

    /// <summary>The usage error exit code.</summary>
    private const int UsageError = 2;

    /// <summary>The length of a GUID in compact notation.</summary>
    private const int PipeLength = 32;

    /// <summary>The start of the capability secret after its separator.</summary>
    private const int SecretOffset = PipeLength + 1;

    /// <summary>The length of a URL-safe token encoding 32 random bytes.</summary>
    private const int SecretLength = 43;

    /// <summary>The complete compact pipe and token capability length.</summary>
    private const int CredentialLength = SecretOffset + SecretLength;

    /// <summary>The successful response prefix.</summary>
    private const string SuccessPrefix = "OK ";

    /// <summary>The failed response prefix.</summary>
    private const string ErrorPrefix = "ERROR ";

    /// <summary>Runs a browser command using the task's capability.</summary>
    /// <param name="args">Command words excluding browser.</param>
    /// <param name="input">Text to type.</param>
    /// <param name="output">Command result.</param>
    /// <param name="credential">The task browser capability.</param>
    /// <param name="token">Cancels the command.</param>
    /// <returns>Zero on success.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<int> RunAsync(string[] args, TextReader input, TextWriter output, string? credential, CancellationToken token) =>
        RunAsync(args, input, output, credential, BrowserPipe.CallAsync, token);

    /// <summary>Runs a command with an explicit browser transport.</summary>
    /// <param name="args">Command words.</param>
    /// <param name="input">Text to type.</param>
    /// <param name="output">Command result.</param>
    /// <param name="credential">The task browser capability.</param>
    /// <param name="call">Calls the browser pipe.</param>
    /// <param name="token">Cancels the command.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(
        string[] args,
        TextReader input,
        TextWriter output,
        string? credential,
        Func<string, string, string, CancellationToken, Task<string>> call,
        CancellationToken token)
    {
        if (!ValidArguments(args))
        {
            await output.WriteLineAsync(Usage.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return UsageError;
        }

        if (!ValidCredential(credential))
        {
            await output.WriteLineAsync("Browser access is unavailable for this session.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return Program.Failure;
        }

        try
        {
            token.ThrowIfCancellationRequested();
            var request = new JsonArray();
            foreach (var argument in args)
            {
                request.Add((JsonNode?)JsonValue.Create(argument));
            }

            if (args[0] == "type")
            {
                request.Add((JsonNode?)JsonValue.Create(await input.ReadToEndAsync(token).ConfigureAwait(false)));
            }

            var response = await call(credential![..PipeLength], credential[SecretOffset..], request.ToJsonString(), token).ConfigureAwait(false);
            var success = response.StartsWith(SuccessPrefix, StringComparison.Ordinal);
            var message = "Invalid browser response.";
            if (success)
            {
                message = response[SuccessPrefix.Length..];
            }
            else if (response.StartsWith(ErrorPrefix, StringComparison.Ordinal))
            {
                message = response[ErrorPrefix.Length..];
            }

            var safe = message.Replace(credential, "[redacted]", StringComparison.Ordinal).Replace(credential[SecretOffset..], "[redacted]", StringComparison.Ordinal);
            await output.WriteLineAsync(safe.AsMemory(), token).ConfigureAwait(false);
            return success ? 0 : Program.Failure;
        }
        catch (OperationCanceledException)
        {
            await output.WriteLineAsync("Browser command canceled.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return Program.Failure;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await output.WriteLineAsync("Browser command failed. Check that the session browser is available.".AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return Program.Failure;
        }
    }

    /// <summary>Registers cancellation for a console command.</summary>
    /// <param name="args">Command words.</param>
    /// <param name="output">Command result.</param>
    /// <returns>The exit status.</returns>
    internal static async Task<int> RunConsoleAsync(string[] args, TextWriter output)
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            return await RunAsync(args, Console.In, output, Environment.GetEnvironmentVariable("AGENTGRID_BROWSER"), cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    /// <summary>Checks command shape before connecting.</summary>
    /// <param name="args">Command words.</param>
    /// <returns>Whether the command is valid.</returns>
    private static bool ValidArguments(string[] args) => args switch
    {
        ["status" or "inspect" or "type" or "screenshot"] => true,
        ["navigate", var address] => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo),
        ["click", var x, var y] => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out _) && int.TryParse(y, NumberStyles.None, CultureInfo.InvariantCulture, out _),
        _ => false,
    };

    /// <summary>Checks the capability without displaying any of it.</summary>
    /// <param name="credential">The supplied capability.</param>
    /// <returns>Whether it has the generated capability format.</returns>
    private static bool ValidCredential(string? credential) =>
        credential is { Length: CredentialLength } && credential[PipeLength] == '.' && Guid.TryParseExact(credential[..PipeLength], "N", out _)
        && credential.AsSpan(SecretOffset).IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_".AsSpan()) < 0;
}
