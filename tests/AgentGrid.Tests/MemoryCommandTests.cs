// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Node;

namespace AgentGrid.Tests;

/// <summary>Checks explicit memory consent and destructive command confirmation.</summary>
internal sealed class MemoryCommandTests
{
    /// <summary>Expected status value.</summary>
    private const string StatusAction = "status";

    /// <summary>The destructive memory command and confirmation text.</summary>
    private const string Clear = "clear";

    /// <summary>The task identity option.</summary>
    private const string IdOption = "--id";

    /// <summary>The request text option.</summary>
    private const string TextOption = "--text";

    /// <summary>The explicit consent value.</summary>
    private const string Consent = "true";

    /// <summary>Status is a read operation scoped to exactly one nonempty task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StatusRejectsMutationOptionsAndAmbiguousScopes()
    {
        var id = Guid.NewGuid();
        var status = MemoryCommand.Parse([StatusAction, IdOption, id.ToString()]);
        await Assert.That(status.Id).IsEqualTo(id);
        await Assert.That(status.Operation).IsEqualTo(StatusAction);
        await Assert.That(status.Text).IsEmpty();
        await Assert.That(static () => MemoryCommand.Parse([StatusAction, IdOption, Guid.Empty.ToString()])).Throws<ArgumentException>();
        await Assert.That(() => MemoryCommand.Parse([StatusAction, IdOption, id.ToString(), TextOption, Clear])).Throws<ArgumentException>();
        await Assert.That(() => MemoryCommand.Parse([StatusAction, IdOption, id.ToString(), IdOption, Guid.NewGuid().ToString()])).Throws<ArgumentException>();
    }

    /// <summary>Clear requires explicit confirmation before any connection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClearRequiresConfirmation()
    {
        var id = Guid.NewGuid().ToString();
        await Assert.That(() => MemoryCommand.Parse([Clear, IdOption, id])).Throws<ArgumentException>();
        await Assert.That(() => MemoryCommand.Parse([Clear, IdOption, id, "--confirm", "false"])).Throws<ArgumentException>();
        var clear = MemoryCommand.Parse([Clear, IdOption, id, "--confirm", Consent]);
        await Assert.That(clear.Operation).IsEqualTo(Clear);
        await Assert.That(clear.Text).IsEqualTo(Clear);
    }

    /// <summary>Cloud consent is independent and requires task memory consent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SubmitRequiresSeparateCloudConsent()
    {
        string[] args = ["submit", IdOption, Guid.NewGuid().ToString(), "--installation", "agent", "--directory", "work"];
        var ordinary = TaskOptions.Parse(args);
        await Assert.That(ordinary.SharedMemory).IsFalse();
        await Assert.That(ordinary.AllowCloudMemory).IsFalse();
        await Assert.That(() => TaskOptions.Parse([.. args, "--allow-cloud-memory", Consent])).Throws<ArgumentException>();
        var enabled = TaskOptions.Parse([.. args, "--shared-memory", Consent, "--allow-cloud-memory", Consent]);
        await Assert.That(enabled.SharedMemory).IsTrue();
        await Assert.That(enabled.AllowCloudMemory).IsTrue();
    }

    /// <summary>Search and write require bounded nonempty text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SearchAndWriteValidateText()
    {
        const int overLimit = 8001;
        var id = Guid.NewGuid().ToString();
        await Assert.That(() => MemoryCommand.Parse(["search", IdOption, id, TextOption, " "])).Throws<ArgumentException>();
        await Assert.That(() => MemoryCommand.Parse(["write", IdOption, id, TextOption, new string('x', overLimit)])).Throws<ArgumentException>();
        await Assert.That(MemoryCommand.Parse(["search", IdOption, id, TextOption, "decision"]).Operation).IsEqualTo("recall");
        await Assert.That(MemoryCommand.Parse(["write", IdOption, id, TextOption, "decision"]).Operation).IsEqualTo("remember");
    }
}
