// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows the known agents a host does not have.</summary>
internal sealed partial class MissingAgentsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="MissingAgentsView"/> class.</summary>
    public MissingAgentsView() => InitializeComponent();
}
