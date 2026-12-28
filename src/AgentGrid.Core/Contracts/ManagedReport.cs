// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Summarizes one host's policy decision without exposing file contents.</summary>
/// <param name="Success">Whether the policy loaded.</param>
/// <param name="Status">Safe status text.</param>
/// <param name="Settings">The effective policy.</param>
/// <param name="Sources">Applied sources in order.</param>
internal sealed record ManagedReport(bool Success, string Status, ManagedSetting[] Settings, string[] Sources);
