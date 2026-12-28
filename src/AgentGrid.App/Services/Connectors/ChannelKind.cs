// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Connectors;

/// <summary>Independently authorized service accounts.</summary>
internal enum ChannelKind
{
    /// <summary>Slack connector.</summary>
    Slack = 0,

    /// <summary>Discord connector.</summary>
    Discord = 1,

    /// <summary>Telegram connector.</summary>
    Telegram = 2,

    /// <summary>GitHub connector.</summary>
    GitHub = 3,

    /// <summary>Linear connector.</summary>
    Linear = 4,

    /// <summary>Google connector.</summary>
    Google = 5,
}
