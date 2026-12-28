// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>States why a run did not finish, so that an orchestrator knows what to do next.</summary>
internal enum RunFailure
{
    /// <summary>The run did not fail.</summary>
    None = 0,

    /// <summary>The agent reported a problem or stopped.</summary>
    Agent = 1,

    /// <summary>The agent's account has no usage left for now.</summary>
    UsageLimit = 2,

    /// <summary>The host was too busy to go on.</summary>
    HostCapacity = 3,

    /// <summary>The node could not be reached for too long.</summary>
    Unreachable = 4,

    /// <summary>The node does not allow the run.</summary>
    Refused = 5,

    /// <summary>The host has no disk space left.</summary>
    DiskFull = 6,

    /// <summary>A credential request cannot be retried or redirected to another provider.</summary>
    CredentialRefused = 7,
}
