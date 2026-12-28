// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Manages terminal programs and a pinned chat handoff.</summary>
internal sealed class CliViewModel : ViewModel
{
    /// <summary>Target node.</summary>
    private readonly NodeLink _link;

    /// <summary>Master storage root.</summary>
    private readonly string _root;

    /// <summary>Initializes a new instance of the <see cref="CliViewModel"/> class.</summary>
    /// <param name="root">Master storage root.</param>
    /// <param name="link">Node link.</param>
    /// <param name="folder">Pinned checkout.</param>
    /// <param name="name">Host name.</param>
    /// <param name="thread">Optional native session.</param>
    internal CliViewModel(string root, NodeLink link, string folder, string name, ThreadViewModel? thread = null)
    {
        _root = root;
        _link = link;
        Folder = folder;
        Target = $"{name}  ·  {folder}";
        Pane = new(link, folder, static _ => { }) { IsProgram = true, TaskId = thread?.TaskId ?? Guid.Empty, NativeSession = thread?.Session ?? string.Empty };
        Native = thread is not null;
        Heading = Native ? $"Continue {thread?.Leader?.Name} in a terminal" : "CLI profiles";
        Detail = Native
            ? $"Session {Pane.NativeSession}. Hibernate only when idle. This stops the program. Resume requires the same provider history and account. Return to chat sends no prompt."
            : "Terminal only. No structured chat, delegation or memory tools. Detach leaves the program running for up to 15 minutes without polling. Reconnect reads the same process.";
    }

    /// <summary>Gets the target folder.</summary>
    public string Folder { get; }

    /// <summary>Gets the target description.</summary>
    public string Target { get; }

    /// <summary>Gets the capability label.</summary>
    public string Heading { get; }

    /// <summary>Gets the resume limits.</summary>
    public string Detail { get; }

    /// <summary>Gets the terminal.</summary>
    public TerminalPaneViewModel Pane { get; }

    /// <summary>Gets whether this is a chat handoff.</summary>
    public bool Native { get; }

    /// <summary>Gets the profile choices.</summary>
    public CliProfile[] Profiles { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the detected programs.</summary>
    public CliProfile[] Programs { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the program.</summary>
    public string Executable { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets literal arguments.</summary>
    public string Arguments { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets profile feedback.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether changes are safe.</summary>
    public bool Editable => !Busy && !Pane.Attached;

    /// <summary>Gets whether a terminal is open.</summary>
    public bool Active => !Busy && Pane.Attached;

    /// <summary>Gets whether the terminal has been detached.</summary>
    public bool Detached => Pane.Detached;

    /// <summary>Gets or sets whether an operation is in progress.</summary>
    private bool Busy
    {
        get;
        set
        {
            field = value;
            Raise(nameof(Editable));
            Raise(nameof(Active));
            Raise(nameof(Detached));
        }
    }

    /// <summary>Loads local profiles and discovers programs without starting one.</summary>
    /// <returns>The discovery operation.</returns>
    internal async Task LoadAsync()
    {
        if (Native)
        {
            return;
        }

        Update(null);
        try
        {
            const int timeoutSeconds = 12;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            const int idSize = 16;
            var id = new Guid(System.Security.Cryptography.RandomNumberGenerator.GetBytes(idSize));
            var reply = await HostCalls.TerminalAsync(_link, new("discover") { Folder = Folder, SessionId = id }, timeout.Token);
            Programs = reply.Programs;
            if (Message.Length == 0)
            {
                Message = reply.Error.Length > 0 ? reply.Error : $"Found {Programs.Length} programs on this computer.";
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Message = error.Message;
        }
    }

    /// <summary>Previews a choice without executing it.</summary>
    /// <param name="profile">Profile to preview.</param>
    internal void Select(CliProfile profile)
    {
        Name = profile.Name;
        Executable = profile.Executable;
        Arguments = string.Join(Environment.NewLine, profile.Arguments);
    }

    /// <summary>Loads, replaces by name or removes a saved profile.</summary>
    /// <param name="save">True to save, false to remove or null to load.</param>
    internal void Update(bool? save)
    {
        try
        {
            var store = new CliProfileStore(_root);
            var profiles = store.Load();
            if (save is { } add)
            {
                var remaining = Array.FindAll(profiles, p => !string.Equals(p.Name, Name.Trim(), StringComparison.OrdinalIgnoreCase));
                Profiles = profiles;
                if (!add && remaining.Length == profiles.Length)
                {
                    Message = "Enter the name of a saved profile to remove.";
                    return;
                }

                profiles = add ? [.. remaining, Current()] : remaining;
                store.Save(profiles);
                Message = add ? "Profile saved on this Master." : "Profile removed.";
            }

            Profiles = profiles;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Message = error.Message;
        }
    }

    /// <summary>Starts a new process only on explicit request.</summary>
    /// <returns>The launch operation.</returns>
    internal async Task LaunchAsync()
    {
        if (!Editable)
        {
            return;
        }

        Busy = true;
        Pane.Detached = false;
        Pane.Profile = Native ? null : Current();
        await Pane.StartAsync();
        Busy = false;
    }

    /// <summary>Reads the same session and handles process exit.</summary>
    /// <returns>The read operation.</returns>
    internal async Task PollAsync()
    {
        if (!Active || Detached)
        {
            return;
        }

        await Pane.ReadAsync();
        if (!Pane.Attached)
        {
            Busy = false;
        }
    }

    /// <summary>Stops or resumes polling without starting another process.</summary>
    internal void Toggle()
    {
        Pane.Detached = !Pane.Detached;
        Raise(nameof(Detached));
    }

    /// <summary>Stops the program before handing back the conversation.</summary>
    /// <returns>The close operation.</returns>
    internal async Task StopAsync()
    {
        Busy = true;
        if (Pane.Attached)
        {
            await Pane.CloseAsync();
        }

        Pane.Detached = false;
        Busy = false;
    }

    /// <summary>Builds a direct argv profile.</summary>
    /// <returns>The current profile.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private CliProfile Current() => new(Name.Trim(), Executable.Trim(), Arguments.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
}
