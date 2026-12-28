// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Tests.Fakes;

/// <summary>Temporary project for an asynchronous document preview test.</summary>
internal sealed class PreviewFolder : IAsyncDisposable
{
    /// <summary>The scoped fixture.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Gets the local root.</summary>
    public string Path => _folder.Path;

    /// <summary>Allows Windows to release transient directory handles after a project shuts down.</summary>
    /// <returns>The completed removal. Persistent locks still fail the test.</returns>
    public async ValueTask DisposeAsync()
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int retryLimit = 10;
        const int delayMilliseconds = 100;
        var retries = 0;
        while (true)
        {
            try
            {
                _folder.Dispose();
                return;
            }
            catch (IOException error) when (OperatingSystem.IsWindows() && error.HResult == sharingViolation && retries < retryLimit)
            {
                retries++;
                await Task.Delay(delayMilliseconds).ConfigureAwait(false);
            }
        }
    }
}
