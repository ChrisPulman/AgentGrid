// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Tells the user when the grid needs them, on the screen and with a sound.</summary>
/// <param name="settings">What the user wants.</param>
/// <param name="save">Keeps what the user wants.</param>
/// <param name="open">Shows a task.</param>
internal sealed class AttentionViewModel(NoticeSettings settings, Action<NoticeSettings> save, Action<ThreadViewModel> open) : ViewModel
{
    /// <summary>How long to wait before a question counts. A task that is shown again after a restart repeats questions that were answered long ago.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(400);

    /// <summary>The tasks whose questions are looked at in a moment.</summary>
    private readonly HashSet<ThreadViewModel> _asking = [];

    /// <summary>What the user wants.</summary>
    private NoticeSettings _settings = settings;

    /// <summary>Gets or sets what reaches the user, or <see langword="null"/> when there is no desktop.</summary>
    public INotifier? Notifier { get; set; }

    /// <summary>Gets or sets a value indicating whether a notification appears on the screen.</summary>
    public bool IsVisible
    {
        get => _settings.IsVisible;
        set => Change(_settings with { IsVisible = value }, nameof(IsVisible));
    }

    /// <summary>Gets or sets a value indicating whether a sound is played.</summary>
    public bool IsAudible
    {
        get => _settings.IsAudible;
        set => Change(_settings with { IsAudible = value }, nameof(IsAudible));
    }

    /// <summary>Gets or sets a value indicating whether the user also wants to know that a task is done.</summary>
    public bool IncludesDone
    {
        get => _settings.IncludesDone;
        set => Change(_settings with { IncludesDone = value }, nameof(IncludesDone));
    }

    /// <summary>Gets or sets the volume in percent.</summary>
    public double Volume
    {
        get => _settings.Volume;
        set
        {
            Change(_settings with { Volume = (int)Math.Clamp(Math.Round(value), 0, NoticeSettings.MaxVolume) }, nameof(Volume));
            Raise(nameof(VolumeText));
        }
    }

    /// <summary>Gets the volume in words.</summary>
    public string VolumeText => $"{_settings.Volume}%";

    /// <summary>Shows and plays a notification as an example.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Test() => Tell(new("This is a notification", "AgentGrid tells you this way when it needs you.", static () => { }, IsUrgent: false));

    /// <summary>Plays the sound, so that the user hears the volume.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void TestSound() => Notifier?.Play(_settings.Volume);

    /// <summary>Tells the user something.</summary>
    /// <param name="notice">What to tell.</param>
    internal void Tell(Notice notice)
    {
        if (_settings.IsVisible)
        {
            Notifier?.Show(notice);
        }

        if (_settings.IsAudible && _settings.Volume > 0)
        {
            Notifier?.Play(_settings.Volume);
        }
    }

    /// <summary>Follows a task.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="item">What has just happened to it.</param>
    /// <param name="before">How the task was before.</param>
    /// <param name="isShown">Tells whether the window shows the task.</param>
    internal void Follow(ThreadViewModel thread, in FeedEvent item, (bool IsActive, bool IsPaused) before, Func<bool> isShown)
    {
        if (item.Kind == FeedKind.Approval)
        {
            _ = AskAsync(thread, isShown);
        }
        else if (item.Kind == FeedKind.Phase && item.Lane.Lane == 0 && !thread.IsHistory)
        {
            TellPhase(thread, before, isShown);
        }
    }

    /// <summary>Tells the user that an agent waits for an answer.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="isShown">Tells whether the window shows the task.</param>
    /// <returns>A task that ends when the user knows.</returns>
    private async Task AskAsync(ThreadViewModel thread, Func<bool> isShown)
    {
        if (!_asking.Add(thread))
        {
            return;
        }

        await Task.Delay(_pause);
        _ = _asking.Remove(thread);
        if (thread.Approvals.Count == 0 || IsSeen(isShown))
        {
            return;
        }

        var count = thread.Questions.Count;
        Tell(new(count > 1 ? $"{count} questions for you" : "A question for you", $"{thread.Title}\n{thread.Approvals[0].Title}", () => open(thread), IsUrgent: true) { Questions = thread.Questions });
    }

    /// <summary>Tells the user that a task has ended or cannot go on.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="before">How the task was before.</param>
    /// <param name="isShown">Tells whether the window shows the task.</param>
    private void TellPhase(ThreadViewModel thread, (bool IsActive, bool IsPaused) before, Func<bool> isShown)
    {
        var title = thread.Main switch
        {
            { IsPaused: true } when !before.IsPaused => "A task is paused",
            { Phase: RunPhase.Failed } when before.IsActive => $"A task has failed: {thread.Main.PhaseText}",
            { Phase: RunPhase.Completed } when before.IsActive && _settings.IncludesDone => "A task is done",
            _ => string.Empty,
        };
        if (title.Length == 0 || IsSeen(isShown))
        {
            return;
        }

        var text = thread.Main.IsPaused ? $"{thread.Title}\n{thread.Main.PhaseText}" : thread.Title;
        Tell(new(title, text, () => open(thread), IsUrgent: thread.Main.Phase != RunPhase.Completed));
    }

    /// <summary>Checks whether the user sees a task anyway.</summary>
    /// <param name="isShown">Tells whether the window shows the task.</param>
    /// <returns>Whether they do.</returns>
    private bool IsSeen(Func<bool> isShown) => Notifier?.IsWatched == true && isShown();

    /// <summary>Changes what the user wants.</summary>
    /// <param name="settings">The new choice.</param>
    /// <param name="name">What is different.</param>
    private void Change(NoticeSettings settings, string name)
    {
        if (settings == _settings)
        {
            return;
        }

        _settings = settings;
        save(settings);
        Raise(name);
    }
}
