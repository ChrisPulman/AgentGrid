// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipelines;
using System.Text;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Stands in for a command line that reads its whole task from the input and then writes a line for each event.</summary>
/// <param name="work">Gets the events for a task.</param>
internal sealed class CloudAgent(Func<string, Task<string[]>> work)
{
    /// <summary>Gets the arguments of the last start.</summary>
    public string Arguments { get; private set; } = string.Empty;

    /// <summary>Gets the last task.</summary>
    public string Task { get; private set; } = string.Empty;

    /// <summary>Starts the command line.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The connection to it.</returns>
    internal AgentProcess Start(IEnumerable<string> arguments)
    {
        Arguments = string.Join(' ', arguments);
        var input = new Pipe();
        var output = new Pipe();
        _ = ServeAsync(input.Reader.AsStream(), output.Writer.AsStream());
        return new(input.Writer.AsStream(), output.Reader.AsStream());
    }

    /// <summary>Works on the task.</summary>
    /// <param name="input">The input.</param>
    /// <param name="output">The output.</param>
    /// <returns>A task that ends when all events are written.</returns>
    private async Task ServeAsync(Stream input, Stream output)
    {
        using var reader = new StreamReader(input, Encoding.UTF8);
        await using var target = output;
        Task = await reader.ReadToEndAsync();
        foreach (var line in await work(Task))
        {
            await target.WriteAsync(Encoding.UTF8.GetBytes($"{line}\n"));
        }
    }
}
