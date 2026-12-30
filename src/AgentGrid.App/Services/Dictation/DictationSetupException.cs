// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Dictation;

/// <summary>Local speech recognition needs setup before the microphone can be opened.</summary>
internal sealed class DictationSetupException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="DictationSetupException"/> class.</summary>
    public DictationSetupException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DictationSetupException"/> class.</summary>
    /// <param name="message">The setup instructions.</param>
    public DictationSetupException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="DictationSetupException"/> class.</summary>
    /// <param name="message">The setup instructions.</param>
    /// <param name="innerException">The underlying failure.</param>
    public DictationSetupException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
