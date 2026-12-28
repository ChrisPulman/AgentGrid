// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Protects the review boundary between the Master and a drafting endpoint.</summary>
internal sealed class GenerationViewModelTests
{
    /// <summary>Inert destination used by the injected transport.</summary>
    private static readonly GenerationTarget _target = new("https://example.test/chat", "small", string.Empty);

    /// <summary>Editing revokes approval and only the exact displayed request is sent once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SendsOnlyReviewedBody()
    {
        List<string> bodies = [];
        var model = new GenerationViewModel(GenerationPurpose.Title, "Draft a heading", _target, static _ => { }, (request, _) =>
        {
            bodies.Add(request.Json);
            return Task.FromResult("An edited heading");
        });
        model.Prepare();
        await Assert.That(model.HasPreview).IsTrue();
        model.Input = "Summarize these changes";
        await model.SendAsync();
        await Assert.That(bodies.Count).IsEqualTo(0);
        model.Prepare();
        var preview = model.Preview;
        await Assert.That(preview).Contains(model.Input);
        await Assert.That(model.Destination).IsEqualTo(_target.Endpoint);
        await model.SendAsync();
        await model.SendAsync();
        await Assert.That(bodies.Count).IsEqualTo(1);
        await Assert.That(bodies[0]).IsEqualTo(preview);
        await Assert.That(model.Accept()).IsEqualTo("An edited heading");
    }

    /// <summary>A late response cannot restore cancelled content.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DiscardsCancelledResponse()
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = new GenerationViewModel(GenerationPurpose.Cleanup, "Notes", _target, static _ => { }, (_, _) => result.Task);
        model.Prepare();
        var pending = model.SendAsync();
        model.Cancel();
        result.SetResult("Stale response");
        await pending;
        await Assert.That(model.CanApply).IsFalse();
        await Assert.That(model.Busy).IsFalse();
        await Assert.That(model.HasPreview).IsFalse();
    }

    /// <summary>Only designated authentication variable names are accepted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BlocksUnrelatedEnvironmentVariables()
    {
        var model = new GenerationViewModel(GenerationPurpose.Branch, "Improve reports", _target, static _ => { }) { TokenVariable = "PATH" };
        model.Prepare();
        await Assert.That(model.HasPreview).IsFalse();
        await Assert.That(model.Status).Contains("AGENTGRID_GENERATION_");
        model.Offline = true;
        model.Prepare();
        await Assert.That(model.Accept()).IsNotNull();
    }
}
