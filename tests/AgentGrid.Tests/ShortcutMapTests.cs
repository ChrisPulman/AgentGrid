// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Checks complete, editable shortcut maps and reserved gesture boundaries.</summary>
internal sealed class ShortcutMapTests
{
    /// <summary>Compilation creates exact lookups and rejects invalid maps atomically.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CompilationSkipsUnboundCommandsAndRejectsInvalidMaps()
    {
        var bindings = ShortcutMap.Defaults();
        bindings[nameof(ShortcutCommand.QuickOpen)] = string.Empty;
        var compiled = ShortcutMap.Compile(bindings);
        await Assert.That(compiled.Count).IsEqualTo(bindings.Count - 1);
        await Assert.That(compiled[(Key.F6, KeyModifiers.None)]).IsEqualTo(ShortcutCommand.NextRegion);
        await Assert.That(compiled[(Key.F6, KeyModifiers.Shift)]).IsEqualTo(ShortcutCommand.PreviousRegion);
        bindings[nameof(ShortcutCommand.QuickOpen)] = null!;
        await Assert.That(ShortcutMap.Compile(bindings)).IsEmpty();
    }

    /// <summary>Defaults are complete, collision-free and preserve platform workspace gestures.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DefaultsAreValidAndIndependent()
    {
        var defaults = ShortcutMap.Defaults();
        await Assert.That(ShortcutMap.Validate(defaults)).IsEmpty();
        await Assert.That(defaults.Count).IsEqualTo(Enum.GetValues<ShortcutCommand>().Length);
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        await Assert.That(ShortcutMap.Match(defaults, Key.P, primary)).IsEqualTo(ShortcutCommand.QuickOpen);
        await Assert.That(ShortcutMap.Match(defaults, Key.Left, primary | KeyModifiers.Alt)).IsEqualTo(ShortcutCommand.FocusLeft);
        await Assert.That(ShortcutMap.Match(defaults, Key.Right, primary | KeyModifiers.Alt | KeyModifiers.Shift)).IsEqualTo(ShortcutCommand.MoveRight);
        defaults[nameof(ShortcutCommand.QuickOpen)] = string.Empty;
        await Assert.That(ShortcutMap.Defaults()[nameof(ShortcutCommand.QuickOpen)]).IsNotEmpty();
    }

    /// <summary>Explicit empty gestures disable a command without affecting navigation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnbindingAndExactModifiersWork()
    {
        var bindings = ShortcutMap.Defaults();
        bindings[nameof(ShortcutCommand.QuickOpen)] = string.Empty;
        await Assert.That(ShortcutMap.Validate(bindings)).IsEmpty();
        await Assert.That(ShortcutMap.Match(bindings, Key.P, KeyModifiers.Control)).IsNull();
        await Assert.That(ShortcutMap.Match(bindings, Key.F6, KeyModifiers.None)).IsEqualTo(ShortcutCommand.NextRegion);
        await Assert.That(ShortcutMap.Match(bindings, Key.F6, KeyModifiers.Shift)).IsEqualTo(ShortcutCommand.PreviousRegion);
        await Assert.That(ShortcutMap.Match(bindings, Key.F6, KeyModifiers.Alt)).IsNull();
    }

    /// <summary>Aliases cannot hide duplicate gestures.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NormalizedCollisionsAreRejected()
    {
        var bindings = ShortcutMap.Defaults();
        bindings[nameof(ShortcutCommand.FocusComposer)] = "Ctrl+Shift+L";
        bindings[nameof(ShortcutCommand.FocusThread)] = "Shift+Ctrl+L";
        await Assert.That(ShortcutMap.Validate(bindings)).Contains("Focus composer");
        await Assert.That(ShortcutMap.Validate(bindings)).Contains("Focus thread");
    }

    /// <summary>Invalid or reserved gestures return actionable validation errors.</summary>
    /// <param name="gesture">The invalid gesture.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(" ")]
    [Arguments("NotAKey")]
    [Arguments("None")]
    [Arguments("Ctrl+NoSuchKey")]
    [Arguments("A")]
    [Arguments("Shift+A")]
    [Arguments("Tab")]
    [Arguments("Ctrl+C")]
    [Arguments("Ctrl+Shift+Z")]
    [Arguments("Ctrl+Shift+D")]
    [Arguments("Ctrl+Shift+F")]
    [Arguments("Ctrl+Shift+O")]
    [Arguments("Meta+Shift+D")]
    [Arguments("Meta+Shift+F")]
    [Arguments("Meta+Shift+O")]
    [Arguments("Alt+F4")]
    [Arguments("Ctrl+Alt+Delete")]
    [Arguments("Meta+Space")]
    [Arguments("Ctrl+Space")]
    internal async Task UnsafeGesturesAreRejected(string gesture)
    {
        var bindings = ShortcutMap.Defaults();
        bindings[nameof(ShortcutCommand.QuickOpen)] = gesture;
        await Assert.That(ShortcutMap.Validate(bindings)).IsNotEmpty();
    }

    /// <summary>Partial and unknown command sets cannot silently fall back.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingAndUnknownCommandsAreRejected()
    {
        var bindings = ShortcutMap.Defaults();
        _ = bindings.Remove(nameof(ShortcutCommand.QuickOpen));
        await Assert.That(ShortcutMap.Validate(bindings)).Contains("missing");
        bindings = ShortcutMap.Defaults();
        bindings["Unknown"] = "F8";
        await Assert.That(ShortcutMap.Validate(bindings)).Contains("unknown");
        _ = bindings.Remove("Unknown");
        bindings[nameof(ShortcutCommand.QuickOpen)] = null!;
        await Assert.That(ShortcutMap.Validate(bindings)).Contains("valid gesture");
    }
}
