// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text.Json;

namespace AgentGrid.Review;

/// <summary>Entrypoint for the opt-in review workflow on a dedicated runner.</summary>
internal static class Program
{
    /// <summary>Bounds the review so cancellation has time to reach the remote task.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(12);

    /// <summary>The runner contacts only the GitHub API, without automatic redirects.</summary>
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true }) { BaseAddress = new("https://api.github.com/") };

    /// <summary>Runs a review with the current workflow's repository token.</summary>
    /// <returns>Zero on success, non-zero on invalid configuration or an interrupted review.</returns>
    internal static async Task<int> Main()
    {
        try
        {
            using var stop = new CancellationTokenSource(Deadline);
            Console.CancelKeyPress += (_, args) =>
            {
                args.Cancel = true;
                stop.Cancel();
            };
            using var signal = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.Cancel();
            });
            await RunAsync(stop.Token).ConfigureAwait(false);
            return 0;
        }
        catch (Exception error) when (IsExpected(error))
        {
            await Console.Error.WriteLineAsync($"AgentGrid review stopped ({error.GetType().Name}). Check configuration, permissions, PR head and task status.").ConfigureAwait(false);
            return 1;
        }
    }

    /// <summary>Determines whether an error could contain private task or API data.</summary>
    /// <param name="error">The failure.</param>
    /// <returns>Whether to report the type only.</returns>
    private static bool IsExpected(Exception error) => error is InvalidOperationException or IOException or HttpRequestException or OperationCanceledException
        or JsonException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidDataException or FormatException;

    /// <summary>Gets a required workflow variable.</summary>
    /// <param name="name">Variable name.</param>
    /// <returns>Its value.</returns>
    /// <exception cref="InvalidOperationException">Configuration is incomplete.</exception>
    private static string Read(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value
        : throw new InvalidOperationException($"Set {name}.");

    /// <summary>Runs only against GitHub.com with automatic redirects disabled.</summary>
    /// <param name="token">Cancels remote operations.</param>
    /// <returns>The run.</returns>
    /// <exception cref="InvalidOperationException">The CLI path is relative.</exception>
    private static async Task RunAsync(CancellationToken token)
    {
        var target = ReviewTarget.Parse(Read);
        var executable = Read("REVIEW_CLIENT");
        if (!Path.IsPathFullyQualified(executable))
        {
            throw new InvalidOperationException("Use an absolute path to the task client.");
        }

        var grid = new GridReview(executable, Read("REVIEW_AGENT"), Read("REVIEW_FOLDER"), Read("AGENTGRID_TASK_CONFIG"));
        Client.DefaultRequestHeaders.Authorization = new("Bearer", Read("GITHUB_TOKEN"));
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("AgentGrid-Review/1.0");
        var review = new PullReview(target, Client);
        if (await review.RunAsync(grid.AskAsync, token).ConfigureAwait(false) is { } proposal)
        {
            await File.WriteAllTextAsync(Read("GITHUB_STEP_SUMMARY"), proposal, token).ConfigureAwait(false);
        }
    }
}
