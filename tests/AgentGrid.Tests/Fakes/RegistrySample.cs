// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Tests.Fakes;

/// <summary>Holds a small registry of agents that runs on every system.</summary>
internal static class RegistrySample
{
    /// <summary>Gets the list as the registry sends it.</summary>
    private static ReadOnlySpan<byte> Content => """
        {"version":"1.0.0","agents":[
        {"id":"zed-like","name":"Zed-like","description":"An agent as a package","repository":"https://example.org/zed",
        "distribution":{"npx":{"package":"zed-like@2.0.0","args":["--acp"],"env":{"QUIET":"1"}}}},
        {"id":"claude-acp","name":"Claude Agent","description":"Has a driver of its own","distribution":{"npx":{"package":"claude-acp@1.0.0"}}},
        {"id":"antigravity-acp","name":"Antigravity","description":"A known product","website":"https://example.org/agy","distribution":{"binary":{
        "windows-x86_64":{"archive":"a","cmd":"./cli_windows.exe","args":["acp"]},"windows-aarch64":{"archive":"a","cmd":"./cli_windows.exe","args":["acp"]},
        "linux-x86_64":{"archive":"a","cmd":"./antigravity","args":["acp"]},"linux-aarch64":{"archive":"a","cmd":"./antigravity","args":["acp"]},
        "darwin-x86_64":{"archive":"a","cmd":"./antigravity","args":["acp"]},"darwin-aarch64":{"archive":"a","cmd":"./antigravity","args":["acp"]}}}},
        {"id":"elsewhere","name":"Elsewhere","description":"Runs on another system","distribution":{"binary":{"plan9-mips":{"archive":"a","cmd":"./elsewhere"}}}},
        {"id":"corp-coder","name":"Corp Coder","description":"A program that has to be installed","website":"https://example.org/corp",
        "distribution":{"uvx":{"package":"corp-coder==1.4","args":["acp"]}}}]}
        """u8;

    /// <summary>Loads the list without the network.</summary>
    /// <param name="cancellationToken">Stops the load.</param>
    /// <returns>The agents.</returns>
    internal static Task<List<RegistryAgent>> LoadAsync(CancellationToken cancellationToken) => cancellationToken.IsCancellationRequested
        ? Task.FromCanceled<List<RegistryAgent>>(cancellationToken)
        : Task.FromResult(Read());

    /// <summary>Reads the list.</summary>
    /// <returns>The agents.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static List<RegistryAgent> Read() => AgentRegistry.Read(Content);
}
