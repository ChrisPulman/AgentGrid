// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Managed;

/// <summary>Combines ordered preferences, immutable restrictions and explicit owner locks.</summary>
internal sealed class ManagedRules
{
    /// <summary>Maximum allowed agent permission.</summary>
    internal const string Permission = "maxPermission";

    /// <summary>Default provider reasoning effort.</summary>
    internal const string Effort = "defaultEffort";

    /// <summary>Hosted job access.</summary>
    internal const string Cloud = "allowCloud";

    /// <summary>Project tools and instructions access.</summary>
    internal const string Tools = "allowSharedTools";

    /// <summary>Project credential requests.</summary>
    internal const string Secrets = "allowSecrets";

    /// <summary>Shared task memory access.</summary>
    internal const string Memory = "allowSharedMemory";

    /// <summary>Hosted memory export permission.</summary>
    internal const string Export = "allowCloudMemory";

    /// <summary>The default source when the owner supplies no managed overrides.</summary>
    private const string BuiltIn = "Default";

    /// <summary>The resolved settings in stable presentation order.</summary>
    private readonly Dictionary<string, ManagedSetting> _settings = [with(StringComparer.Ordinal)];

    /// <summary>Initializes a new instance of the <see cref="ManagedRules"/> class.</summary>
    internal ManagedRules()
    {
        Add(Permission, nameof(PermissionLevel.Full));
        Add(Effort, "provider");
        Add(Cloud, bool.TrueString);
        Add(Tools, bool.TrueString);
        Add(Secrets, bool.TrueString);
        Add(Memory, bool.TrueString);
        Add(Export, bool.TrueString);
    }

    /// <summary>Resolves all layers under the pre-existing node ceiling.</summary>
    /// <param name="layers">Documents ordered from machine to local.</param>
    /// <param name="ceiling">Independent node limit.</param>
    /// <param name="now">Validation time shared across all sources.</param>
    /// <returns>One complete effective snapshot.</returns>
    internal ManagedReport Resolve(ManagedLayer[] layers, PermissionLevel ceiling, DateTimeOffset now)
    {
        var sources = new List<string> { BuiltIn };
        foreach (var layer in layers)
        {
            var document = ManagedDocument.Parse(layer, now);
            sources.Add(layer.Source);
            foreach (var (name, value) in document.Values)
            {
                Merge(_settings[name], value, layer.Source, document.Locks.Contains(name));
            }
        }

        var permission = _settings[Permission];
        if (ceiling < Enum.Parse<PermissionLevel>(permission.Value))
        {
            const string limits = "Node limits";
            sources.Add(limits);
            _settings[Permission] = new(Permission, ceiling.ToString(), limits, true, $"The node limit is stricter than {permission.Source}.");
        }

        return new(true, "Settings verified on this node.", [.. _settings.Values], [.. sources]);
    }

    /// <summary>Checks whether the proposed capability exceeds an earlier limit.</summary>
    /// <param name="current">Current effective value.</param>
    /// <param name="next">Canonical new value.</param>
    /// <returns>Whether to retain the previous restriction.</returns>
    private static bool Relaxes(ManagedSetting current, string next) => current.Name switch
    {
        Permission => Enum.Parse<PermissionLevel>(next) > Enum.Parse<PermissionLevel>(current.Value),
        Effort => false,
        _ => current.Value == bool.FalseString && next == bool.TrueString,
    };

    /// <summary>Creates a built-in fallback.</summary>
    /// <param name="name">The key.</param>
    /// <param name="value">The value.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void Add(string name, string value) =>
        _settings.Add(name, new(name, value, BuiltIn, false, name == Effort ? "Applies when a run has no explicit effort." : "Existing node permissions and grants still apply."));

    /// <summary>Records the winning source and the reason for any ignored override.</summary>
    /// <param name="current">Current effective value.</param>
    /// <param name="next">Canonical new value.</param>
    /// <param name="source">The current layer.</param>
    /// <param name="locked">Whether the current layer locks this setting.</param>
    private void Merge(ManagedSetting current, string next, string source, bool locked)
    {
        if (current.Locked || Relaxes(current, next))
        {
            var reason = current.Locked ? "locked" : "more restrictive";
            _settings[current.Name] = current with { Detail = $"{current.Detail} {source} ignored because {current.Source} is {reason}." };
            return;
        }

        var detail = locked ? $"Locked by {source}." : $"Overrides {current.Source}.";
        _settings[current.Name] = new(current.Name, next, source, locked, detail);
    }
}
