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

    /// <summary>Reads how much room the drive of a folder has.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The size of the drive and what is free, or zeros when that cannot be read, as for a folder in the network.</returns>
    (long Total, long Free) ReadDisk(string folder)
    {
        try
        {
            var drive = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder);
            return (drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return default;
        }
    }
}
