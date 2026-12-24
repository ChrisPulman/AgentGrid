// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Reads the host's load.</summary>
internal interface IHostSampler
{
    /// <summary>Takes a reading.</summary>
    /// <returns>The reading.</returns>
    HostSample Read();
}
