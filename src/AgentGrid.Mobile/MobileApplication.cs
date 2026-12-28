// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AgentGrid.Mobile;

/// <summary>Shared single-view application hosted by the native phone launchers.</summary>
public sealed class MobileApplication : Application
{
    /// <inheritdoc/>
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime phone)
        {
            phone.MainView = PhoneRuntime.CreateView();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
