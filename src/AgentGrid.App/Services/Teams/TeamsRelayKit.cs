// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;

namespace AgentGrid.App.Services.Teams;

/// <summary>Exports a portable relay project without copying secrets from the Master.</summary>
internal static class TeamsRelayKit
{
    /// <summary>Resource prefix for the bundled relay files.</summary>
    private const string Prefix = "TeamsKit.";

    /// <summary>Builds a standalone project with public application identifiers only.</summary>
    /// <param name="app">Registered client ID.</param>
    /// <param name="tenant">Microsoft directory ID.</param>
    /// <returns>Compressed relay source and installation guidance.</returns>
    /// <exception cref="ArgumentException">An identifier is missing.</exception>
    internal static byte[] Build(Guid app, Guid tenant)
    {
        if (app == Guid.Empty || tenant == Guid.Empty)
        {
            throw new ArgumentException("Enter the application and tenant IDs to prepare the relay.");
        }

        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            var assembly = typeof(TeamsRelayKit).Assembly;
            foreach (var resource in assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                using var source = assembly.GetManifestResourceStream(resource)!;
                using var entry = zip.CreateEntry(resource[Prefix.Length..]).Open();
                source.CopyTo(entry);
            }

            using (var settings = new StreamWriter(zip.CreateEntry("appsettings.json").Open()))
            {
                settings.Write($$"""{"Teams":{"AppId":"{{app}}","TenantId":"{{tenant}}" } }""");
            }

            using var guide = new StreamWriter(zip.CreateEntry("README.txt").Open());
            guide.WriteLine("Build with dotnet publish -c Release using the .NET 11 SDK, or use the supplied Dockerfile.");
            guide.WriteLine("Configure Teams__AppSecret and Teams__MasterKey as runtime secrets in the host. Never include them in the image.");
            guide.WriteLine("Use one instance behind HTTPS. Forward Authorization and X-AgentGrid-Session. The container listens on port 8080.");
            guide.WriteLine("Return to AgentGrid, enter the public HTTPS root URL and select Check relay.");
        }

        return bytes.ToArray();
    }
}
