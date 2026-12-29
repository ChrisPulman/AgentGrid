// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Teams;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies explicit Teams grant drafting without opening a relay connection.</summary>
[NotInParallel]
internal sealed class TeamsUiTests
{
    /// <summary>Verifies explicit session access behavior.</summary>
    /// <returns>The completed test.</returns>
    [Test]
    internal async Task GrantsRequireIdentityProjectAndPermission()
    {
        using var model = new TeamsViewModel(new Host());
        model.AddGrant();
        await Assert.That(model.Grants.Count).IsEqualTo(0);
        model.User = Guid.NewGuid().ToString();
        model.Project = model.Projects[0];
        model.Channels = true;
        model.AddGrant();
        await Assert.That(model.Grants.Count).IsEqualTo(0);
        model.Start = true;
        model.AddGrant();
        await Assert.That(model.Grants.Count).IsEqualTo(1);
    }

    /// <summary>Verifies explicit session access behavior.</summary>
    /// <returns>The completed test.</returns>
    [Test]
    internal async Task GrantUpdatesReplaceSameUserProjectAndPreserveOtherPeople()
    {
        using var model = new TeamsViewModel(new Host());
        model.User = Guid.NewGuid().ToString();
        model.Project = model.Projects[0];
        model.Start = true;
        model.AddGrant();
        model.Results = true;
        model.AddGrant();
        await Assert.That(model.Grants.Count).IsEqualTo(1);
        await Assert.That(model.Grants[0].Grant.Results).IsTrue();
        model.User = Guid.NewGuid().ToString();
        model.AddGrant();
        const int both = 2;
        await Assert.That(model.Grants.Count).IsEqualTo(both);
        model.RemoveGrant(model.Grants[0]);
        await Assert.That(model.Grants.Count).IsEqualTo(1);
    }

    /// <summary>Verifies explicit session access behavior.</summary>
    /// <returns>The completed test.</returns>
    [Test]
    internal async Task DisconnectClearsCredentialAndDefaultsDenyPermissions()
    {
        using var model = new TeamsViewModel(new Host());
        await Assert.That(model.Start || model.Steer || model.Approve || model.Results || model.Memory || model.Channels).IsFalse();
        model.Key = "session-only credential";
        model.Disconnect();
        await Assert.That(model.Key).IsEqualTo(string.Empty);
        await Assert.That(model.Connected).IsFalse();
    }

    /// <summary>Preparation never silently replaces credentials or grants access.</summary>
    /// <returns>The completed test.</returns>
    [Test]
    internal async Task PreparesInstallationWithoutConnecting()
    {
        using var model = new TeamsViewModel(new Host());
        model.GenerateKey();
        var credential = model.Key;
        const int expectedLength = 64;
        await Assert.That(credential.Length).IsEqualTo(expectedLength);
        model.GenerateKey();
        await Assert.That(model.Key).IsEqualTo(credential);
        var tenant = Guid.NewGuid();
        var user = Guid.NewGuid();
        model.SetIdentity(tenant, user);
        await Assert.That(model.User).IsEqualTo(user.ToString());
        await Assert.That(() => model.SetIdentity(Guid.NewGuid(), Guid.NewGuid())).Throws<ArgumentException>();
        await Assert.That(model.Tenant).IsEqualTo(tenant.ToString());
        model.Url = "http://relay.example";
        await model.DiscoverAsync(false);
        await Assert.That(model.Status).Contains("HTTPS");
        await Assert.That(model.Ready).IsTrue();
        await Assert.That(model.Connected).IsFalse();
        await Assert.That(model.Grants.Count).IsEqualTo(0);
    }

    /// <summary>Renders setup and a reviewed grant without contacting a relay.</summary>
    /// <returns>The rendered dialog test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RendersGuidedSetup() => HeadlessApp.RunAsync(static async () =>
    {
        using var model = new TeamsViewModel(new Host());
        model.User = Guid.NewGuid().ToString();
        model.Project = model.Projects[0];
        model.Start = true;
        model.AddGrant();
        var window = new TeamsWindow(model);
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "teams-setup");
            window.Installation.IsExpanded = true;
            await Pictures.SaveAsync(window, "teams-installation");
            await Assert.That(window.Title).IsEqualTo("Microsoft Teams setup");
            await Assert.That(model.Grants.Count).IsEqualTo(1);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Isolates grant editing from remote operations.</summary>
    private sealed class Host : ITeamsHost
    {
        /// <summary>Available project.</summary>
        private readonly TeamsProject _project = new(Guid.NewGuid(), "Example");

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public TeamsProject[] Projects() => [_project];

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Guid Start(Guid project, string prompt, bool memory, Guid previous) => Guid.NewGuid();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public TeamsProgress? Inspect(Guid task) => null;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Steer(Guid task, int lane, string message) => false;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Decide(Guid task, string approvalId, bool allow) => false;
    }
}
