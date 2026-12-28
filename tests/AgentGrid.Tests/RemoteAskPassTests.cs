// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Remote;

namespace AgentGrid.Tests;

/// <summary>Checks that password prompts cannot approve host trust or inject visual controls.</summary>
internal sealed class RemoteAskPassTests
{
    /// <summary>Secret prompts remain available for password and encrypted private key authentication.</summary>
    /// <param name="prompt">An OpenSSH secret request.</param>
    /// <returns>The check.</returns>
    [Test]
    [Arguments("user@host's password:")]
    [Arguments("Enter passphrase for key '/home/user/.ssh/id_ed25519':")]
    internal async Task AllowsSecrets(string prompt) => await Assert.That(RemoteAskPass.CanAnswer(prompt, null)).IsTrue();

    /// <summary>Host key confirmation always fails closed.</summary>
    /// <param name="prompt">A host trust request.</param>
    /// <param name="mode">The optional OpenSSH prompt mode.</param>
    /// <returns>The check.</returns>
    [Test]
    [Arguments("Are you sure you want to continue connecting (yes/no)?", null)]
    [Arguments("The authenticity of host cannot be established.", null)]
    [Arguments("Trust this host fingerprint?", null)]
    [Arguments("Continue?", "confirm")]
    [Arguments("Continue?", "none")]
    [Arguments("", null)]
    internal async Task RejectsTrust(string prompt, string? mode) => await Assert.That(RemoteAskPass.CanAnswer(prompt, mode)).IsFalse();

    /// <summary>Displayed prompts remove control and directional characters and have a fixed maximum.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task CleansDisplay()
    {
        await Assert.That(RemoteAskPass.Sanitize("server\r\n\u001b\u202Epassword")).IsEqualTo("serverpassword");
        const int length = 1000;
        const int limit = 400;
        await Assert.That(RemoteAskPass.Sanitize(new('a', length)).Length).IsEqualTo(limit);
    }
}
