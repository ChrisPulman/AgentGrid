// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core;
using AgentGrid.Engine.Bundles;

namespace AgentGrid.Node;

/// <summary>Exposes local owner approval without modifying provider settings.</summary>
internal static class BundleCommand
{
    /// <summary>The exit code for invalid command arguments.</summary>
    private const int UsageError = 2;

    /// <summary>The local owner command syntax.</summary>
    private const string Help = """
        bundle review <file>
        bundle list <project>
        bundle install|update <project> <file> <approval>
        bundle disable|rollback <project> <id> <approval>
        """;

    /// <summary>Reviews or manages a bundle on this node.</summary>
    /// <param name="args">The operation and its explicit arguments.</param>
    /// <param name="output">Receives review details and results.</param>
    /// <param name="store">The node's owner storage, or null for the local CLI default.</param>
    /// <returns>Zero on success, or two for invalid arguments.</returns>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, BundleStore? store = null)
    {
        store ??= new(Path.Combine(AgentGridPaths.Node, "bundles"));
        switch (args)
        {
            case ["review", var file]:
            {
                var (bundle, digest) = BundleStore.Review(file);
                await ShowAsync(bundle, digest, output).ConfigureAwait(false);
                foreach (var (name, content) in bundle.Files)
                {
                    await output.WriteLineAsync($"File {Display(name)}\n{Display(content)}").ConfigureAwait(false);
                }

                return 0;
            }

            case ["list", var project]:
            {
                foreach (var (installed, state) in store.List(project))
                {
                    await ShowAsync(installed, state.Current, output).ConfigureAwait(false);
                    await output.WriteLineAsync($"Enabled {state.Enabled}\nPrevious approval {state.Previous}").ConfigureAwait(false);
                }

                return 0;
            }

            case ["install" or "update", var project, var file, var approval]:
            {
                store.Install(project, file, approval, update: args[0] == "update");
                await output.WriteLineAsync("Approved bundle enabled for this project on this node.").ConfigureAwait(false);
                return 0;
            }

            case ["disable" or "rollback", var project, var id, var approval]:
            {
                store.Change(project, id, approval, rollback: args[0] == "rollback");
                await output.WriteLineAsync("Approved bundle state changed.").ConfigureAwait(false);
                return 0;
            }

            default:
            {
                await output.WriteLineAsync(Help).ConfigureAwait(false);
                return UsageError;
            }
        }
    }

    /// <summary>Shows the metadata required before approval.</summary>
    /// <param name="bundle">The bundle.</param>
    /// <param name="digest">The approval digest.</param>
    /// <param name="output">Receives the review.</param>
    /// <returns>The write operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task ShowAsync(CapabilityBundle bundle, string digest, TextWriter output) =>
        output.WriteLineAsync($"""
            Bundle {Display(bundle.Id)}
            Origin {Display(bundle.Origin)}
            Version {Display(bundle.Version)}
            Required permission {bundle.Permission}
            Compatible agents local Claude Code with --plugin-dir support
            Approval {digest}
            """);

    /// <summary>Escapes control characters that could hide review content in a terminal.</summary>
    /// <param name="value">The author-supplied text.</param>
    /// <returns>Visible review text.</returns>
    private static string Display(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsControl(character) && character is not ('\n' or '\t'))
            {
                _ = text.Append("\\u").Append(((int)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                _ = text.Append(character);
            }
        }

        return text.ToString();
    }
}
