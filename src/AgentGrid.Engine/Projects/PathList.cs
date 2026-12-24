// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Hands any number of paths to Git in a file, because a command line has a limited length.</summary>
internal sealed class PathList : IDisposable
{
    /// <summary>The file with the paths.</summary>
    private readonly string _file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    /// <summary>Initializes a new instance of the <see cref="PathList"/> class.</summary>
    /// <param name="paths">The paths inside the repository.</param>
    public PathList(IEnumerable<string> paths)
    {
        var text = new StringBuilder();
        foreach (var path in paths)
        {
            // Brackets and stars in a name must not match other files.
            _ = text.Append(":(literal)").Append(path).Append('\0');
        }

        File.WriteAllText(_file, text.ToString());
        Arguments = [$"--pathspec-from-file={_file}", "--pathspec-file-nul"];
    }

    /// <summary>Gets the arguments that name the file.</summary>
    public string[] Arguments { get; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => File.Delete(_file);
}
