// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows how much of its limits an account has used, as a ring.</summary>
internal sealed partial class UsageRing : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="UsageRing"/> class.</summary>
    public UsageRing() => InitializeComponent();
}
