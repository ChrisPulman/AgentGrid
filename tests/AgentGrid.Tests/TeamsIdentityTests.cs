// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Teams;

namespace AgentGrid.Tests;

/// <summary>Checks optional identity discovery without requiring Azure CLI or authentication.</summary>
internal sealed class TeamsIdentityTests
{
    /// <summary>The account operation selector.</summary>
    private const string Account = "account";

    /// <summary>The signed-in user operation.</summary>
    private const string SignedInUser = "signed-in-user";

    /// <summary>Only a complete valid tenant and user pair is returned.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadsCompletePair()
    {
        var tenant = Guid.NewGuid();
        var user = Guid.NewGuid();
        var result = await TeamsIdentity.ReadAsync((isUser, _) => Task.FromResult($"{(isUser ? user : tenant)}\n"), CancellationToken.None);
        await Assert.That(result.Tenant).IsEqualTo(tenant);
        await Assert.That(result.User).IsEqualTo(user);
    }

    /// <summary>Invalid, missing, and failing sessions produce no partial identity.</summary>
    /// <param name="invalidUser">Whether only the user response is invalid.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task RejectsPartialIdentity(bool invalidUser)
    {
        var result = await TeamsIdentity.ReadAsync((user, _) => Task.FromResult(user == invalidUser ? "not signed in" : Guid.NewGuid().ToString()), CancellationToken.None);
        await Assert.That(result.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(result.User).IsEqualTo(Guid.Empty);
        var failed = await TeamsIdentity.ReadAsync(static (_, _) => Task.FromException<string>(new IOException("private CLI error")), CancellationToken.None);
        await Assert.That(failed.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(failed.User).IsEqualTo(Guid.Empty);
    }

    /// <summary>Cancellation before lookup never starts a query.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancelledLookupIsUnavailable()
    {
        var calls = 0;
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var result = await TeamsIdentity.ReadAsync(
            (_, _) =>
            {
                calls++;
                return Task.FromResult(Guid.NewGuid().ToString());
            },
            cancellation.Token);
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(result.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(result.User).IsEqualTo(Guid.Empty);
    }

    /// <summary>Direct executables receive fixed read-only arguments without a shell.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DirectCommandsAreFixedAndNoninteractive()
    {
        var account = TeamsIdentity.CreateStart("/usr/bin/az", false);
        var user = TeamsIdentity.CreateStart("/usr/bin/az", true);
        await Assert.That(account.UseShellExecute).IsFalse();
        await Assert.That(account.RedirectStandardInput).IsTrue();
        await Assert.That(account.ArgumentList).Contains(Account);
        await Assert.That(account.ArgumentList).DoesNotContain("login");
        await Assert.That(user.ArgumentList).Contains(SignedInUser);
        await Assert.That(user.Environment["AZURE_EXTENSION_USE_DYNAMIC_INSTALL"]).IsEqualTo("no");
    }

    /// <summary>Windows batch wrappers use a fixed command in the resolved executable directory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WindowsWrapperUsesFixedQuotedCommand()
    {
        var executable = Path.Combine(Path.GetTempPath(), "Azure CLI", "az.cmd");
        var start = TeamsIdentity.CreateStart(executable, true);
        await Assert.That(start.FileName).EndsWith("cmd.exe");
        await Assert.That(start.WorkingDirectory).IsEqualTo(Path.GetDirectoryName(executable));
        await Assert.That(start.ArgumentList).Contains("/d");
        await Assert.That(start.ArgumentList).Contains("/s");
        await Assert.That(start.ArgumentList).Contains("/c");
        await Assert.That(start.ArgumentList).Contains(@".\az.cmd ad signed-in-user show --query id --output tsv --only-show-errors");
        await Assert.That(start.Arguments).IsEmpty();
        await Assert.That(start.CreateNoWindow).IsTrue();
    }
}
