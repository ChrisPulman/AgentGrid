// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks lightweight accounts using the saved owner settings and real discovery path.</summary>
internal sealed class AccountProfileSetupTests
{
    /// <summary>Four profiles use different homes and remain disabled until selected by the user.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RegistersIndependentAccounts()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var model = new LocalAgentsViewModel(store, RegistrySample.LoadAsync);
        var homes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in new[] { AgentKind.Codex, AgentKind.Claude })
        {
            foreach (var label in new[] { "First", "Second" })
            {
                model.Kind = kind;
                model.CreateProfile = true;
                model.Program = Environment.ProcessPath;
                model.Cloud = "ignored";
                model.Home = folder.Path;
                model.Name = $"{label} {kind}";
                model.Add();
                await Assert.That(model.Message).IsEmpty();
            }
        }

        var settings = store.LoadSettings();
        var profiles = AgentLocator.FindAll(settings, []);
        const int count = 4;
        await Assert.That(profiles.Count).IsEqualTo(count);
        await Assert.That(AgentLocator.Find(settings, [])).IsEmpty();
        foreach (var profile in profiles)
        {
            await Assert.That(profile.IsAccountProfile).IsTrue();
            await Assert.That(profile.Cloud).IsEmpty();
            var home = profile.Environment[AgentProducts.GetHomeVariable(profile.Kind)];
            await Assert.That(Directory.Exists(home)).IsTrue();
            await Assert.That(home).IsNotEqualTo(folder.Path);
            await Assert.That(homes.Add(home)).IsTrue();
        }

        var entry = Array.Find([.. model.Items], static item => item.Name == "First Claude")!;
        await Assert.That(Advice.Read(entry.SignIn).Command).IsEqualTo($"agentgrid-node agent login {profiles[2].Id}");
        entry.IsEnabled = true;
        var enabled = AgentLocator.Find(store.LoadSettings(), []);
        await Assert.That(enabled.Count).IsEqualTo(1);
        await Assert.That(enabled[0].Name).IsEqualTo(entry.Name);
        entry.Remove();
        await Assert.That(Directory.Exists(entry.ProfileFolder)).IsTrue();
        await Assert.That(AgentLocator.Find(store.LoadSettings(), [])).IsEmpty();
    }

    /// <summary>A named profile cannot be replaced accidentally or inherited by a different product.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RejectsDuplicateAndResetsMode()
    {
        using var folder = new TestFolder();
        var model = new LocalAgentsViewModel(new(folder.Path), RegistrySample.LoadAsync) { CreateProfile = true };
        model.Program = Environment.ProcessPath;
        model.Name = "Second account";
        model.Add();
        model.Program = Environment.ProcessPath;
        model.Name = "second account";
        model.Add();
        await Assert.That(model.Message).Contains("cannot be used");
        model.Kind = AgentKind.Other;
        await Assert.That(model.CreateProfile).IsFalse();
        await Assert.That(model.CanCreateProfile).IsFalse();
    }
}
