// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Plugins;
using AgentGrid.App.ViewModels;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises approval, persistence and recovery without the user's profile.</summary>
public sealed class PluginLifecycleTests
{
    /// <summary>Fixture path component.</summary>
    private const string InstallFolder = "installed";

    /// <summary>The reviewed package.</summary>
    private const string Original = """{"apiVersion":1,"id":"studio.guide","author":"studio","version":"1.0.0","name":"Guide","panel":"First"}""";

    /// <summary>A revision with a new capability.</summary>
    private const string Upgrade = """{"apiVersion":1,"id":"studio.guide","author":"studio","version":"2.0.0","name":"Guide","accent":"#306090"}""";

    /// <summary>The installed identifier.</summary>
    private const string Identity = "studio.guide";

    /// <summary>The local package file.</summary>
    private const string FileName = "agentgrid-plugin.json";

    /// <summary>Review is immutable and rollback requires the same consent as an upgrade.</summary>
    /// <returns>The lifecycle assertions.</returns>
    [Test]
    internal async Task ReviewUpgradeRollbackAndRevoke()
    {
        using var folder = new TestFolder();
        var store = new PluginStore(Path.Combine(folder.Path, InstallFolder));
        var file = Path.Combine(folder.Path, FileName);
        var changes = 0;
        using var model = new PluginsViewModel(store, () => changes++) { Location = folder.Path };
        await File.WriteAllTextAsync(file, Original);
        await model.ReviewAsync();
        await Assert.That(model.Review).Contains("panel").And.Contains("First");
        await Assert.That(store.Load()).IsEmpty();
        await File.WriteAllTextAsync(file, Upgrade);
        model.Activate();
        await Assert.That(store.Load()[Identity].Json).IsEqualTo(Original);
        await model.ReviewAsync();
        await Assert.That(model.Review).Contains("theme");
        model.Activate();
        await Assert.That(model.CanRollback).IsTrue();
        model.ReviewRollback();
        await Assert.That(store.Load()[Identity].Json).IsEqualTo(Upgrade);
        await Assert.That(model.Review).Contains("First");
        model.Activate();
        await Assert.That(store.Load()[Identity].Json).IsEqualTo(Original);
        model.Revoke();
        await Assert.That(store.Load()).IsEmpty();
        await Assert.That(model.CanActivate).IsFalse();
        const int expectedChanges = 4;
        await Assert.That(changes).IsEqualTo(expectedChanges);
    }

    /// <summary>Invalidating a pending review or a later failed read never grants permissions.</summary>
    /// <returns>The approval assertions.</returns>
    [Test]
    internal async Task RejectsChangedInputsAndIncompatibleUpgrades()
    {
        using var folder = new TestFolder();
        var store = new PluginStore(Path.Combine(folder.Path, InstallFolder));
        var file = Path.Combine(folder.Path, FileName);
        await File.WriteAllTextAsync(file, Original);
        using var model = new PluginsViewModel(store, static () => { }) { Location = file };
        await model.ReviewAsync();
        model.Location = folder.Path;
        model.Activate();
        await Assert.That(store.Load()).IsEmpty();
        await model.ReviewAsync();
        model.Activate();
        await File.WriteAllTextAsync(file, Upgrade.Replace("apiVersion\":1", "apiVersion\":9", StringComparison.Ordinal));
        await model.ReviewAsync();
        await Assert.That(model.CanActivate).IsFalse();
        await Assert.That(store.Load()[Identity].Json).IsEqualTo(Original);
        await Assert.That(() => store.Activate(new(Upgrade, "other", string.Empty))).Throws<InvalidDataException>();
        await Assert.That(() => store.Activate(new(Original, file, string.Empty))).Throws<InvalidDataException>();
        await Assert.That(store.Rollback(Identity)).IsNull();
    }

    /// <summary>Choosing a catalog identity discloses the destination without a fetch or an approval.</summary>
    /// <returns>The catalog selection and invalidation checks.</returns>
    [Test]
    internal async Task CatalogSelectionCannotApproveOrOutliveItsSource()
    {
        using var folder = new TestFolder();
        var store = new PluginStore(Path.Combine(folder.Path, InstallFolder));
        var path = Path.Combine(folder.Path, "catalog.json");
        const int catalog = 2;
        const int pinLength = 40;
        const int digestLength = 64;
        const string url = "https://example.com/guide.git";
        var json = $$"""[{"id":"{{Identity}}","author":"studio","url":"{{url}}","commit":"{{new string('1', pinLength)}}","sha256":"{{new string('2', digestLength)}}"}]""";
        await File.WriteAllTextAsync(path, json);
        using var model = new PluginsViewModel(store, static () => { }) { Mode = catalog, Location = path };
        await model.LoadCatalogAsync();
        await Assert.That(model.Entries).Contains(Identity);
        model.Entry = Identity;
        await Assert.That(model.CatalogSource).Contains(url);
        await Assert.That(model.CanActivate).IsFalse();
        model.Location = string.Empty;
        await Assert.That(model.Entries).IsEmpty();
        await Assert.That(model.Entry).IsNull();
        await model.ReviewAsync();
        await Assert.That(model.CanActivate).IsFalse();
        await Assert.That(store.Load()).IsEmpty();
    }

    /// <summary>Damaged records do not disable independent valid plugins.</summary>
    /// <returns>The isolation assertions.</returns>
    [Test]
    internal async Task IsolatesDamagedPackages()
    {
        using var folder = new TestFolder();
        var store = new PluginStore(folder.Path);
        store.Activate(new(Original, folder.Path, string.Empty));
        var corrupted = Directory.GetFiles(folder.Path)[0];
        await File.WriteAllTextAsync(corrupted, "{broken");
        const string other = "studio.sample";
        store.Activate(new(Original.Replace(Identity, other, StringComparison.Ordinal), folder.Path, string.Empty));
        await Assert.That(store.Load().ContainsKey(other)).IsTrue();
        await Assert.That(store.Failures).IsEqualTo(1);
        await Assert.That(store.Load().ContainsKey(Identity)).IsFalse();
    }
}
