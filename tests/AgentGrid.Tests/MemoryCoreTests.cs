// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Memory;

namespace AgentGrid.Tests;

/// <summary>Checks the task memory authority and sensitive-data boundary.</summary>
internal sealed class MemoryCoreTests
{
    /// <summary>Expected remember value.</summary>
    private const string RememberValue = "remember";

    /// <summary>Expected worker value.</summary>
    private const string WorkerValue = "worker";

    /// <summary>A query exceeding the server request limit.</summary>
    private const int ExcessiveQueryLength = 8001;

    /// <summary>Rejects credentials before any server can receive them.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    internal async Task RejectsSecretsWithoutStartingServer()
    {
        await using var core = new MemoryCore("missing-memory-executable", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        var result = await core.ExecuteAsync(RememberValue, "password=hunter2", "test", true, CancellationToken.None);
        await Assert.That(result).Contains("sensitive");
        await Assert.That(MemoryCore.ContainsSecret("Authorization: Bearer abcdef")).IsTrue();
        await Assert.That(MemoryCore.ContainsSecret("https://user:pass@example.com")).IsTrue();
        await Assert.That(MemoryCore.ContainsSecret("""{"password":"credential-value"}""")).IsTrue();
        await Assert.That(MemoryCore.ContainsSecret("The application uses composition over inheritance.")).IsFalse();
    }

    /// <summary>Allows only the fixed operation list and enforces write authority.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    internal async Task DeniesWritesAndArbitraryToolsWithoutStartingServer()
    {
        await using var core = new MemoryCore("missing-memory-executable", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        await Assert.That(await core.ExecuteAsync("clear", string.Empty, WorkerValue, false, CancellationToken.None)).Contains("permission");
        await Assert.That(await core.ExecuteAsync(RememberValue, "A durable fact", WorkerValue, false, CancellationToken.None)).Contains("permission");
        await Assert.That(await core.ExecuteAsync("delete_drawer", string.Empty, "master", true, CancellationToken.None)).Contains("Unsupported");
        await Assert.That(await core.ExecuteAsync("recall", new('a', ExcessiveQueryLength), WorkerValue, false, CancellationToken.None)).Contains("8000");
        await Assert.That(await core.ExecuteAsync(RememberValue, "A durable fact", string.Empty, true, CancellationToken.None)).Contains("provenance");
    }
}
