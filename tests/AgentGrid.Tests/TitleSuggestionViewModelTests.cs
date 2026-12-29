// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Protects one-click title generation and explicit acceptance.</summary>
internal sealed class TitleSuggestionViewModelTests
{
    /// <summary>Opening sends once and leaves the result editable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SendsOnceAndAcceptsEditedTitle()
    {
        var count = 0;
        var model = new TitleSuggestionViewModel("Fix workspace search", (prompt, _) =>
        {
            count++;
            return Task.FromResult(prompt.Contains("Fix workspace search", StringComparison.Ordinal) ? "Improve search" : string.Empty);
        });
        await model.GenerateAsync();
        await model.GenerateAsync();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(model.Output).IsEqualTo("Improve search");
        model.Output = "Repair workspace search";
        await Assert.That(model.Accept()).IsEqualTo("Repair workspace search");
    }

    /// <summary>Closing discards even a provider which ignores cancellation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DiscardsLateResultOnLeaveUnchanged()
    {
        var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        var model = new TitleSuggestionViewModel("Task", (_, token) =>
        {
            observed = token;
            return response.Task;
        });
        var pending = model.GenerateAsync();
        model.Cancel();
        response.SetResult("Late title");
        await pending;
        await Assert.That(observed.IsCancellationRequested).IsTrue();
        await Assert.That(model.CanApply).IsFalse();
        await Assert.That(model.Output).IsEqualTo(string.Empty);
        await Assert.That(model.Accept()).IsNull();
    }

    /// <summary>An unavailable orchestrator leaves no title to apply or automatic retry.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HandlesUnavailableOrchestrator()
    {
        var count = 0;
        var model = new TitleSuggestionViewModel("Task", (_, _) =>
        {
            count++;
            throw new InvalidOperationException("Private provider diagnostic");
        });
        await model.GenerateAsync();
        await model.GenerateAsync();
        await Assert.That(model.Status).Contains("unavailable");
        await Assert.That(model.Status.Contains("Private", StringComparison.Ordinal)).IsFalse();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(model.CanApply).IsFalse();
    }

    /// <summary>Invalid generated text remains editable and cannot rename a task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RequiresValidSingleLineTitle()
    {
        var model = new TitleSuggestionViewModel("Task", static (_, _) => Task.FromResult("Line one\nLine two"));
        await model.GenerateAsync();
        await Assert.That(model.Accept()).IsNull();
        const int TooLong = 81;
        model.Output = new('x', TooLong);
        await Assert.That(model.Accept()).IsNull();
        model.Output = string.Empty;
        await Assert.That(model.CanApply).IsFalse();
    }

    /// <summary>Recognizable credentials are removed before asking the task orchestrator.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RedactsPromptCredentials()
    {
        var sent = string.Empty;
        const int CredentialLength = 25;
        var credential = $"sk-{new string('a', CredentialLength)}";
        var model = new TitleSuggestionViewModel($"Fix authentication {credential}", (prompt, _) =>
        {
            sent = prompt;
            return Task.FromResult("Fix authentication");
        });
        await model.GenerateAsync();
        await Assert.That(sent.Contains(credential, StringComparison.Ordinal)).IsFalse();
        await Assert.That(sent).Contains("[REDACTED]");
    }
}
