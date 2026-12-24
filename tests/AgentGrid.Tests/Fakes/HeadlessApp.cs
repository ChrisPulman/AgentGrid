// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs the desktop application without a screen, but with real drawing.</summary>
internal static class HeadlessApp
{
    /// <summary>The one user interface thread of all tests.</summary>
    private static readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp), AvaloniaTestIsolationLevel.PerAssembly);

    /// <summary>Configures the application. The test session calls this.</summary>
    /// <returns>The configuration.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Runs a test on the user interface thread.</summary>
    /// <param name="test">The test.</param>
    /// <returns>A task that ends with the test.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task RunAsync(Func<Task> test) => _session.Dispatch(
        async () =>
        {
            await test();
            return true;
        },
        CancellationToken.None);
}
