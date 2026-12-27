// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

// Run explicitly with dotnet run docs/examples/lifecycle-consumer.cs -- <outbox-file>
// Copy this example into an owner-controlled folder before customizing Handle.
const int MaxArguments = 2;

const int EventFields = 5;

const int AuditFields = 6;

const int KindIndex = 2;

if (args.Length is < 1 or > MaxArguments)
{
    WriteUsage(Console.Error);
    return 1;
}

var replayAudit = args.Length == MaxArguments && args[1] == "--audit";

var seen = new HashSet<string>(StringComparer.Ordinal);

var output = Console.Out;

foreach (var line in File.ReadLines(Path.GetFullPath(args[0])))
{
    var fields = line.Split('|');
    if (fields.Length != (replayAudit ? AuditFields : EventFields) || fields[0] != "v1" || !Guid.TryParse(fields[1], out _))
    {
        continue;
    }

    if (replayAudit && fields[EventFields] is not ("failed" or "timeout"))
    {
        continue;
    }

    var key = string.Join('|', fields, 0, EventFields);
    if (seen.Add(key))
    {
        Handle(output, fields[1], fields[KindIndex]);
    }
}

return 0;

// Replace this function with owner-reviewed integration code.
// Persist an event key in your integration before side effects when replaying the outbox.
static void Handle(TextWriter output, string taskId, string kind) => output.WriteLine($"Task {taskId} lifecycle {kind}");

static void WriteUsage(TextWriter writer) => writer.WriteLine("Supply the absolute path to the configured recipient log and optional --audit.");
