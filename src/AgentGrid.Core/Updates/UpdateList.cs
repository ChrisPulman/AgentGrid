// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Lists the files of a version for every platform.</summary>
/// <param name="Product">The name of the product, because the same certificate signs other programs as well.</param>
/// <param name="Version">The version.</param>
/// <param name="Protocol">The protocol version that its nodes and masters speak.</param>
/// <param name="Files">The files.</param>
internal sealed record UpdateList(string Product, string Version, int Protocol, UpdateFile[] Files);
