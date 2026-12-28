// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Managed;

/// <summary>Evaluates the same fresh policy for host inspection and run admission.</summary>
/// <param name="node">Private node directory.</param>
/// <param name="clock">Optional time provider for expiry tests.</param>
/// <param name="http">Optional isolated HTTP transport for tests.</param>
internal sealed class ManagedPolicy(string node, TimeProvider? clock = null, HttpClient? http = null)
{
    /// <summary>Reads the complete effective policy without returning documents or private paths.</summary>
    /// <param name="project">Project identity, or empty for machine-wide scope.</param>
    /// <param name="folder">Project checkout on this host.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>Validated settings or a safe failure with no partial values.</returns>
    internal async Task<ManagedReport> InspectAsync(Guid project, string folder, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var layers = await new ManagedSources(node, http).ReadAsync(project, folder, token).ConfigureAwait(false);
            return new ManagedRules().Resolve(layers, Ceiling(), (clock ?? TimeProvider.System).GetUtcNow());
        }
        catch (InvalidOperationException error)
        {
            return new(false, error.Message, [], []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
            or ArgumentException or NotSupportedException or HttpRequestException)
        {
            return new(false, "Settings could not be verified. Check the node and its configured policy sources.", [], []);
        }
    }

    /// <summary>Checks the requested capabilities before exposing tools or invoking a provider.</summary>
    /// <param name="request">Prepared request, with a concrete checkout.</param>
    /// <param name="cloud">Whether the provider runs off the grid.</param>
    /// <param name="token">Run lifetime.</param>
    /// <returns>The admitted request and tool gate.</returns>
    /// <exception cref="InvalidOperationException">The request or policy cannot be authorized.</exception>
    internal async Task<(RunRequest Request, bool Tools)> AuthorizeAsync(RunRequest request, bool cloud, CancellationToken token)
    {
        var project = request.ProjectId == Guid.Empty ? request.ToolProjectId : request.ProjectId;
        var report = await InspectAsync(project, request.WorkingDirectory, token).ConfigureAwait(false);
        if (!report.Success)
        {
            throw new InvalidOperationException(report.Status);
        }

        var settings = new Dictionary<string, ManagedSetting>(StringComparer.Ordinal);
        foreach (var item in report.Settings)
        {
            settings.Add(item.Name, item);
        }

        Check(request, cloud, settings);
        var effort = settings[ManagedRules.Effort];
        if (effort.Value != "provider" && (effort.Locked || request.Effort.Length == 0))
        {
            request = request with { Effort = effort.Value };
        }

        return (request, settings[ManagedRules.Tools].Value == bool.TrueString);
    }

    /// <summary>Rejects unsupported permission and feature requests.</summary>
    /// <param name="request">The prepared run.</param>
    /// <param name="cloud">External job mode.</param>
    /// <param name="settings">The validated policy snapshot.</param>
    private static void Check(RunRequest request, bool cloud, Dictionary<string, ManagedSetting> settings)
    {
        var limit = settings[ManagedRules.Permission];
        Require(limit, request.Permission > Enum.Parse<PermissionLevel>(limit.Value));
        Require(settings[ManagedRules.Cloud], cloud && settings[ManagedRules.Cloud].Value == bool.FalseString);
        Require(settings[ManagedRules.Memory], request.SharedMemory && settings[ManagedRules.Memory].Value == bool.FalseString);
        Require(settings[ManagedRules.Export], cloud && request.SharedMemory && request.AllowCloudMemory && settings[ManagedRules.Export].Value == bool.FalseString);
        Require(settings[ManagedRules.Secrets], settings[ManagedRules.Secrets].Value == bool.FalseString && SecretRequest.Read(request.Prompt).Length > 0);
    }

    /// <summary>Explains the exact setting that blocked a request.</summary>
    /// <param name="setting">The winning rule.</param>
    /// <param name="blocked">Whether it forbids the request.</param>
    /// <exception cref="InvalidOperationException">The run exceeds an effective limit.</exception>
    private static void Require(ManagedSetting setting, bool blocked)
    {
        if (blocked)
        {
            throw new InvalidOperationException($"Run blocked by {setting.Source} settings. {setting.Name} is {setting.Value}.");
        }
    }

    /// <summary>Reads the existing owner and Master ceilings independently of project preferences.</summary>
    /// <returns>The strictest node permission.</returns>
    private PermissionLevel Ceiling()
    {
        var store = new NodeStore(node);
        var owner = File.Exists(store.SettingsPath) ? store.LoadSettings().Limits : DefaultLimits.Create(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        return owner.Tighten(store.LoadMasterLimits() ?? owner).MaxPermission;
    }
}
