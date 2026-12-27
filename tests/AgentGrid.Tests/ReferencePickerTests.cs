// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Tests reviewed source selection and recovery from changing host files.</summary>
[NotInParallel]
internal sealed class ReferencePickerTests
{
    /// <summary>The relative file selected from host search results.</summary>
    private const string FileName = "src/service.cs";

    /// <summary>The host file, including Windows newlines and a trailing empty line.</summary>
    private const string FirstText = "first";

    /// <summary>The full source text.</summary>
    private const string Source = "first\r\nsecond\r\nthird\r\n";

    /// <summary>The remote project folder, deliberately different from the Master's file system.</summary>
    private static readonly PlaceViewModel _place = new(Guid.NewGuid(), "Linux node", "/srv/project");

    /// <summary>Both themes expose named controls and let the keyboard open and confirm reviewed source.</summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeyboardPicker(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        const string Example = "var first = Read();\nvar second = Retry(timeout);\nreturn second;";
        var model = new ReferencePickerViewModel(_place, static command => Task.FromResult(command.Action == ProjectAction.SearchReferences
            ? new ProjectAnswer { Entries = [new(FileName, FileName, false)] }
            : new ProjectAnswer { Text = Example }));
        var owner = new Window();
        owner.Show();
        var picker = new ReferencePicker(model);
        var result = picker.ShowDialog<ProjectReference?>(owner);
        await Wait.UntilAsync(() => model.Entries.Length > 0 && !model.IsBusy);
        var search = picker.FindControl<TextBox>("SearchBox")!;
        var add = picker.FindControl<Button>("AddReference")!;
        await Assert.That(AutomationProperties.GetName(search)).IsEqualTo("Search project file names");
        await Assert.That(AutomationProperties.GetName(add)).IsEqualTo("Add project reference");
        picker.UpdateLayout();
        _ = search.Focus();
        Press(picker, Key.Down);
        await Assert.That(model.Selected).IsNotNull();
        Press(picker, Key.Enter);
        await Wait.UntilAsync(() => model.CanAdd);
        var whole = picker.FindControl<CheckBox>("WholeFileOption")!;
        _ = whole.Focus();
        Press(picker, Key.Space);
        await Assert.That(model.WholeFile).IsFalse();
        var first = picker.FindControl<TextBox>("FirstLineBox")!;
        _ = first.Focus();
        first.SelectAll();
        picker.KeyTextInput("2");
        var last = picker.FindControl<TextBox>("LastLineBox")!;
        _ = last.Focus();
        last.SelectAll();
        picker.KeyTextInput("2");
        await Wait.UntilAsync(() => model.CanAdd && model.Preview.Contains("second", StringComparison.Ordinal));
        await Assert.That(model.Preview).DoesNotContain(FirstText);
        await Pictures.SaveAsync(picker, $"reference-picker-{theme}");
        picker.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.None, null);
        var reference = await result;
        owner.KeyRelease(Key.Enter, RawInputModifiers.Control, PhysicalKey.None, null);
        await Assert.That(reference).IsNotNull();
        await Assert.That(reference!.Preview).IsEqualTo(model.Preview);
        owner.Close();
    });

    /// <summary>Search and selection run against the selected host folder and share only reviewed lines.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SelectsHostLines()
    {
        var commands = new List<ProjectCommand>();
        var model = new ReferencePickerViewModel(_place, command =>
        {
            commands.Add(command);
            return Task.FromResult(command.Action == ProjectAction.SearchReferences
                ? new ProjectAnswer { Entries = [new(FileName, FileName, false)] }
                : new ProjectAnswer { Text = Source });
        }) { Query = "service" };
        await model.SearchAsync();
        model.Selected = model.Entries[0];
        await model.LoadAsync();
        model.WholeFile = false;
        model.FirstLine = "2";
        model.LastLine = "2";
        await Assert.That(model.Preview).Contains("second");
        await Assert.That(model.Preview).DoesNotContain(FirstText);
        await Assert.That(model.Preview).DoesNotContain("third");
        var reference = await model.ConfirmAsync();
        await Assert.That(reference).IsNotNull();
        await Assert.That(reference!.Preview).IsEqualTo(model.Preview);
        await Assert.That(reference.Place).IsSameReferenceAs(_place);
        await Assert.That(commands[0].Text).IsEqualTo("service");
        model.Selected = new("other.cs", "other.cs", false);
        await Assert.That(model.Preview).IsEmpty();
        await Assert.That(model.CanAdd).IsFalse();
        foreach (var command in commands)
        {
            await Assert.That(command.Folder).IsEqualTo(_place.Path);
        }
    }

    /// <summary>A changed host file refreshes the preview and requires another confirmation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RequiresReviewAfterChange()
    {
        var text = Source;
        var model = new ReferencePickerViewModel(_place, _ => Task.FromResult(new ProjectAnswer { Text = text })) { Selected = new(FileName, FileName, false) };
        await model.LoadAsync();
        text = "changed source";
        await Assert.That(await model.ConfirmAsync()).IsNull();
        await Assert.That(model.Message).Contains("file changed");
        await Assert.That(model.Preview).Contains(text);
        await Assert.That(await model.ConfirmAsync()).IsNotNull();
    }

    /// <summary>A source that becomes unreadable cannot be confirmed from the cached preview.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnreadableSourceCannotBeConfirmed()
    {
        var problem = string.Empty;
        var model = new ReferencePickerViewModel(_place, _ => Task.FromResult(new ProjectAnswer { Text = Source, Problem = problem })) { Selected = new(FileName, FileName, false) };
        await model.LoadAsync();
        problem = "The selected path is ignored.";
        await Assert.That(await model.ConfirmAsync()).IsNull();
        await Assert.That(model.Message).IsEqualTo(problem);
        await Assert.That(model.Preview).Contains(FirstText);
    }

    /// <summary>Invalid ranges cannot be added, and returning to the whole file restores the complete preview.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidRangeCannotBeAdded()
    {
        var model = new ReferencePickerViewModel(_place, static _ => Task.FromResult(new ProjectAnswer { Text = Source })) { Selected = new(FileName, FileName, false) };
        await model.LoadAsync();
        model.WholeFile = false;
        model.FirstLine = "0";
        await Assert.That(model.CanAdd).IsFalse();
        await Assert.That(await model.ConfirmAsync()).IsNull();
        model.WholeFile = true;
        await Assert.That(model.Preview).Contains(Source);
        await Assert.That(model.CanAdd).IsTrue();
    }

    /// <summary>Presses and releases a key in the focused control.</summary>
    /// <param name="window">The dialog.</param>
    /// <param name="key">The key.</param>
    private static void Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
    }
}
