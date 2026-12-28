// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.Engine.Credentials;

/// <summary>Resolves references configured by the trusted node owner, never by a workspace.</summary>
internal static partial class SecretResolver
{
    /// <summary>The maximum reference length.</summary>
    private const int MaximumReferenceLength = 2048;

    /// <summary>The maximum secret response length.</summary>
    private const int MaximumOutputLength = 131_072;

    /// <summary>The resolution deadline in seconds.</summary>
    private const int TimeoutSeconds = 30;

    /// <summary>The deliberately uninformative failure message.</summary>
    private const string FailureMessage = "The configured credential could not be resolved.";

    /// <summary>The invalid reference message without the reference value.</summary>
    private const string InvalidReferenceMessage = "The credential reference is invalid.";

    /// <summary>The operating system keychain source.</summary>
    private const string KeychainSource = "keychain";

    /// <summary>The AWS Secrets Manager source.</summary>
    private const string AwsSource = "aws";

    /// <summary>The 1Password source.</summary>
    private const string OpSource = "op";

    /// <summary>Resolves a trusted node-owner reference without logging credentials or provider output.</summary>
    /// <param name="source">The keychain, aws, or op provider.</param>
    /// <param name="reference">A keychain target, AWS secret name/ARN, or op://vault/item/field reference.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The nonempty resolved secret.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string> ResolveAsync(string source, string reference, CancellationToken token) =>
        ResolveAsync(source, reference, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RunAsync, ReadWindowsCredential, token);

    /// <summary>Resolves through isolated provider seams so tests never access real credentials.</summary>
    /// <param name="source">The provider.</param>
    /// <param name="reference">The trusted reference.</param>
    /// <param name="windows">Whether to select the Windows keychain.</param>
    /// <param name="macOS">Whether to select the macOS keychain.</param>
    /// <param name="run">The bounded process runner.</param>
    /// <param name="readWindows">The Windows credential reader.</param>
    /// <param name="token">The caller cancellation token.</param>
    /// <returns>The resolved secret.</returns>
    /// <exception cref="InvalidOperationException">The credential request cannot be resolved.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled resolution.</exception>
    internal static async Task<string> ResolveAsync(
        string source,
        string reference,
        bool windows,
        bool macOS,
        Func<ProcessStartInfo, CancellationToken, Task<string>> run,
        Func<string, string> readWindows,
        CancellationToken token)
    {
        ValidateReference(source, reference);
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        try
        {
            var value = source == KeychainSource && windows
                ? readWindows(reference)
                : await run(CreateStartInfo(source, reference, windows, macOS), deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return ValidateSecret(DecodeValue(source, value, macOS));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (Exception)
        {
            // Neither provider exceptions nor stderr are safe to attach as an inner exception.
            throw new InvalidOperationException(FailureMessage);
        }
    }

    /// <summary>Builds an argument-list invocation without a shell or workspace working directory.</summary>
    /// <param name="source">The provider.</param>
    /// <param name="reference">The reference.</param>
    /// <param name="windows">Whether this is Windows.</param>
    /// <param name="macOS">Whether this is macOS.</param>
    /// <returns>The process start information.</returns>
    internal static ProcessStartInfo CreateStartInfo(string source, string reference, bool windows, bool macOS)
    {
        ValidateReference(source, reference);
        var executable = source switch
        {
            AwsSource => "aws",
            OpSource => "op",
            _ => macOS ? "security" : "secret-tool",
        };
        var start = new ProcessStartInfo
        {
            FileName = FindExecutable(executable, windows),
            WorkingDirectory = windows ? Environment.GetFolderPath(Environment.SpecialFolder.System) : "/",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        AddArguments(start, source, reference, macOS);
        start.Environment["AWS_PAGER"] = string.Empty;
        start.Environment["AWS_CLI_AUTO_PROMPT"] = "off";
        return start;
    }

    /// <summary>Checks the bounded, option-safe reference grammar.</summary>
    /// <param name="source">The provider.</param>
    /// <param name="reference">The reference.</param>
    /// <exception cref="ArgumentException">The credential request cannot be resolved.</exception>
    private static void ValidateReference(string source, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > MaximumReferenceLength || reference[0] == '-')
        {
            throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
        }

        foreach (var character in reference)
        {
            if (char.IsControl(character))
            {
                throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
            }
        }

        switch (source)
        {
            case KeychainSource:
                break;
            case AwsSource:
            {
                ValidateAwsReference(reference);
                break;
            }

            case OpSource:
            {
                ValidateOpReference(reference);
                break;
            }

            default:
                throw new ArgumentException("The credential source is unsupported.", nameof(source));
        }
    }

    /// <summary>Checks AWS names and ARNs without accepting URL or option syntax.</summary>
    /// <param name="reference">The AWS secret identifier.</param>
    /// <exception cref="ArgumentException">The credential request cannot be resolved.</exception>
    private static void ValidateAwsReference(string reference)
    {
        if (reference.Contains(':', StringComparison.Ordinal))
        {
            ValidateAwsArn(reference);
        }

        foreach (var character in reference)
        {
            if (!char.IsAsciiLetterOrDigit(character) && !"/_+=.@-:".Contains(character, StringComparison.Ordinal))
            {
                throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
            }
        }
    }

    /// <summary>Rejects parameter-file URLs and malformed AWS secret ARNs.</summary>
    /// <param name="reference">The ARN.</param>
    /// <exception cref="ArgumentException">The credential request cannot be resolved.</exception>
    private static void ValidateAwsArn(string reference)
    {
        var parts = reference.Split(':');
        if (parts is not ["arn", var partition, "secretsmanager", var region, var account, "secret", var name]
            || !partition.StartsWith("aws", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(region)
            || string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
        }
    }

    /// <summary>Checks a 1Password field reference, including an optional section.</summary>
    /// <param name="reference">The secret reference.</param>
    /// <exception cref="ArgumentException">The credential request cannot be resolved.</exception>
    private static void ValidateOpReference(string reference)
    {
        const string Prefix = "op://";
        const int MinimumParts = 3;
        const int MaximumParts = 4;
        if (!reference.StartsWith(Prefix, StringComparison.Ordinal) || reference.Contains('?', StringComparison.Ordinal))
        {
            throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
        }

        var parts = reference[Prefix.Length..].Split('/');
        if (parts.Length is < MinimumParts or > MaximumParts)
        {
            throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
        }

        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part) || part[0] == '-')
            {
                throw new ArgumentException(InvalidReferenceMessage, nameof(reference));
            }
        }
    }

    /// <summary>Finds a CLI only in installation directories owned by the node administrator.</summary>
    /// <param name="name">The command name.</param>
    /// <param name="windows">Whether this is Windows.</param>
    /// <returns>An absolute installed command path.</returns>
    private static string FindExecutable(string name, bool windows)
    {
        if (windows)
        {
            var installation = name == "aws" ? "Amazon/AWSCLIV2" : "1Password CLI";
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), installation, $"{name}.exe");
        }

        string[] directories = ["/usr/bin", "/usr/local/bin", "/opt/homebrew/bin", "/opt/aws-cli/v2/current/bin"];
        foreach (var directory in directories)
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return Path.Combine("/usr/bin", name);
    }

    /// <summary>Adds provider arguments separately, preserving spaces as data.</summary>
    /// <param name="start">The process information.</param>
    /// <param name="source">The provider.</param>
    /// <param name="reference">The reference.</param>
    /// <param name="macOS">Whether this is macOS.</param>
    private static void AddArguments(ProcessStartInfo start, string source, string reference, bool macOS)
    {
        string[] arguments = source switch
        {
            AwsSource => ["secretsmanager", "get-secret-value", "--secret-id", reference, "--query", "SecretString", "--output", "json", "--no-cli-pager", "--no-cli-auto-prompt"],
            OpSource => ["read", "--no-newline", reference],
            _ => macOS ? ["find-generic-password", "-s", reference, "-w"] : ["lookup", "service", reference],
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
    }

    /// <summary>Removes provider framing while preserving whitespace inside the stored value.</summary>
    /// <param name="source">The provider.</param>
    /// <param name="value">The provider output.</param>
    /// <param name="macOS">Whether this is macOS.</param>
    /// <returns>The unframed secret.</returns>
    private static string DecodeValue(string source, string value, bool macOS)
    {
        if (source == AwsSource)
        {
            return DecodeAws(value);
        }

        return source == KeychainSource && macOS && value.EndsWith('\n') ? value[..^1] : value;
    }

    /// <summary>Decodes only AWS SecretString responses, rejecting null and binary secrets.</summary>
    /// <param name="response">The CLI JSON response.</param>
    /// <returns>The string value.</returns>
    /// <exception cref="InvalidOperationException">The credential request cannot be resolved.</exception>
    private static string DecodeAws(string response)
    {
        using var document = JsonDocument.Parse(response);
        return document.RootElement.GetString() ?? throw new InvalidOperationException(FailureMessage);
    }

    /// <summary>Rejects empty or oversized secrets without trimming their significant whitespace.</summary>
    /// <param name="value">The provider value.</param>
    /// <returns>The validated value.</returns>
    /// <exception cref="InvalidOperationException">The credential request cannot be resolved.</exception>
    private static string ValidateSecret(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumOutputLength)
        {
            throw new InvalidOperationException(FailureMessage);
        }

        return value;
    }
}
