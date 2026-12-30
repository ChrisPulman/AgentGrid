// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.Services.Dictation;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks local recognition setup without opening an audio device.</summary>
internal sealed class WhisperSetupTests
{
    /// <summary>Recognizer name passed to the test runner.</summary>
    private const string ProgramName = "whisper-cli";

    /// <summary>Missing tools and missing or relative models fail before capture.</summary>
    /// <returns>The refusal assertions.</returns>
    [Test]
    internal async Task RejectsMissingSetup()
    {
        using var folder = new TestFolder();
        await Assert.That(() => WhisperSetup.Resolve(null, null, folder.Path)).Throws<DictationSetupException>();
        await Assert.That(() => WhisperSetup.Resolve(ProgramName, null, folder.Path)).Throws<DictationSetupException>();
        await Assert.That(() => WhisperSetup.Resolve(ProgramName, "relative.bin", folder.Path)).Throws<DictationSetupException>();
    }

    /// <summary>The default model is in the user home and explicit overrides retain priority.</summary>
    /// <returns>The resolved model assertions.</returns>
    [Test]
    internal async Task ResolvesDefaultAndOverride()
    {
        using var folder = new TestFolder();
        var modelDirectory = Path.Combine(folder.Path, ".agentgrid");
        _ = Directory.CreateDirectory(modelDirectory);
        var defaultModel = Path.Combine(modelDirectory, "ggml-base.bin");
        await File.WriteAllTextAsync(defaultModel, "model");
        await Assert.That(WhisperSetup.Resolve(ProgramName, null, folder.Path).Model).IsEqualTo(defaultModel);
        var explicitModel = Path.Combine(folder.Path, "custom.bin");
        await File.WriteAllTextAsync(explicitModel, "model");
        await Assert.That(WhisperSetup.Resolve(ProgramName, explicitModel, folder.Path).Model).IsEqualTo(explicitModel);
        await Assert.That(() => WhisperSetup.Resolve(ProgramName, Path.Combine(folder.Path, "missing.bin"), folder.Path)).Throws<DictationSetupException>();
    }

    /// <summary>Only a successful help invocation permits recording to proceed.</summary>
    /// <returns>The probe assertions.</returns>
    [Test]
    internal async Task RequiresSuccessfulHelp()
    {
        string? requestedProgram = null;
        await WhisperSetup.CheckAsync(ProgramName, CancellationToken.None, (program, _) =>
        {
            requestedProgram = program;
            return Task.FromResult(0);
        });
        await Assert.That(requestedProgram).IsEqualTo(ProgramName);
        await Assert.That(static () => WhisperSetup.CheckAsync(ProgramName, CancellationToken.None, static (_, _) => Task.FromResult(1))).Throws<DictationSetupException>();
        await Assert.That(static () => WhisperSetup.CheckAsync(ProgramName, CancellationToken.None, static (_, _) => throw new Win32Exception())).Throws<DictationSetupException>();
    }

    /// <summary>Cancellation aborts setup without starting any capture.</summary>
    /// <returns>The cancellation assertion.</returns>
    [Test]
    internal async Task PreservesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(() => WhisperSetup.CheckAsync(ProgramName, cancellation.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>An unresponsive recognizer cannot leave dictation waiting indefinitely.</summary>
    /// <returns>The bounded failure assertion.</returns>
    [Test]
    internal async Task RejectsHangingHelp()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Assert.That(() => WhisperSetup.CheckAsync(ProgramName, CancellationToken.None, (_, _) => pending.Task)).Throws<DictationSetupException>();
        }
        finally
        {
            _ = pending.TrySetResult(0);
        }
    }

    /// <summary>Actual process startup failures become actionable setup failures.</summary>
    /// <returns>The startup failure assertion.</returns>
    [Test]
    internal async Task RejectsMissingExecutable()
    {
        using var folder = new TestFolder();
        await Assert.That(() => WhisperSetup.CheckAsync(Path.Combine(folder.Path, "missing-whisper-cli"), CancellationToken.None)).Throws<DictationSetupException>();
    }
}
