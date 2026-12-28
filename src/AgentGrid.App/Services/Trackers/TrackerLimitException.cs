// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>Marks a recoverable throttle for one tracker connection.</summary>
internal sealed class TrackerLimitException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="TrackerLimitException"/> class.</summary>
    public TrackerLimitException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TrackerLimitException"/> class.</summary>
    /// <param name="message">Reason.</param>
    public TrackerLimitException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TrackerLimitException"/> class.</summary>
    /// <param name="message">Reason.</param>
    /// <param name="innerException">Original error.</param>
    public TrackerLimitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TrackerLimitException"/> class.</summary>
    /// <param name="retry">Earliest retry time.</param>
    public TrackerLimitException(DateTimeOffset retry)
        : base($"Rate limit reached. Retry after {retry.ToLocalTime():T}.")
    {
        Retry = retry;
    }

    /// <summary>Gets the service deadline.</summary>
    internal DateTimeOffset Retry { get; }
}
