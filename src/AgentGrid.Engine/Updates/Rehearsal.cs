// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Updates;

/// <summary>Starts a new version next to the running one, so that a broken one never takes its place.</summary>
internal static class Rehearsal
{
    /// <summary>The command that both programs know.</summary>
    internal const string Command = "rehearse";

    /// <summary>How long the new version may take. A busy computer or a virus scanner can slow the first start down a lot.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(3);

    /// <summary>Tries the programs in a folder.</summary>
    /// <param name="folder">The folder with the new version.</param>
    /// <param name="home">The node's folder.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>What is wrong, or an empty string.</returns>
    internal static async Task<string> RunAsync(string folder, string home, CancellationToken cancellationToken)
    {
        // The new version sees the settings of the owner, but no agents, no secrets and no tasks.
        var place = Path.Combine(home, "update", "rehearsal");
        Clear(place);
        PrivateFile.CreateFolder(place);
        File.Copy(new NodeStore(home).SettingsPath, new NodeStore(place).SettingsPath);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_patience);
        try
        {
            var problem = await StartAsync(Path.Combine(folder, ProgramFolder.NodeName), [Command, place], limit.Token).ConfigureAwait(false);
            var app = Path.Combine(folder, ProgramFolder.AppName);
            return problem.Length == 0 && File.Exists(app) ? await StartAsync(app, [Command], limit.Token).ConfigureAwait(false) : problem;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "The new version did not get ready in time.";
        }
        finally
        {
            Clear(place);
        }
    }

    /// <summary>Runs a node without agents on a copy of the settings and connects to it once. The new version does this when the old one asks for it.</summary>
    /// <param name="folder">The folder with the copy.</param>
    /// <returns>Zero when everything works.</returns>
    /// <exception cref="InvalidOperationException">Another program uses the folder.</exception>
    internal static async Task<int> ServeAsync(string folder)
    {
        var store = new NodeStore(folder);
        store.SaveSettings(store.LoadSettings() with { Address = NodeSettings.LoopbackAddress, Port = 0, Updates = UpdateChoice.Never });
        await using var host = NodeHost.TryStart(folder, []) ?? throw new InvalidOperationException("The folder is in use.");
        using var limit = new CancellationTokenSource(_patience);
        await using var link = await NodeConnector.ConnectAsync(host.Endpoint, Guid.NewGuid(), limit.Token).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Deletes a folder.</summary>
    /// <param name="folder">The folder.</param>
    private static void Clear(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Starts a program and waits for its end.</summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="cancellationToken">Stops the program.</param>
    /// <returns>What is wrong, or an empty string.</returns>
    private static async Task<string> StartAsync(string program, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            var result = await Persistence.RunAsync(
                () => ToolProcess.RunAsync(new(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true }, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            return result.IsSuccess ? string.Empty : $"The new version does not work on this computer: {Describe(result)}";
        }
        catch (Win32Exception exception)
        {
            return $"The new version does not start on this computer: {exception.Message}";
        }
    }

    /// <summary>Finds the words that say most about how a program ended.</summary>
    /// <param name="result">How it ended.</param>
    /// <returns>The words.</returns>
    private static string Describe(GitResult result)
    {
        const int MaxLength = 300;
        var text = (result.Output + result.Problem).Trim();
        return text.Length > 0 ? text[..Math.Min(text.Length, MaxLength)] : $"it ended with code {result.Code}.";
    }
}
