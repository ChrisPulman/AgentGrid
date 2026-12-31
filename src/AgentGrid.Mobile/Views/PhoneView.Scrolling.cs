// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AgentGrid.Mobile.Views;

/// <summary>Retains the reader's position while following live conversation updates.</summary>
internal sealed partial class PhoneView
{
    /// <summary>The snapshot represented by the retained conversation controls.</summary>
    private MobileDetail? _renderedDetail;

    /// <summary>The connection state used to expose live approval actions.</summary>
    private bool _renderedOnline;

    /// <summary>The permissions used to construct the retained conversation.</summary>
    private MobileGrants? _renderedGrants;

    /// <summary>The conversation whose scroll preference is retained.</summary>
    private (string Device, Guid Task) _conversation;

    /// <summary>Whether the reader remains close enough to the latest response to follow it.</summary>
    private bool _followConversation = true;

    /// <summary>Coalesces streaming and viewport changes into one layout callback.</summary>
    private bool _followScheduled;

    /// <summary>Jump to a request above the answer without submitting it.</summary>
    private Button? _reviewJump;

    /// <summary>Return to the latest text after scrolling away.</summary>
    private Button? _latestJump;

    /// <summary>Checks whether retained controls still represent the files and consent revision.</summary>
    /// <param name="detail">New snapshot.</param>
    /// <param name="previous">Rendered snapshot.</param>
    /// <returns>Whether only the answer can be updated.</returns>
    private static bool CanRetainConversation(MobileDetail detail, MobileDetail previous) =>
        detail.Task == previous.Task && detail.Files.SequenceEqual(previous.Files)
        && ((detail.Questions.Length == 0 && previous.Questions.Length == 0)
            || (detail.Revision == previous.Revision && MobileSession.SameQuestions(previous, detail)));

    /// <summary>Adds mutually exclusive shortcuts in the existing task header.</summary>
    /// <param name="bar">The fixed task header.</param>
    private void AddConversationNavigation(Grid bar)
    {
        _reviewJump = Action("Review", PhoneAction.Review, () =>
        {
            _followConversation = false;
            _scroll.ScrollToHome();
            UpdateNavigation();
        });
        _reviewJump.Padding = new(Size12, 0);
        _reviewJump.CornerRadius = new(Size24);
        _reviewJump.Background = Brush.Parse("#57401B");
        _latestJump = Icon("Latest reply", PhoneAction.Latest, () =>
        {
            _followConversation = true;
            _scroll.ScrollToEnd();
            UpdateNavigation();
        });
        var shortcuts = new Grid { Children = { _reviewJump, _latestJump } };
        const int navigationColumn = 2;
        Grid.SetColumn(shortcuts, navigationColumn);
        bar.Children.Add(shortcuts);
    }

    /// <summary>Offers a shortcut only when the destination is outside the current viewport.</summary>
    private void UpdateNavigation()
    {
        if (_reviewJump is null || _latestJump is null)
        {
            return;
        }

        var scrollable = _scroll.Extent.Height > _scroll.Viewport.Height;
        _reviewJump.IsVisible = scrollable && _followConversation && _renderedDetail is { Questions.Length: > 0 };
        _latestJump.IsVisible = scrollable && !_followConversation;
    }

    /// <summary>Tracks user scrolling separately from content or keyboard geometry changes.</summary>
    private void AttachConversationScrolling() => _scroll.ScrollChanged += (_, args) =>
    {
        if (_renderedDetail is null || _filesOpen || _readingFile)
        {
            return;
        }

        if (args.ExtentDelta.Y != 0 || args.ViewportDelta.Y != 0)
        {
            FollowConversation();
        }
        else if (args.OffsetDelta.Y != 0)
        {
            const double tolerance = 32;
            _followConversation = _scroll.Extent.Height - _scroll.Viewport.Height - _scroll.Offset.Y <= tolerance;
        }

        UpdateNavigation();
    };

    /// <summary>Places short responses beside the composer and opens new tasks at the latest text.</summary>
    /// <param name="detail">Current task snapshot.</param>
    private void BeginConversation(MobileDetail detail)
    {
        var conversation = (_session.DeviceId, detail.Task.TaskId);
        if (_conversation != conversation)
        {
            _conversation = conversation;
            _followConversation = true;
        }

        _renderedDetail = detail;
        _renderedOnline = _session.Online;
        _renderedGrants = _session.Grants;
        _body.VerticalAlignment = VerticalAlignment.Bottom;
        UpdateNavigation();
    }

    /// <summary>Retains selectable text and question editors when only the live answer changes.</summary>
    /// <returns>Whether the existing conversation represents the new snapshot.</returns>
    private bool UpdateConversation()
    {
        var detail = _session.Detail;
        var previous = _renderedDetail;
        if (detail is null || previous is null || detail.Task.TaskId != _selected || _filesOpen || _readingFile
            || _renderedOnline != _session.Online || _renderedGrants != _session.Grants || !CanRetainConversation(detail, previous))
        {
            return false;
        }

        _renderedDetail = detail;
        UpdateAnswer(detail.Answer);
        return true;
    }

    /// <summary>Follows after measurement, including answer growth and software keyboard resizing.</summary>
    private void FollowConversation()
    {
        if (!_followConversation || _followScheduled || _renderedDetail is null)
        {
            return;
        }

        _followScheduled = true;
        Dispatcher.UIThread.Post(
            static state =>
            {
                var view = (PhoneView)state!;
                view._followScheduled = false;
                if (view._followConversation && view._renderedDetail is not null && !view._filesOpen && !view._readingFile)
                {
                    view._scroll.ScrollToEnd();
                }
            },
            this,
            DispatcherPriority.Loaded);
    }
}
