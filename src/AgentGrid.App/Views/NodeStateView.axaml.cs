// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows how a node is: a dot, or an empty battery when its account has no usage left.</summary>
internal sealed partial class NodeStateView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="NodeStateView"/> class.</summary>
    public NodeStateView() => InitializeComponent();
}
