// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads JSON arrays.</summary>
internal static class JsonLists
{
    /// <summary>Reads an array of text.</summary>
    /// <param name="array">A cursor on the array.</param>
    /// <returns>The text, which is empty when there is no array.</returns>
    internal static string[] ReadStrings(JsonCursor array)
    {
        var items = new List<string>();
        while (array.MoveNext(out var item))
        {
            items.Add(item.GetString());
        }

        return [.. items];
    }

    /// <summary>Reads one text property from each object in an array.</summary>
    /// <param name="array">A cursor on the array.</param>
    /// <param name="name">The property.</param>
    /// <returns>The text, which is empty when there is no array.</returns>
    internal static string[] ReadStrings(JsonCursor array, ReadOnlySpan<byte> name)
    {
        var items = new List<string>();
        while (array.MoveNext(out var item))
        {
            items.Add(item[name].GetString());
        }

        return [.. items];
    }
}
