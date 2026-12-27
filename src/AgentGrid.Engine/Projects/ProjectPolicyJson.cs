// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.Engine.Projects;

/// <summary>Serializes owner policy without runtime reflection.</summary>
[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ProjectPolicy[]))]
[JsonSerializable(typeof(ProjectPolicy))]
internal sealed partial class ProjectPolicyJson : JsonSerializerContext;
