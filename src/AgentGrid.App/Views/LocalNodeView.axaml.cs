// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows the settings that only the owner of this computer can change.</summary>
internal sealed partial class LocalNodeView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="LocalNodeView"/> class.</summary>
    public LocalNodeView() => InitializeComponent();
}
