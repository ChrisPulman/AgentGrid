// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using ReactiveUI.Primitives;

namespace AgentGrid.Node;

/// <summary>Uses task memory through the authenticated master connection.</summary>
internal static class MemoryCommand
{
    /// <summary>The destructive operation and its confirmation text.</summary>
    private const string Clear = "clear";

    /// <summary>The text search operation.</summary>
    private const string Search = "search";

    /// <summary>The memory write operation.</summary>
    private const string Write = "write";

    /// <summary>The task scope option.</summary>
    private const string IdOption = "--id";

    /// <summary>The request text option.</summary>
    private const string TextOption = "--text";

    /// <summary>The destructive confirmation option.</summary>
    private const string ConfirmOption = "--confirm";

    /// <summary>The number of words in an option pair.</summary>
    private const int PairWords = 2;

    /// <summary>Validates memory options before connecting.</summary>
    /// <param name="args">The operation and option pairs.</param>
    /// <returns>The task, host operation and bounded text.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    internal static (Guid Id, string Operation, string Text) Parse(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("status" or Search or Write or Clear))
        {
            throw new ArgumentException("Use task memory status, search, write or clear with --id <uuid>.");
        }

        var values = ReadValues(args);
        var action = args[0];
        var text = values.GetValueOrDefault(TextOption, string.Empty);
        if (!Guid.TryParse(values.GetValueOrDefault(IdOption), out var id) || id == Guid.Empty
            || !IsValid(action, values, text))
        {
            throw new ArgumentException("Supply --id and --text for search/write; clear requires --confirm true.");
        }

        return (id, Operation(action), action == Clear ? Clear : text);
    }

    /// <summary>Runs a validated memory request.</summary>
    /// <param name="endpoint">The paired host.</param>
    /// <param name="id">The task scope.</param>
    /// <param name="operation">The host operation.</param>
    /// <param name="text">The request text.</param>
    /// <param name="output">Receives the answer.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="IOException">The selected host is unavailable or incompatible.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, Guid id, string operation, string text, TextWriter output, CancellationToken cancellationToken)
    {
        await using var link = new NodeLink(endpoint, new TaskObservation(id, null), TimeProvider.System);
        var ready = new TaskCompletionSource<LinkState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = link.Link.Subscribe(status =>
        {
            if (status.State is LinkState.Online or LinkState.Outdated or LinkState.Refused)
            {
                _ = ready.TrySetResult(status.State);
            }
        });
        link.Start();
        if (await ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false) != LinkState.Online)
        {
            throw new IOException("Check pairing and update the memory host.");
        }

        var answer = await HostCalls.MemoryAsync(link, id, operation, text, cancellationToken).ConfigureAwait(false);
        await TaskOutput.WriteAsync(output, new(id, "memory", answer), cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Maps a CLI verb to its wire operation.</summary>
    /// <param name="action">The validated CLI verb.</param>
    /// <returns>The internal operation.</returns>
    private static string Operation(string action) => action switch { Search => "recall", Write => "remember", _ => action };

    /// <summary>Reads unique memory option pairs.</summary>
    /// <param name="args">The operation and option pairs.</param>
    /// <returns>The supplied option values.</returns>
    /// <exception cref="ArgumentException">An option is invalid or repeated.</exception>
    private static Dictionary<string, string> ReadValues(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += PairWords)
        {
            if (index + 1 >= args.Length || args[index] is not (IdOption or TextOption or ConfirmOption)
                || !values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException("Memory options must be unique name and value pairs.");
            }
        }

        return values;
    }

    /// <summary>Checks the options required by a memory operation.</summary>
    /// <param name="action">The memory operation.</param>
    /// <param name="values">The supplied options.</param>
    /// <param name="text">The request text.</param>
    /// <returns>Whether the operation has exactly its required options.</returns>
    private static bool IsValid(string action, Dictionary<string, string> values, string text) => action switch
    {
        Search or Write => values.Count == PairWords && text.Length <= 8000 && !string.IsNullOrWhiteSpace(text),
        "status" => values.Count == 1,
        Clear => values.Count == PairWords && values.GetValueOrDefault(ConfirmOption) == "true",
        _ => false,
    };
}
