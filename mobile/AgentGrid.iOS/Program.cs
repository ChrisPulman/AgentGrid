// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using UIKit;

namespace AgentGrid.iOS;

/// <summary>Starts the native iOS application.</summary>
internal static class Program
{
    /// <summary>Starts UIKit.</summary>
    /// <param name="args">The process arguments.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}
