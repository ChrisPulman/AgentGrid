// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Declares the small permission-filtered MCP tool surface.</summary>
internal static partial class McpProtocol
{
    /// <summary>Approved project discovery.</summary>
    private const string Projects = "projects_list";

    /// <summary>New task launch.</summary>
    private const string Launch = "tasks_launch";

    /// <summary>Existing task message.</summary>
    private const string MessageTool = "tasks_message";

    /// <summary>Public event polling.</summary>
    private const string Events = "tasks_events";

    /// <summary>Project identity field.</summary>
    private const string ProjectId = "projectId";

    /// <summary>Task identity field.</summary>
    private const string TaskId = "taskId";

    /// <summary>Stable mutation identity field.</summary>
    private const string RequestId = "requestId";

    /// <summary>Prompt input field.</summary>
    private const string Prompt = "prompt";

    /// <summary>Event sequence field.</summary>
    private const string After = "after";

    /// <summary>JSON string type.</summary>
    private const string StringType = "string";

    /// <summary>Maximum prompt characters per request.</summary>
    private const int MaximumPrompt = 8000;

    /// <summary>Finds whether the dispatcher currently allows a known tool.</summary>
    /// <param name="json">Capability array.</param>
    /// <param name="name">Requested tool.</param>
    /// <returns>Whether the tool is permitted.</returns>
    private static bool Allowed(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() == name)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks exact tool fields including stable request identifiers.</summary>
    /// <param name="name">Tool name.</param>
    /// <param name="arguments">Client fields.</param>
    /// <returns>Whether the arguments match the published schema.</returns>
    private static bool Arguments(string name, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        return name switch
        {
            Projects => Count(arguments) == 0,
            Launch => MutationArguments(arguments, ProjectId),
            MessageTool => MutationArguments(arguments, TaskId),
            Events => EventArguments(arguments),
            _ => false,
        };
    }

    /// <summary>Validates the fields of a launch or message tool.</summary>
    /// <param name="arguments">Client fields.</param>
    /// <param name="scope">Project or task identity field.</param>
    /// <returns>Whether the mutation is valid.</returns>
    private static bool MutationArguments(JsonElement arguments, string scope)
    {
        const int fields = 3;
        return Count(arguments) == fields && Identity(arguments, scope) && Identity(arguments, RequestId)
            && Text(arguments, Prompt, out var prompt) && !string.IsNullOrWhiteSpace(prompt) && prompt.Length <= MaximumPrompt;
    }

    /// <summary>Validates an event cursor without accepting extra options.</summary>
    /// <param name="arguments">Client fields.</param>
    /// <returns>Whether the event request is valid.</returns>
    private static bool EventArguments(JsonElement arguments)
    {
        if (!Identity(arguments, TaskId))
        {
            return false;
        }

        if (!arguments.TryGetProperty(After, out var cursor))
        {
            return Count(arguments) == 1;
        }

        const int fields = 2;
        return Count(arguments) == fields && cursor.ValueKind == JsonValueKind.Number && cursor.TryGetInt32(out var after) && after >= 0;
    }

    /// <summary>Counts fields without allocating an enumerable.</summary>
    /// <param name="value">Object value.</param>
    /// <returns>Number of fields.</returns>
    private static int Count(JsonElement value)
    {
        var count = 0;
        foreach (var ignored in value.EnumerateObject())
        {
            count++;
        }

        return count;
    }

    /// <summary>Validates a nonempty UUID field.</summary>
    /// <param name="arguments">Client inputs.</param>
    /// <param name="name">Field name.</param>
    /// <returns>Whether the value is a UUID.</returns>
    private static bool Identity(JsonElement arguments, string name) =>
        Text(arguments, name, out var text) && Guid.TryParse(text, out var id) && id != Guid.Empty;

    /// <summary>Publishes only the known tools authorized for the current client.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="allowed">Current capability array.</param>
    private static void WriteTools(Utf8JsonWriter writer, string allowed)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("tools");
        foreach (var name in new[] { Projects, Launch, MessageTool, Events })
        {
            if (Allowed(allowed, name))
            {
                WriteTool(writer, name);
            }
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Writes one tool and its closed argument schema.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="name">Known tool.</param>
    private static void WriteTool(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject();
        writer.WriteString("name", name);
        writer.WriteString("description", Description(name));
        writer.WriteStartObject("inputSchema");
        writer.WriteString("type", "object");
        writer.WriteBoolean("additionalProperties", false);
        WriteProperties(writer, name);
        WriteRequired(writer, name);
        writer.WriteEndObject();
        writer.WriteStartObject("annotations");
        writer.WriteBoolean("readOnlyHint", name is Projects or Events);
        writer.WriteBoolean("destructiveHint", name is Launch or MessageTool);
        writer.WriteBoolean("openWorldHint", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Describes the concrete operation.</summary>
    /// <param name="name">Tool name.</param>
    /// <returns>The public description.</returns>
    private static string Description(string name) => name switch
    {
        Projects => "List projects the owner approved for this client.",
        Launch => "Launch a task using the approved project and permission. Reuse requestId when retrying.",
        MessageTool => "Send a prompt to a task owned by this client. Reuse requestId when retrying.",
        _ => "Poll retained public task events after an event sequence.",
    };

    /// <summary>Writes each accepted property.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="name">Tool name.</param>
    private static void WriteProperties(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartObject("properties");
        if (name != Projects)
        {
            Property(writer, name == Launch ? ProjectId : TaskId, StringType, true);
            if (name == Events)
            {
                Property(writer, After, "integer", false);
            }
            else
            {
                Property(writer, RequestId, StringType, true);
                Property(writer, Prompt, StringType, false);
            }
        }

        writer.WriteEndObject();
    }

    /// <summary>Writes a bounded property schema.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="name">Property name.</param>
    /// <param name="type">JSON type.</param>
    /// <param name="uuid">Whether the field is a UUID.</param>
    private static void Property(Utf8JsonWriter writer, string name, string type, bool uuid)
    {
        writer.WriteStartObject(name);
        writer.WriteString("type", type);
        if (uuid)
        {
            writer.WriteString("format", "uuid");
        }
        else if (name == After)
        {
            writer.WriteNumber("minimum", 0);
            writer.WriteNumber("maximum", int.MaxValue);
        }
        else
        {
            writer.WriteNumber("minLength", 1);
            writer.WriteNumber("maxLength", MaximumPrompt);
        }

        writer.WriteEndObject();
    }

    /// <summary>Writes required tool argument names.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="name">Tool name.</param>
    private static void WriteRequired(Utf8JsonWriter writer, string name)
    {
        writer.WriteStartArray("required");
        if (name != Projects)
        {
            writer.WriteStringValue(name == Launch ? ProjectId : TaskId);
            if (name != Events)
            {
                writer.WriteStringValue(RequestId);
                writer.WriteStringValue(Prompt);
            }
        }

        writer.WriteEndArray();
    }
}
