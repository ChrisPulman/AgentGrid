// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;

namespace AgentGrid.App.ViewModels;

/// <summary>Supplies per-purpose generator choices and persists only explicit changes.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates an isolated draft. The user reviews all source material before authorizing a request.</summary>
    /// <param name="purpose">Destination editor.</param>
    /// <param name="source">Text from that editor.</param>
    /// <returns>A new editable generation session.</returns>
    internal GenerationViewModel CreateGeneration(GenerationPurpose purpose, string source)
    {
        var key = purpose.ToString();
        var text = GenerationDraft.Source(purpose, Selected, source);
        return new(purpose, text, _settings.Generators?.GetValueOrDefault(key), target => StoreGenerator(key, target));
    }

    /// <summary>Applies only a reviewed title to the original conversation.</summary>
    /// <param name="thread">Original conversation.</param>
    /// <param name="title">Reviewed title.</param>
    internal void UseTitle(ThreadViewModel thread, string title)
    {
        if (Selected != thread)
        {
            return;
        }

        thread.Rename(title);
        SaveConversations();
    }

    /// <summary>Updates only the selected drafting purpose.</summary>
    /// <param name="key">Purpose identifier.</param>
    /// <param name="target">Reviewed metadata, or null for offline use.</param>
    private void StoreGenerator(string key, GenerationTarget? target)
    {
        var settings = new Dictionary<string, GenerationTarget>(_settings.Generators ?? []);
        if (target is null)
        {
            _ = settings.Remove(key);
        }
        else
        {
            settings[key] = target;
        }

        Change(known => known with { Generators = settings });
    }
}
