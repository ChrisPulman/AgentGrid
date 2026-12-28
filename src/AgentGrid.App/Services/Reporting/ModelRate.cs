// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>Explicit model prices in USD per million input, output, and cached input tokens.</summary>
/// <param name="Model">Exact provider model identifier.</param>
/// <param name="Input">Uncached input rate.</param>
/// <param name="Output">Output rate.</param>
/// <param name="Cached">Cached input rate.</param>
internal sealed record ModelRate(string Model, decimal Input, decimal Output, decimal Cached);
