// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises remote node consent, recovery and paired-host actions in the Master window.</summary>
internal sealed class RemoteMasterTests
{
    /// <summary>The isolated SSH alias.</summary>
    private const string Profile = "build-server";

    /// <summary>Changing the reviewed target revokes consent and successful creation runs once.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewedTarget() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var calls = new List<string>();
        using var model = new RemoteViewModel(
            (wsl, name, binary, token) =>
            {
                calls.Add(name);
                return Task.CompletedTask;
            },
            static (_, _) => Task.CompletedTask,
            static () => [],
            static _ => Task.FromResult<string[]>([]),
            static () => [Profile]);
        var window = new RemoteWindow(model);
        window.Show();
        try
        {
            model.Kind = 1;
            await model.DiscoverAsync();
            await Assert.That(model.Choices).HasSingleItem();
            model.Name = Profile;
            await model.ConnectAsync();
            await Assert.That(calls).IsEmpty();
            model.Consent = true;
            await Assert.That(model.CanConnect).IsTrue();
            model.Name = "another-server";
            await Assert.That(model.Consent).IsFalse();
            model.Name = Profile;
            model.Binary = "relative-executable";
            model.Consent = true;
            await Assert.That(model.CanConnect).IsFalse();
            model.Binary = string.Empty;
            await Assert.That(model.Consent).IsFalse();
            model.Consent = true;
            await Pictures.SaveAsync(window, "remote-connect");
            await model.ConnectAsync();
            await Assert.That(calls).HasSingleItem();
            await Assert.That(calls[0]).IsEqualTo(Profile);
            await Assert.That(model.Consent).IsFalse();
            await Assert.That(model.Status).Contains("paired");
            await Assert.That(window.FindControl<Button>("RemoteConnect")!.IsEnabled).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A failed connection and a cancelled retry both restore usable controls.</summary>
    /// <returns>The recovery checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailureCancellationAndRetry() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var attempts = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new RemoteViewModel(
            async (_, _, _, token) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    throw new IOException("The remote host key could not be verified.");
                }

                if (attempts == 1 + 1)
                {
                    started.SetResult();
                    await Task.Delay(Timeout.Infinite, token);
                }
            },
            static (_, _) => Task.CompletedTask,
            static () => [],
            static _ => Task.FromResult<string[]>([]),
            static () => []);
        var window = new RemoteWindow(model);
        window.Show();
        try
        {
            model.Kind = 1;
            model.Name = Profile;
            model.Consent = true;
            await model.ConnectAsync();
            await Assert.That(model.Status).Contains("host key");
            await Assert.That(model.CanEdit).IsTrue();
            await Pictures.SaveAsync(window, "remote-error");
            model.Consent = true;
            var pending = model.ConnectAsync();
            await started.Task;
            await Assert.That(model.Busy).IsTrue();
            await Assert.That(model.CanEdit).IsFalse();
            model.Cancel();
            await pending;
            await Assert.That(model.Status).Contains("Cancelled");
            await Assert.That(model.Busy).IsFalse();
            await Assert.That(model.Consent).IsFalse();
            model.Consent = true;
            await model.ConnectAsync();
            await Assert.That(attempts).IsEqualTo(1 + 1 + 1);
            await Assert.That(model.Status).Contains("paired");
            window.FindControl<TabControl>("RemoteTabs")!.SelectedIndex = 1;
            await Pictures.SaveAsync(window, "remote-empty");
            await Assert.That(model.HasHosts).IsFalse();
            await Assert.That(model.CanReconnect).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Reconnect preserves the selected paired host and receives its exact identity.</summary>
    /// <returns>The paired list checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReconnectSelectedHost() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts.Count > 0 && main.Hosts[0].IsOnline);
        var received = Guid.Empty;
        using var model = new RemoteViewModel(
            static (_, _, _, _) => Task.CompletedTask,
            (id, token) =>
            {
                received = id;
                return Task.CompletedTask;
            },
            () => [.. main.Hosts],
            static _ => Task.FromResult<string[]>([]),
            static () => []);
        var window = new RemoteWindow(model);
        window.Show();
        try
        {
            window.FindControl<TabControl>("RemoteTabs")!.SelectedIndex = 1;
            await model.ReconnectAsync();
            await Assert.That(received).IsEqualTo(Guid.Empty);
            model.Selected = model.Hosts[0];
            await model.ReconnectAsync();
            await Assert.That(received).IsEqualTo(node.Settings.Id);
            await Assert.That(model.Selected).IsEqualTo(main.Hosts[0]);
            await Pictures.SaveAsync(window, "remote-paired");
        }
        finally
        {
            window.Close();
        }
    });
}
