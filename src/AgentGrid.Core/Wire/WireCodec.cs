// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;

namespace AgentGrid.Core.Wire;

/// <summary>Writes and reads the contracts that cross a link.</summary>
internal static class WireCodec
{
    /// <summary>The scale that keeps one decimal of a percentage.</summary>
    private const double PercentScale = 10;

    /// <summary>The last second of the year 9999.</summary>
    private const long MaxTime = 253_402_300_799;

    /// <summary>Writes credentials.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The credentials.</param>
    internal static void WriteGreeting(FrameBuffer buffer, Greeting value)
    {
        buffer.WriteCount(value.Version);
        buffer.WriteBoolean(value.IsPairing);
        buffer.WriteString(value.Credential);
        buffer.WriteString(value.MasterName);
        buffer.WriteGuid(value.LinkId);
    }

    /// <summary>Reads credentials.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The credentials.</returns>
    internal static Greeting ReadGreeting(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return new(reader.ReadNumber(), reader.ReadBoolean(), reader.ReadString(), reader.ReadString(), reader.ReadGuid());
    }

    /// <summary>Writes the answer to accepted credentials.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The answer.</param>
    internal static void WriteAcceptance(FrameBuffer buffer, Acceptance value)
    {
        buffer.WriteGuid(value.Node.Id);
        buffer.WriteString(value.Node.Name);
        buffer.WriteString(value.Node.Platform);
        buffer.WriteString(value.Node.Version);
        WriteStrings(buffer, value.Node.Addresses);
        buffer.WriteString(value.Token);

        // Older masters do not read the rest. Everything up to here keeps its form for good, because every later version reads it.
        buffer.WriteCount(value.Protocol);
        buffer.WriteString(value.Proof);
        buffer.WriteString(value.Node.Cloud);
    }

    /// <summary>Reads the answer to accepted credentials.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The answer.</returns>
    internal static Acceptance ReadAcceptance(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        var node = new NodeIdentity(reader.ReadGuid(), reader.ReadString(), reader.ReadString(), reader.ReadString(), ReadStrings(ref reader));
        var answer = new Acceptance(node, reader.ReadString(), reader.HasMore ? reader.ReadNumber() : ProtocolLimits.Version) { Proof = reader.HasMore ? reader.ReadString() : string.Empty };
        return answer with { Node = node with { Cloud = reader.HasMore ? reader.ReadString() : string.Empty } };
    }

    /// <summary>Writes how far an update is.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The status.</param>
    internal static void WriteUpdate(FrameBuffer buffer, UpdateStatus value)
    {
        buffer.WriteCount((int)value.State);
        buffer.WriteString(value.Version);
        buffer.WriteString(value.Problem);
        WriteStrings(buffer, value.Missing);
    }

    /// <summary>Reads how far an update is.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The status.</returns>
    internal static UpdateStatus ReadUpdate(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return new((UpdateState)reader.ReadNumber(), reader.ReadString(), reader.ReadString(), ReadStrings(ref reader));
    }

    /// <summary>Writes the offer of a version.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The offer.</param>
    internal static void WriteOffer(FrameBuffer buffer, UpdateOffer value)
    {
        buffer.WriteCount((int)value.Wish);
        buffer.WriteRaw(value.Package);
    }

    /// <summary>Reads the offer of a version.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The offer.</returns>
    internal static UpdateOffer ReadOffer(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return new((UpdateWish)reader.ReadNumber(), reader.ReadRest().ToArray());
    }

    /// <summary>Writes where a node can be reached.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The addresses.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteAddresses(FrameBuffer buffer, string[] value) => WriteStrings(buffer, value);

    /// <summary>Reads where a node can be reached.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The addresses.</returns>
    internal static string[] ReadAddresses(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return ReadStrings(ref reader);
    }

    /// <summary>Writes installed agents.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The agents.</param>
    internal static void WriteCatalog(FrameBuffer buffer, AgentInstallation[] value)
    {
        buffer.WriteCount(value.Length);
        foreach (var item in value)
        {
            buffer.WriteString(item.Id);
            buffer.WriteCount((int)item.Kind);
            buffer.WriteString(item.Name);
            buffer.WriteString(item.Version);
            buffer.WriteString(item.Problem);
            buffer.WriteInt64(item.LimitedUntil == default ? 0 : item.LimitedUntil.ToUnixTimeSeconds());
            buffer.WriteCount(item.Models.Length);
            foreach (var model in item.Models)
            {
                WriteModel(buffer, model);
            }

            WriteSkills(buffer, item.Skills);
            WriteStrings(buffer, item.Servers);
        }

        // Older versions do not read the rest.
        foreach (var item in value)
        {
            buffer.WriteCount((int)item.Account);
        }

        foreach (var item in value)
        {
            WriteDetails(buffer, item);
        }

        foreach (var item in value)
        {
            WriteUsage(buffer, item.Usage);
        }

        foreach (var item in value)
        {
            buffer.WriteBoolean(item.IsHosted);
        }

        WriteCommands(buffer, value);
    }

    /// <summary>Reads installed agents.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The agents.</returns>
    internal static AgentInstallation[] ReadCatalog(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        var items = new AgentInstallation[reader.ReadCount()];
        for (var index = 0; index < items.Length; index++)
        {
            var id = reader.ReadString();
            var kind = (AgentKind)reader.ReadNumber();
            var name = reader.ReadString();
            var version = reader.ReadString();
            var problem = reader.ReadString();
            var limitedUntil = ReadTime(ref reader);
            var models = new ModelInfo[reader.ReadCount()];
            for (var model = 0; model < models.Length; model++)
            {
                models[model] = ReadModel(ref reader);
            }

            items[index] = new(id, kind, name, version, problem, models, limitedUntil) { Skills = ReadSkills(ref reader), Servers = ReadStrings(ref reader) };
        }

        ReadCatalogExtensions(ref reader, items);
        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { Commands = ReadSkills(ref reader) };
        }

        return items;
    }

    /// <summary>Writes a node's load.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The load.</param>
    internal static void WriteStatus(FrameBuffer buffer, in NodeStatus value)
    {
        buffer.WriteCount((int)(value.CpuPercent * PercentScale));
        buffer.WriteInt64(value.TotalMemory);
        buffer.WriteInt64(value.AvailableMemory);
        buffer.WriteCount(value.Running);
        buffer.WriteCount(value.Queued);
        buffer.WriteCount(value.Capacity);
        buffer.WriteCount((int)value.Pressure);
        buffer.WriteCount(value.MaxAgents);
        buffer.WriteInt64(value.Disk.Total);
        buffer.WriteInt64(value.Disk.Free);
        buffer.WriteCount((int)value.Disk.State);
    }

    /// <summary>Reads a node's load.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The load.</returns>
    internal static NodeStatus ReadStatus(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return new(
            reader.ReadNumber() / PercentScale,
            reader.ReadInt64(),
            reader.ReadInt64(),
            reader.ReadNumber(),
            reader.ReadNumber(),
            reader.ReadNumber(),
            (HostPressure)reader.ReadNumber(),
            reader.HasMore ? reader.ReadNumber() : 0) { Disk = reader.HasMore ? new(reader.ReadInt64(), reader.ReadInt64(), (DiskState)reader.ReadNumber()) : default };
    }

    /// <summary>Writes limits.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The limits.</param>
    internal static void WriteLimits(FrameBuffer buffer, NodeLimits value)
    {
        buffer.WriteCount(value.MaxAgents);
        buffer.WriteCount(value.MaxCpuPercent);
        buffer.WriteCount(value.ReserveMemoryMegabytes);
        buffer.WriteCount(value.AgentMemoryMegabytes);
        buffer.WriteCount((int)value.MaxPermission);
    }

    /// <summary>Reads limits.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The limits.</returns>
    internal static NodeLimits ReadLimits(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        return new(reader.ReadNumber(), reader.ReadNumber(), reader.ReadNumber(), reader.ReadNumber(), ReadPermission(ref reader));
    }

    /// <summary>Writes a run request.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The request.</param>
    internal static void WriteRequest(FrameBuffer buffer, RunRequest value)
    {
        buffer.WriteGuid(value.RunId);
        buffer.WriteString(value.InstallationId);
        buffer.WriteString(value.AgentName);
        buffer.WriteString(value.Model);
        buffer.WriteString(value.Effort);
        buffer.WriteCount((int)value.Permission);
        buffer.WriteString(value.WorkingDirectory);
        buffer.WriteString(value.Instructions);
        buffer.WriteString(value.Prompt);
        buffer.WriteString(value.SessionId);
        buffer.WriteGuid(value.TaskId);
        buffer.WriteCount(value.Epoch);
        buffer.WriteGuid(value.ProjectId);
        buffer.WriteString(value.Commit);
        buffer.WriteCount(value.Attachments.Length);
        foreach (var attachment in value.Attachments)
        {
            buffer.WriteString(attachment.Hash);
            buffer.WriteString(attachment.Name);
            buffer.WriteString(attachment.MediaType);
            buffer.WriteInt64(attachment.Size);
        }

        // Older versions do not read the rest.
        buffer.WriteGuid(value.MasterHostId);
        buffer.WriteBoolean(value.IsUltracode);
        buffer.WriteBoolean(value.SharedMemory);
        buffer.WriteBoolean(value.AllowCloudMemory);
        if (value.SharedMemory)
        {
            buffer.WriteGuid(value.MemoryBinding.Id);
            buffer.WriteGuid(value.MemoryBinding.Owner);
            buffer.WriteCount(value.MemoryBinding.Generation);
            buffer.WriteGuid(value.MemoryBinding.Project);
        }

        WriteTarget(buffer, value);
    }

    /// <summary>Reads a run request.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The request.</returns>
    internal static RunRequest ReadRequest(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        var request = new RunRequest(
            reader.ReadGuid(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            ReadPermission(ref reader),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadGuid(),
            reader.ReadNumber())
        { ProjectId = reader.ReadGuid(), Commit = reader.ReadString(), Attachments = ReadAttachments(ref reader) };
        request = reader.HasMore ? request with { MasterHostId = reader.ReadGuid() } : request;
        request = reader.HasMore ? request with { IsUltracode = reader.ReadBoolean() } : request;
        request = reader.HasMore ? request with { SharedMemory = reader.ReadBoolean(), AllowCloudMemory = reader.ReadBoolean() } : request;
        request = request.SharedMemory
            ? request with { MemoryBinding = new(reader.ReadGuid(), reader.ReadGuid(), reader.ReadNumber(), reader.ReadGuid()) }
            : request;
        request = reader.HasMore ? request with { ProviderCommand = reader.ReadString() } : request;
        request = reader.HasMore ? request with { ToolProjectId = reader.ReadGuid() } : request;
        return reader.HasMore ? ReadTarget(ref reader, request) : request;
    }

    /// <summary>Writes remembered runs.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The runs.</param>
    internal static void WriteRuns(FrameBuffer buffer, RunSummary[] value)
    {
        buffer.WriteCount(value.Length);
        foreach (var item in value)
        {
            buffer.WriteGuid(item.RunId);
            buffer.WriteBoolean(item.IsTask);
            buffer.WriteGuid(item.LogId);
            buffer.WriteCount(item.Epoch);
            buffer.WriteCount((int)item.Phase);
            buffer.WriteString(item.Prompt);
        }

        // Older versions do not read the rest.
        foreach (var item in value)
        {
            buffer.WriteString(item.Leader);
            WriteProject(buffer, item.Project);
        }

        foreach (var item in value)
        {
            buffer.WriteGuid(item.PreviousId);
            buffer.WriteGuid(item.OrderId);
        }

        foreach (var item in value)
        {
            buffer.WriteGuid(item.BranchSourceId);
        }

        // Append an optional tail. Old readers stop at the branch identifiers.
        if (!Array.Exists(value, static item => item.Route is not null || item.Device is not null || item.ConfirmedDevice is not null))
        {
            return;
        }

        foreach (var item in value)
        {
            buffer.WriteBoolean(item.Route is not null);
            if (item.Route is not { } route)
            {
                continue;
            }

            buffer.WriteGuid(route.HostId);
            buffer.WriteString(route.InstallationId);
            buffer.WriteString(route.Model);
            buffer.WriteString(route.Effort);
        }

        // Preserve the complete route prefix for readers that predate task devices.
        WriteRunDevices(buffer, value, confirmed: false);
        WriteRunDevices(buffer, value, confirmed: true);
    }

    /// <summary>Reads remembered runs.</summary>
    /// <param name="payload">The payload.</param>
    /// <returns>The runs.</returns>
    internal static RunSummary[] ReadRuns(ReadOnlySpan<byte> payload)
    {
        var reader = new WireReader(payload);
        var items = new RunSummary[reader.ReadCount()];
        for (var index = 0; index < items.Length; index++)
        {
            items[index] = new(reader.ReadGuid(), reader.ReadBoolean(), reader.ReadGuid(), reader.ReadNumber(), (RunPhase)reader.ReadNumber(), reader.ReadString());
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { Leader = reader.ReadString(), Project = ReadProject(ref reader) };
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { PreviousId = reader.ReadGuid(), OrderId = reader.ReadGuid() };
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { BranchSourceId = reader.ReadGuid() };
        }

        ReadRoutes(ref reader, items);
        ReadRunDevices(ref reader, items, confirmed: false);
        ReadRunDevices(ref reader, items, confirmed: true);
        return items;
    }

    /// <summary>Writes a list of texts.</summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="values">The texts.</param>
    internal static void WriteStrings(FrameBuffer buffer, string[] values)
    {
        buffer.WriteCount(values.Length);
        foreach (var value in values)
        {
            buffer.WriteString(value);
        }
    }

    /// <summary>Reads a list of texts.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The texts.</returns>
    internal static string[] ReadStrings(ref WireReader reader)
    {
        var values = new string[reader.ReadCount()];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = reader.ReadString();
        }

        return values;
    }

    /// <summary>Writes what an agent wants to know. Older versions do not read it.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="questions">The questions.</param>
    internal static void WriteQuestions(FrameBuffer buffer, AgentQuestion[] questions)
    {
        buffer.WriteCount(questions.Length);
        foreach (var question in questions)
        {
            buffer.WriteString(question.Title);
            buffer.WriteString(question.Text);
            buffer.WriteBoolean(question.IsMultiple);
            buffer.WriteCount(question.Options.Length);
            foreach (var option in question.Options)
            {
                buffer.WriteString(option.Label);
                buffer.WriteString(option.Description);
            }
        }
    }

    /// <summary>Reads what an agent wants to know.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The questions, or none when an older version sent the message.</returns>
    internal static AgentQuestion[] ReadQuestions(ref WireReader reader)
    {
        var questions = new AgentQuestion[reader.HasMore ? reader.ReadCount() : 0];
        for (var index = 0; index < questions.Length; index++)
        {
            var (title, text, isMultiple) = (reader.ReadString(), reader.ReadString(), reader.ReadBoolean());
            var options = new QuestionOption[reader.ReadCount()];
            for (var option = 0; option < options.Length; option++)
            {
                options[option] = new(reader.ReadString(), reader.ReadString());
            }

            questions[index] = new(title, text, isMultiple, options);
        }

        return questions;
    }

    /// <summary>Reads the user's answer to a question.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The answer.</returns>
    internal static RunAnswer ReadAnswer(ref WireReader reader) => new(reader.ReadBoolean(), reader.HasMore ? ReadStrings(ref reader) : []);

    /// <summary>Writes attached files.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="attachments">The files.</param>
    internal static void WriteAttachments(FrameBuffer buffer, Attachment[] attachments)
    {
        buffer.WriteCount(attachments.Length);
        foreach (var attachment in attachments)
        {
            buffer.WriteString(attachment.Hash);
            buffer.WriteString(attachment.Name);
            buffer.WriteString(attachment.MediaType);
            buffer.WriteInt64(attachment.Size);
        }
    }

    /// <summary>Reads optional files appended to a steering message.</summary>
    /// <param name="reader">The message.</param>
    /// <returns>The files, or an empty array for text-only messages.</returns>
    internal static Attachment[] ReadSteeringFiles(ref WireReader reader) => reader.HasMore ? ReadAttachments(ref reader) : [];

    /// <summary>Appends optional command, project, device and deadline fields in wire order.</summary>
    /// <param name="buffer">The destination.</param>
    /// <param name="value">The run request.</param>
    private static void WriteTarget(FrameBuffer buffer, RunRequest value)
    {
        var hasTarget = value.Device is not null || value.StartByUtc.HasValue;
        var hasProject = value.ToolProjectId != Guid.Empty || hasTarget;
        if (value.ProviderCommand.Length > 0 || hasProject)
        {
            buffer.WriteString(value.ProviderCommand);
        }

        if (hasProject)
        {
            buffer.WriteGuid(value.ToolProjectId);
        }

        if (!hasTarget)
        {
            return;
        }

        var device = value.Device ?? new(Guid.Empty, string.Empty);
        buffer.WriteGuid(device.HostId);
        buffer.WriteString(device.TargetId);
        if (value.StartByUtc is { } deadline)
        {
            buffer.WriteInt64(deadline.UtcTicks);
        }
    }

    /// <summary>Reads the optional emulator and latest safe start, preserving older device-only messages.</summary>
    /// <param name="reader">The message.</param>
    /// <param name="request">The original fields.</param>
    /// <returns>The complete run request.</returns>
    /// <exception cref="InvalidDataException">The deadline is invalid.</exception>
    private static RunRequest ReadTarget(ref WireReader reader, RunRequest request)
    {
        var host = reader.ReadGuid();
        var target = reader.ReadString();
        if (host != Guid.Empty || target.Length > 0)
        {
            request = request with { Device = new(host, target) };
        }

        if (!reader.HasMore)
        {
            return request;
        }

        var ticks = reader.ReadInt64();
        return ticks >= 0 && ticks <= DateTimeOffset.MaxValue.Ticks
            ? request with { StartByUtc = new DateTimeOffset(ticks, TimeSpan.Zero) }
            : throw new InvalidDataException("Invalid run start deadline.");
    }

    /// <summary>Writes the optional task device tail.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The runs in wire order.</param>
    /// <param name="confirmed">Whether to write live choices instead of original constraints.</param>
    private static void WriteRunDevices(FrameBuffer buffer, RunSummary[] value, bool confirmed)
    {
        if (!Array.Exists(value, static item => item.ConfirmedDevice is not null)
            && (confirmed || !Array.Exists(value, static item => item.Device is not null)))
        {
            return;
        }

        foreach (var item in value)
        {
            var device = confirmed ? item.ConfirmedDevice : item.Device;
            buffer.WriteBoolean(device is not null);
            if (device is null)
            {
                continue;
            }

            buffer.WriteGuid(device.HostId);
            buffer.WriteString(device.TargetId);
        }
    }

    /// <summary>Reads the optional task device tail.</summary>
    /// <param name="reader">The remaining payload.</param>
    /// <param name="items">The runs in wire order.</param>
    /// <param name="confirmed">Whether this tail contains live choices.</param>
    private static void ReadRunDevices(ref WireReader reader, RunSummary[] items, bool confirmed)
    {
        if (!reader.HasMore)
        {
            return;
        }

        for (var index = 0; index < items.Length; index++)
        {
            if (!reader.ReadBoolean())
            {
                continue;
            }

            var device = new TaskDevice(reader.ReadGuid(), reader.ReadString());
            items[index] = confirmed ? items[index] with { ConfirmedDevice = device } : items[index] with { Device = device };
        }
    }

    /// <summary>Applies the optional task routing extension.</summary>
    /// <param name="reader">The message.</param>
    /// <param name="items">The runs in wire order.</param>
    private static void ReadRoutes(ref WireReader reader, RunSummary[] items)
    {
        if (!reader.HasMore)
        {
            return;
        }

        for (var index = 0; index < items.Length; index++)
        {
            if (!reader.ReadBoolean())
            {
                continue;
            }

            items[index] = items[index] with { Route = new(reader.ReadGuid(), reader.ReadString(), reader.ReadString(), reader.ReadString()) };
        }
    }

    /// <summary>Writes a project.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="project">The project.</param>
    private static void WriteProject(FrameBuffer buffer, ProjectInfo? project)
    {
        buffer.WriteGuid(project?.Id ?? Guid.Empty);
        if (project is null)
        {
            return;
        }

        buffer.WriteString(project.Name);
        buffer.WriteString(project.Remote);
        buffer.WriteCount(project.Folders.Length);
        foreach (var folder in project.Folders)
        {
            buffer.WriteGuid(folder.HostId);
            buffer.WriteString(folder.Path);
        }
    }

    /// <summary>Reads a project.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The project, or <see langword="null"/>.</returns>
    private static ProjectInfo? ReadProject(ref WireReader reader)
    {
        var id = reader.ReadGuid();
        if (id == Guid.Empty)
        {
            return null;
        }

        var (name, remote) = (reader.ReadString(), reader.ReadString());
        var folders = new ProjectFolder[reader.ReadCount()];
        for (var index = 0; index < folders.Length; index++)
        {
            folders[index] = new(reader.ReadGuid(), reader.ReadString());
        }

        return new(id, name, remote, folders);
    }

    /// <summary>Reads a permission and rejects a value this version does not know.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The permission.</returns>
    /// <exception cref="InvalidDataException">The permission is unknown.</exception>
    private static PermissionLevel ReadPermission(ref WireReader reader)
    {
        var value = (PermissionLevel)reader.ReadNumber();
        return value is >= PermissionLevel.ReadOnly and <= PermissionLevel.Full
            ? value
            : throw new InvalidDataException("The message asks for an unknown permission.");
    }

    /// <summary>Reads skills.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The skills.</returns>
    private static SkillInfo[] ReadSkills(ref WireReader reader)
    {
        var skills = new SkillInfo[reader.ReadCount()];
        for (var index = 0; index < skills.Length; index++)
        {
            skills[index] = new(reader.ReadString(), reader.ReadString());
        }

        return skills;
    }

    /// <summary>Reads attached files.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The files.</returns>
    private static Attachment[] ReadAttachments(ref WireReader reader)
    {
        var attachments = new Attachment[reader.ReadCount()];
        for (var index = 0; index < attachments.Length; index++)
        {
            attachments[index] = new(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadInt64());
        }

        return attachments;
    }

    /// <summary>Writes what older versions do not know about an agent.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The agent.</param>
    private static void WriteDetails(FrameBuffer buffer, AgentInstallation value)
    {
        buffer.WriteString(value.NewVersion);
        buffer.WriteString(value.UpdateCommand);
        foreach (var model in value.Models)
        {
            buffer.WriteString(model.FullId);
            buffer.WriteString(model.DefaultEffort);
            buffer.WriteBoolean(model.HasUltracode);
        }
    }

    /// <summary>Reads what older versions do not know about an agent.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="value">The agent without it.</param>
    /// <returns>The agent.</returns>
    private static AgentInstallation ReadDetails(ref WireReader reader, AgentInstallation value)
    {
        var version = reader.ReadString();
        var command = reader.ReadString();
        for (var index = 0; index < value.Models.Length; index++)
        {
            value.Models[index] = value.Models[index] with { FullId = reader.ReadString(), DefaultEffort = reader.ReadString(), HasUltracode = reader.ReadBoolean() };
        }

        return value with { NewVersion = version, UpdateCommand = command };
    }

    /// <summary>Writes how much of the limits of an account is used.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The limits.</param>
    private static void WriteUsage(FrameBuffer buffer, UsageWindow[] value)
    {
        buffer.WriteCount(value.Length);
        foreach (var window in value)
        {
            buffer.WriteString(window.Name);
            buffer.WriteCount(window.Percent);
            buffer.WriteInt64(window.ResetsAt);
            buffer.WriteBoolean(window.IsForAll);
        }
    }

    /// <summary>Reads how much of the limits of an account is used.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The limits.</returns>
    private static UsageWindow[] ReadUsage(ref WireReader reader)
    {
        var windows = new UsageWindow[reader.ReadCount()];
        for (var index = 0; index < windows.Length; index++)
        {
            windows[index] = new(reader.ReadString(), Math.Min(reader.ReadNumber(), UsageWindow.Full), reader.ReadInt64(), reader.ReadBoolean());
        }

        return windows;
    }

    /// <summary>Writes a model.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="value">The model.</param>
    private static void WriteModel(FrameBuffer buffer, ModelInfo value)
    {
        buffer.WriteString(value.Id);
        buffer.WriteString(value.Name);
        buffer.WriteString(value.Description);
        buffer.WriteBoolean(value.IsDefault);
        WriteStrings(buffer, value.Efforts);
    }

    /// <summary>Reads a model.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The model.</returns>
    private static ModelInfo ReadModel(ref WireReader reader)
    {
        var id = reader.ReadString();
        var name = reader.ReadString();
        var description = reader.ReadString();
        return new(id, name, description, reader.ReadBoolean(), ReadStrings(ref reader));
    }

    /// <summary>Reads a time.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The time, or the default value.</returns>
    private static DateTimeOffset ReadTime(ref WireReader reader)
    {
        var seconds = reader.ReadInt64();
        return seconds is > 0 and < MaxTime ? DateTimeOffset.FromUnixTimeSeconds(seconds) : default;
    }

    /// <summary>Reads optional catalog sections published by newer hosts.</summary>
    /// <param name="reader">The remaining frame.</param>
    /// <param name="items">The installations in wire order.</param>
    private static void ReadCatalogExtensions(ref WireReader reader, AgentInstallation[] items)
    {
        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { Account = (AccountState)reader.ReadNumber() };
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = ReadDetails(ref reader, items[index]);
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { Usage = ReadUsage(ref reader) };
        }

        for (var index = 0; index < items.Length && reader.HasMore; index++)
        {
            items[index] = items[index] with { IsHosted = reader.ReadBoolean() };
        }
    }

    /// <summary>Appends a command catalog only when the provider advertises one.</summary>
    /// <param name="buffer">Destination.</param>
    /// <param name="items">Installations.</param>
    private static void WriteCommands(FrameBuffer buffer, AgentInstallation[] items)
    {
        if (!Array.Exists(items, static item => item.Commands.Length > 0))
        {
            return;
        }

        foreach (var item in items)
        {
            WriteSkills(buffer, item.Commands);
        }
    }

    /// <summary>Writes advertised skills or commands without local paths.</summary>
    /// <param name="buffer">Destination.</param>
    /// <param name="skills">Provider entries.</param>
    private static void WriteSkills(FrameBuffer buffer, SkillInfo[] skills)
    {
        buffer.WriteCount(skills.Length);
        foreach (var skill in skills)
        {
            buffer.WriteString(skill.Name);
            buffer.WriteString(skill.Description);
        }
    }
}
