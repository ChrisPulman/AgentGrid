// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.Engine.Managed;

namespace AgentGrid.Tests;

/// <summary>Exercises isolated managed configuration source discovery.</summary>
internal sealed class ManagedSourcesTests
{
    /// <summary>The first forbidden document size.</summary>
    private const int OversizedBytes = 65_537;

    /// <summary>The complete number of configured layers.</summary>
    private const int LayerCount = 5;

    /// <summary>The owner-provisioned remote address file.</summary>
    private const string RemoteFile = "managed/remote.url";

    /// <summary>The isolated remote endpoint.</summary>
    private const string RemoteAddress = "https://example.test/settings";

    /// <summary>The repository worktree marker path.</summary>
    private const string GitMarker = "repo/.git";

    /// <summary>A malformed UTF-8 document.</summary>
    private static readonly byte[] _invalidUtf8 = [0xff];

    /// <summary>Available layers preserve explicit precedence and source labels.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ReadsLayersInOrder()
    {
        using var scope = new SourceScope();
        var project = Guid.NewGuid();
        scope.Write("managed/machine.json", "{}");
        scope.Write(RemoteFile, RemoteAddress);
        scope.Write("managed/user.json", "{}");
        scope.Write($"managed/local/{project:N}.json", "{}");
        scope.Write(GitMarker, "gitdir: elsewhere");
        scope.Write("repo/.agentgrid/settings.json", "{}");
        using var handler = new SourceHandler(HttpStatusCode.OK, "{}");
        using var client = handler.CreateClient();
        var result = await new ManagedSources(scope.Root, client).ReadAsync(project, Path.Combine(scope.Root, "repo"), CancellationToken.None);
        await Assert.That(result.Length).IsEqualTo(LayerCount);
        await Assert.That(result[0].Source).IsEqualTo("Machine");
        await Assert.That(result[1].Source).IsEqualTo("Remote");
        await Assert.That(result[1].Remote).IsTrue();
        await Assert.That(result[2].Source).IsEqualTo("User");
        await Assert.That(result[3].Source).IsEqualTo("Project");
        await Assert.That(result[4].Source).IsEqualTo("Local");
    }

    /// <summary>Project lookup stops at Git boundaries and accepts worktree markers.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task HonorsRepositoryBoundary()
    {
        using var scope = new SourceScope();
        scope.Write(".agentgrid/settings.json", "outside");
        scope.Write(GitMarker, "gitdir: ../worktree");
        _ = Directory.CreateDirectory(Path.Combine(scope.Root, "repo", "sub"));
        var sources = new ManagedSources(scope.Root);
        var folder = Path.Combine(scope.Root, "repo", "sub");
        await Assert.That((await sources.ReadAsync(Guid.NewGuid(), folder, CancellationToken.None)).Length).IsEqualTo(0);
        scope.Write("repo/.agentgrid/settings.json", "inside");
        var layers = await sources.ReadAsync(Guid.NewGuid(), folder, CancellationToken.None);
        await Assert.That(layers.Length).IsEqualTo(1);
        await Assert.That(layers[0].Json).IsEqualTo("inside");
        await Assert.That((await sources.ReadAsync(Guid.Empty, folder, CancellationToken.None)).Length).IsEqualTo(0);
    }

    /// <summary>Unsafe provisioned addresses cannot issue requests.</summary>
    /// <param name="address">The unsafe address.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments("http://example.test/settings")]
    [Arguments("https://name:secret@example.test/settings")]
    [Arguments("https://example.test/settings?secret=value")]
    [Arguments("https://example.test/settings#fragment")]
    [Arguments("")]
    internal async Task RejectsUnsafeRemoteAddresses(string address)
    {
        using var scope = new SourceScope();
        scope.Write(RemoteFile, address);
        await Assert.That(() => new ManagedSources(scope.Root).ReadAsync(Guid.Empty, string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Configured remote errors fail the whole read.</summary>
    /// <param name="status">The remote status code.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments(HttpStatusCode.Redirect)]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.InternalServerError)]
    internal async Task RejectsUnavailableRemote(HttpStatusCode status)
    {
        using var scope = new SourceScope();
        scope.Write(RemoteFile, RemoteAddress);
        using var handler = new SourceHandler(status, "{}");
        using var client = handler.CreateClient();
        await Assert.That(() => new ManagedSources(scope.Root, client).ReadAsync(Guid.Empty, string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Malformed UTF-8 and oversized local documents fail safely.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsInvalidAndOversizedDocuments()
    {
        using var scope = new SourceScope();
        scope.Write("managed/machine.json", "{}");
        var path = Path.Combine(scope.Root, "managed", "machine.json");
        await File.WriteAllBytesAsync(path, _invalidUtf8);
        var sources = new ManagedSources(scope.Root);
        await Assert.That(() => sources.ReadAsync(Guid.Empty, string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
        await File.WriteAllBytesAsync(path, new byte[OversizedBytes]);
        await Assert.That(() => sources.ReadAsync(Guid.Empty, string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Caller cancellation remains observable as cancellation.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task PreservesCancellation()
    {
        using var scope = new SourceScope();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(() => new ManagedSources(scope.Root).ReadAsync(Guid.Empty, string.Empty, cancellation.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Remote responses obey the same document bound as local sources.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsOversizedRemoteDocument()
    {
        using var scope = new SourceScope();
        scope.Write(RemoteFile, RemoteAddress);
        using var handler = new SourceHandler(HttpStatusCode.OK, new string('x', OversizedBytes));
        using var client = handler.CreateClient();
        await Assert.That(() => new ManagedSources(scope.Root, client).ReadAsync(Guid.Empty, string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>A malformed project settings entry fails instead of falling back to other layers.</summary>
    /// <param name="settingsDirectory">Whether the file itself is replaced by a directory.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task RejectsInvalidProjectEntries(bool settingsDirectory)
    {
        using var scope = new SourceScope();
        scope.Write(GitMarker, "gitdir: elsewhere");
        var folder = Path.Combine(scope.Root, "repo");
        if (settingsDirectory)
        {
            _ = Directory.CreateDirectory(Path.Combine(folder, ".agentgrid", "settings.json"));
        }
        else
        {
            scope.Write("repo/.agentgrid", "invalid directory");
        }

        await Assert.That(() => new ManagedSources(scope.Root).ReadAsync(Guid.NewGuid(), folder, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Network project paths are rejected before any network filesystem lookup.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsNetworkProjectPaths()
    {
        using var scope = new SourceScope();
        await Assert.That(() => new ManagedSources(scope.Root).ReadAsync(Guid.NewGuid(), "//example.invalid/share", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Provides an isolated filesystem fixture.</summary>
    private sealed class SourceScope : IDisposable
    {
        /// <summary>Gets the isolated fixture root.</summary>
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), $"AgentGridSources-{Guid.NewGuid():N}");

        /// <summary>Deletes the isolated fixture.</summary>
        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, true);
            }
        }

        /// <summary>Writes a fixture file, creating its parent.</summary>
        /// <param name="relative">The relative file path.</param>
        /// <param name="text">The file text.</param>
        internal void Write(string relative, string text)
        {
            var path = Path.Combine(Root, relative);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }

    /// <summary>Returns deterministic remote responses without network access.</summary>
    /// <param name="status">The response status.</param>
    /// <param name="body">The response body.</param>
    private sealed class SourceHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        /// <summary>Creates a client over this deterministic handler.</summary>
        /// <returns>The test client.</returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal HttpClient CreateClient() => new(this, false);

        /// <summary>Returns the configured response.</summary>
        /// <param name="request">The outgoing request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The response.</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body), RequestMessage = request });
    }
}
