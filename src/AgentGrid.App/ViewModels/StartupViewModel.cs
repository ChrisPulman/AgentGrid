// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Switches what starts together with this computer.</summary>
/// <param name="startup">Changes the operating system's settings.</param>
/// <param name="isEmbedded">Whether the node runs inside this program.</param>
/// <param name="onChanged">Called when another program runs the node than before.</param>
internal sealed class StartupViewModel(IStartup startup, bool isEmbedded, Action onChanged) : ViewModel
{
    /// <summary>Whether the values are being read, so that they are not written back.</summary>
    private bool _isLoading;

    /// <summary>Gets a value indicating whether Windows can ask for the rights of an administrator here.</summary>
    public static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>Gets or sets a value indicating whether the node starts with this computer.</summary>
    public bool IsNodeOn
    {
        get;
        set
        {
            if (Set(ref field, value) && !_isLoading)
            {
                _ = ChangeNodeAsync(value);
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether AgentGrid opens after the sign-in.</summary>
    public bool IsAppOn
    {
        get;
        set
        {
            if (Set(ref field, value) && !_isLoading)
            {
                ChangeApp(value);
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether agents have the rights of an administrator.</summary>
    public bool HasRights
    {
        get;
        set
        {
            if (Set(ref field, value) && !_isLoading)
            {
                _ = ChangeServiceAsync(startup.SetRightsAsync, value);
            }
        }
    }

    /// <summary>Gets or sets whether the service stays outside the desktop session.</summary>
    public bool IsHeadless
    {
        get;
        set
        {
            if (Set(ref field, value) && !_isLoading)
            {
                _ = ChangeServiceAsync(startup.SetHeadlessAsync, value);
            }
        }
    }

    /// <summary>Gets a value indicating whether these rights can be switched now. Only the service can give them.</summary>
    public bool CanChangeRights { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the node can be switched now.</summary>
    public bool IsReady { get; private set => Set(ref field, value); }

    /// <summary>Gets what happened.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Reads what starts now.</summary>
    /// <returns>A task that ends when the switches are right.</returns>
    internal async Task LoadAsync()
    {
        (IsReady, CanChangeRights) = (false, false);
        var isOn = await startup.IsNodeOnAsync();
        var hasRights = isOn && await startup.HasRightsAsync();
        var headless = isOn && await startup.IsHeadlessAsync();
        _isLoading = true;
        IsHeadless = headless;
        (IsNodeOn, HasRights) = (isOn, hasRights);
        IsAppOn = startup.OpensAtSignIn;
        _isLoading = false;
        (IsReady, CanChangeRights) = (true, isOn);
    }

    /// <summary>Changes whether the node starts with this computer.</summary>
    /// <param name="isOn">Whether it starts.</param>
    /// <returns>A task that ends when the operating system has answered.</returns>
    private async Task ChangeNodeAsync(bool isOn)
    {
        (IsReady, CanChangeRights) = (false, false);
        Message = "Asking the operating system…";
        var answer = await startup.SetNodeAsync(isOn);
        await LoadAsync();
        Message = isOn && IsNodeOn && isEmbedded ? $"{answer} It takes over when you quit AgentGrid." : answer;
        onChanged();
    }

    /// <summary>Changes one Windows service option and reads back its actual state.</summary>
    /// <param name="change">Service operation.</param>
    /// <param name="isOn">Whether to enable the option.</param>
    /// <returns>A task that ends when Windows has answered.</returns>
    private async Task ChangeServiceAsync(Func<bool, Task<string>> change, bool isOn)
    {
        (IsReady, CanChangeRights) = (false, false);
        Message = "Asking Windows…";
        var answer = await change(isOn);
        await LoadAsync();
        Message = answer;
        onChanged();
    }

    /// <summary>Changes whether AgentGrid opens after the sign-in.</summary>
    /// <param name="isOn">Whether it opens.</param>
    private void ChangeApp(bool isOn)
    {
        try
        {
            startup.OpensAtSignIn = isOn;
            Message = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message = exception.Message;
        }
    }
}
