// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Remote;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Exercises the project policy dialogs through their visible controls.</summary>
[NotInParallel]
internal sealed class PolicyDialogTests
{
    /// <summary>The effective settings host label.</summary>
    private const string Host = "Studio";

    /// <summary>Only a deliberate authentication action can release a masked answer.</summary>
    /// <returns>The prompt and cancellation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelSshPrompt() => HeadlessApp.RunAsync(static async () =>
    {
        var prompt = new RemoteAskPassApp("Sample host", "Enter the key passphrase");
        var window = prompt.CreateDialog();
        window.Show();
        try
        {
            var field = window.FindDescendantOfType<TextBox>()!;
            field.Text = "sample";
            await Assert.That(field.PasswordChar).IsEqualTo('●');
            await Pictures.SaveAsync(window, "audit-ssh-authentication");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(window.IsVisible).IsFalse();
            await Assert.That(prompt.Answer).IsNull();
            await Assert.That(field.Text).IsEqualTo(string.Empty);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A secret reference stays disabled until a saved project and valid public suffix are available.</summary>
    /// <returns>The dialog checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SecretReferenceRequiresProjectAndValidAlias() => HeadlessApp.RunAsync(static async () =>
    {
        var missing = new SecretRequestWindow(new(Guid.Empty, string.Empty, string.Empty, []));
        missing.Show();
        try
        {
            await Assert.That(missing.FindControl<TextBox>("AliasBox")!.IsEnabled).IsFalse();
            await Assert.That(missing.FindControl<Button>("InsertButton")!.IsEnabled).IsFalse();
            await Assert.That(missing.FindControl<TextBlock>("Scope")!.Text).Contains("saved project");
        }
        finally
        {
            missing.Close();
        }

        var project = new ProjectInfo(Guid.NewGuid(), "Documentation project", string.Empty, []);
        var owner = new Window();
        owner.Show();
        var window = new SecretRequestWindow(project);
        var result = window.ShowDialog<string?>(owner);
        try
        {
            var alias = window.FindControl<TextBox>("AliasBox")!;
            var insert = window.FindControl<Button>("InsertButton")!;
            await Assert.That(insert.IsEnabled).IsFalse();
            alias.Text = "docs token";
            await Assert.That(insert.IsEnabled).IsFalse();
            alias.Text = "DOCS_2";
            window.FindControl<Expander>("OwnerSetup")!.IsExpanded = true;
            await Pictures.SaveAsync(window, "project-secret-reference");
            await Assert.That(insert.IsEnabled).IsTrue();
            await Assert.That(window.FindControl<TextBlock>("Hint")!.Text).IsEqualTo("{{secret:AGENTGRID_SECRET_DOCS_2}}");
            await Assert.That(window.FindControl<SelectableTextBlock>("Example")!.Text).Contains(project.Id.ToString()).And.Contains("AGENTGRID_SECRET_DOCS_2");
            await Assert.That(IsInside(insert, window)).IsTrue();
            await Assert.That(IsInside(window.FindControl<Button>("CancelButton")!, window)).IsTrue();
            window.SizeToContent = SizeToContent.Manual;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await Pictures.SaveAsync(window, "project-secret-narrow");
            var content = window.FindControl<ScrollViewer>("SecretDetails")!;
            await Assert.That(content.Extent.Height).IsGreaterThan(content.Viewport.Height);
            await Assert.That(IsInside(insert, window)).IsTrue();
            insert.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(await result).IsEqualTo("{{secret:AGENTGRID_SECRET_DOCS_2}}");
        }
        finally
        {
            window.Close();
            owner.Close();
        }
    });

    /// <summary>At minimum size policy details scroll while refresh and close stay reachable, and failed refresh clears old values.</summary>
    /// <returns>The dialog checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EffectiveSettingsActionsRemainVisibleAfterFailure() => HeadlessApp.RunAsync(static async () =>
    {
        const int width = 720;
        const int height = 540;
        const int rows = 24;
        const int keyLength = 32;
        var settings = CreateSettings(rows);
        var fail = false;
        var project = new ProjectInfo(Guid.NewGuid(), "Project with managed policy", string.Empty, []);
        using var model = new ManagedSettingsViewModel(
            project,
            static () => new Dictionary<string, NodeEndpoint> { [Host] = new(["127.0.0.1"], 1, "fingerprint", new string('a', keyLength)) },
            new() { [Host] = "C:/project" },
            (_, _, _, _) => fail
                ? throw new IOException("Connection lost")
                : Task.FromResult(new ManagedReport(true, "Ready", settings, ["machine", "project"])));
        var window = new ManagedSettingsWindow(model) { Width = width, Height = height };
        window.Show();
        try
        {
            var table = window.FindControl<Grid>("PolicyTable")!;
            var host = window.FindControl<ComboBox>("PolicyHost")!;
            host.SelectedItem = Host;
            await Wait.UntilAsync(() => model.Settings.Count == rows);
            await Pictures.SaveAsync(window, "effective-settings-minimum");
            await Assert.That(table.IsEffectivelyVisible).IsTrue();
            await Assert.That(window.FindControl<Border>("PolicySources")!.IsEffectivelyVisible).IsTrue();
            var refresh = window.FindControl<Button>("RefreshButton")!;
            await Assert.That(window.FindControl<Button>("CloseButton")).IsNull();
            var details = window.FindControl<ScrollViewer>("PolicyDetails")!;
            await Assert.That(IsInside(refresh, window) && refresh.IsEnabled).IsTrue();
            await Assert.That(window.WindowDecorations).IsEqualTo(WindowDecorations.Full);
            details.Offset = new(0, details.Extent.Height);
            window.UpdateLayout();
            await Assert.That(details.Offset.Y).IsGreaterThan(0);
            await Assert.That(IsInside(refresh, window)).IsTrue();
            fail = true;
            refresh.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => !model.Busy && model.Status.Contains("Connection lost", StringComparison.Ordinal));
            await Assert.That(model.Settings).IsEmpty();
            await Assert.That(model.Sources).IsEmpty();
            await Pictures.SaveAsync(window, "effective-settings-failure");
            await Assert.That(table.IsEffectivelyVisible).IsFalse();
            await Assert.That(window.FindControl<Border>("PolicySources")!.IsEffectivelyVisible).IsFalse();
            await Assert.That(IsInside(window.FindControl<ScrollViewer>("PolicyMessage")!, window)).IsTrue();
            fail = false;
            refresh.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => model.Settings.Count == rows);
            await Assert.That(table.IsEffectivelyVisible).IsTrue();
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(window.IsVisible).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Creates enough policy rows to exercise scrolling.</summary>
    /// <param name="rows">Number of rows to return.</param>
    /// <returns>Settings for the test project.</returns>
    private static ManagedSetting[] CreateSettings(int rows)
    {
        var settings = new ManagedSetting[rows];
        for (var index = 0; index < rows; index++)
        {
            settings[index] = new($"Setting {index}", "Denied", "Machine policy", true, "Required by administrator");
        }

        return settings;
    }

    /// <summary>Checks the action has a positive layout rectangle inside the client area.</summary>
    /// <param name="control">The action to inspect.</param>
    /// <param name="window">The containing dialog.</param>
    /// <returns>Whether the action is visible within the dialog.</returns>
    private static bool IsInside(Control control, Window window)
    {
        var point = control.TranslatePoint(default, window);
        return control.IsEffectivelyVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0
            && point is Point position && position.X >= 0 && position.Y >= 0
            && position.X + control.Bounds.Width <= window.ClientSize.Width
            && position.Y + control.Bounds.Height <= window.ClientSize.Height;
    }
}
