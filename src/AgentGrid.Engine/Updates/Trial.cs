// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.Engine.Updates;

/// <summary>Finds out whether a version that has just been installed works.</summary>
internal static class Trial
{
    /// <summary>How long a new version has to work before the old one is given up.</summary>
    private static readonly TimeSpan _time = TimeSpan.FromSeconds(60);

    /// <summary>When a new version has to answer on its port.</summary>
    private static readonly TimeSpan _checkTime = TimeSpan.FromSeconds(20);

    /// <summary>How often to look after that whether the desktop application works as well.</summary>
    private static readonly TimeSpan _lookTime = TimeSpan.FromSeconds(2);

    /// <summary>Checks that the new version works, and keeps it then. Only the program that runs the node calls this.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="home">The node's folder.</param>
    /// <param name="cancellationToken">Ends with the node.</param>
    /// <returns>A task that ends when the new version is kept, or has to stop before that. It fails when the version does not work.</returns>
    /// <exception cref="InvalidOperationException">The version does not work.</exception>
    internal static async Task RunAsync(ProgramFolder program, string home, CancellationToken cancellationToken)
    {
        if (!program.IsOnTrial)
        {
            File.Delete(GetMark(home));
            return;
        }

        // The owner may choose another port in the meantime, but the node uses that only after its next start.
        var endpoint = NodeHost.ReadEndpoint(home);
        try
        {
            await Task.Delay(_checkTime, cancellationToken).ConfigureAwait(false);
            if (!await NodeHost.AnswersAsync(endpoint).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The node of the new version does not answer.");
            }

            for (var time = _checkTime; time < _time; time += _lookTime)
            {
                CheckApp(home);
                await Task.Delay(_lookTime, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            await program.ForgiveAsync().ConfigureAwait(false);
            return;
        }

        if (program.CanChange())
        {
            await program.ConfirmAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Notes that the desktop application of this version does not start here, for the program that runs the node.</summary>
    /// <param name="home">The node's folder.</param>
    internal static void BlameApp(string home)
    {
        try
        {
            File.WriteAllText(GetMark(home), ProgramVersion.Current);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Finds the file that says which version has a desktop application that does not start.</summary>
    /// <param name="home">The node's folder.</param>
    /// <returns>The path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetMark(string home) => Path.Combine(home, "app-failed");

    /// <summary>Makes sure that nobody has found the desktop application of this version broken.</summary>
    /// <param name="home">The node's folder.</param>
    /// <exception cref="InvalidOperationException">Somebody has.</exception>
    private static void CheckApp(string home)
    {
        var mark = GetMark(home);
        if (File.Exists(mark) && File.ReadAllText(mark) == ProgramVersion.Current)
        {
            throw new InvalidOperationException("The desktop application of the new version does not start.");
        }
    }
}
