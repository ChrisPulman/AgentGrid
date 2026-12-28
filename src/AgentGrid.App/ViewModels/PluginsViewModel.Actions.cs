// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Plugins;

namespace AgentGrid.App.ViewModels;

/// <summary>Reads bounded package inputs and applies reviewed changes.</summary>
internal sealed partial class PluginsViewModel
{
    /// <summary>Largest accepted input file.</summary>
    private const int MaximumBytes = 262_144;

    /// <summary>Reads a trusted team index without contacting any repository.</summary>
    /// <returns>The catalog operation.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task LoadCatalogAsync() => InspectAsync(true);

    /// <summary>Prepares a specific revision for permission review.</summary>
    /// <returns>The review operation.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task ReviewAsync() => InspectAsync(false);

    /// <summary>Persists only the frozen snapshot shown for review.</summary>
    internal void Activate()
    {
        if (_pending is { } package)
        {
            Apply(() => _store.Activate(package), package.Manifest.Id, "Activated");
        }
    }

    /// <summary>Removes both the active and retained versions.</summary>
    internal void Revoke()
    {
        if (Current is { } package)
        {
            Apply(() => _store.Revoke(package.Manifest.Id), null, "Revoked");
        }
    }

    /// <summary>Requires a fresh review even when returning to a known version.</summary>
    internal void ReviewRollback()
    {
        Pending(null);
        if (Current is not { } package)
        {
            return;
        }

        try
        {
            Pending(_store.Rollback(package.Manifest.Id));
            Status = CanActivate ? "Check the previous version and its permissions before restoring it." : "No rollback version available.";
        }
        catch (Exception error) when (PluginStore.IsFailure(error))
        {
            Status = "The previous snapshot cannot be verified.";
        }
    }

    /// <summary>Reads a bounded local manifest or private index.</summary>
    /// <param name="path">The selected file.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>Strict UTF-8 text.</returns>
    /// <exception cref="InvalidDataException">An absolute path is required and file size is bounded.</exception>
    private static async Task<string> LocalAsync(string path, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            throw new InvalidDataException("Choose an absolute file path.");
        }

        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
        if (file.Length > MaximumBytes)
        {
            throw new InvalidDataException("The selected file is too large.");
        }

        var bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, token);
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    /// <summary>Resolves a directory to its package file.</summary>
    /// <param name="path">The selected path.</param>
    /// <returns>The manifest location.</returns>
    private static string LocalPath(string path) => Directory.Exists(path) ? Path.Combine(path, "agentgrid-plugin.json") : path;

    /// <summary>Obtains and validates a single plugin.</summary>
    /// <param name="token">Stops the read.</param>
    /// <returns>An immutable package.</returns>
    /// <exception cref="InvalidDataException">A catalog entry is missing.</exception>
    private async Task<PluginPackage> ReadAsync(CancellationToken token)
    {
        var path = Location.Trim();
        if (IsLocal)
        {
            var source = LocalPath(path);
            return new(await LocalAsync(source, token), Path.GetFullPath(source), string.Empty);
        }

        PluginCatalog? record = null;
        if (IsCatalog && !_catalog.TryGetValue(Entry ?? string.Empty, out record))
        {
            throw new InvalidDataException("Load a catalog and choose an entry.");
        }

        var url = record?.Url ?? path;
        var commit = record?.Commit ?? Commit.Trim();
        var json = await PluginGit.ReadAsync(url, commit, token);
        var package = new PluginPackage(json, url, commit);
        record?.Verify(json, package.Manifest);
        return package;
    }

    /// <summary>Handles source errors without altering the active contributions.</summary>
    /// <param name="catalog">Whether to inspect the index alone.</param>
    /// <returns>The inspection operation.</returns>
    private async Task InspectAsync(bool catalog)
    {
        if (Busy || _closed)
        {
            return;
        }

        Busy = true;
        Pending(null);
        Status = "Checking source…";
        try
        {
            var token = _ending.Token;
            if (catalog)
            {
                ClearEntries();
                var entries = PluginCatalog.Parse(await LocalAsync(Location.Trim(), token));
                foreach (var entry in entries)
                {
                    _catalog.Add(entry.Id, entry);
                }

                Entries = [.. _catalog.Keys];
                Status = $"Loaded {entries.Length} catalog entries. Select a plugin to review.";
            }
            else
            {
                var package = await ReadAsync(token);
                token.ThrowIfCancellationRequested();
                Pending(package);
                Status = IsCatalog ? "Catalog identity and digest verified. Check permissions." : "Verify the declared publisher and permissions before activation.";
            }
        }
        catch (Exception error) when (PluginStore.IsFailure(error) || error is OperationCanceledException)
        {
            Status = error is InvalidDataException ? error.Message : "Could not read the source. Check the path, pinned revision and access.";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Applies one installation change and refreshes live views.</summary>
    /// <param name="change">The store operation.</param>
    /// <param name="id">The identifier to select after activation.</param>
    /// <param name="result">The successful operation.</param>
    private void Apply(Action change, string? id, string result)
    {
        if (_closed || Busy)
        {
            return;
        }

        try
        {
            change();
            Pending(null);
            Selected = null;
            _active = _store.Load();
            Installed = [.. _active.Keys];
            Selected = id;
            _refresh();
            Status = $"{result}. {Installed.Length} active.";
        }
        catch (Exception error) when (PluginStore.IsFailure(error))
        {
            Status = error is InvalidDataException ? error.Message : "Could not update plugins. Check the Master profile and retry.";
        }
    }
}
