// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Identifies the payload of a frame.</summary>
internal enum MessageKind
{
    /// <summary>Not a message.</summary>
    None = 0,

    /// <summary>Master to node: credentials.</summary>
    Hello = 1,

    /// <summary>Node to master: the credentials were accepted.</summary>
    Welcome = 2,

    /// <summary>Node to master: the credentials were refused.</summary>
    Refused = 3,

    /// <summary>Either way: keeps an idle link open.</summary>
    Ping = 4,

    /// <summary>Stranger to node: asks who is there. Older nodes close the connection.</summary>
    Who = 5,

    /// <summary>Node to stranger: its name and its platform.</summary>
    About = 6,

    /// <summary>Node to master: the installed agents and their models.</summary>
    Catalog = 10,

    /// <summary>Node to master: the current load.</summary>
    Status = 11,

    /// <summary>Node to master: the limits in force.</summary>
    Limits = 12,

    /// <summary>Node to master: the runs the node remembers.</summary>
    Runs = 13,

    /// <summary>Node to peer: answers a call.</summary>
    Reply = 14,

    /// <summary>Node to peer: everything up to a numbered <see cref="Confirm"/> has arrived and was handled.</summary>
    Confirmed = 15,

    /// <summary>Node to master: the addresses at which the node can be reached now. Older masters skip it.</summary>
    Addresses = 16,

    /// <summary>Node to master: how far its update is. Its form never changes. Older masters skip it.</summary>
    Update = 17,

    /// <summary>The scheduled tasks that the host starts for this master.</summary>
    Agenda = 18,

    /// <summary>Master to node: start a run.</summary>
    StartRun = 20,

    /// <summary>Master to node: stop a run.</summary>
    CancelRun = 21,

    /// <summary>Master to node: replay a run and follow it.</summary>
    AttachRun = 22,

    /// <summary>Master to node: answer an approval.</summary>
    ResolveApproval = 23,

    /// <summary>Master to node: change the limits.</summary>
    SetLimits = 24,

    /// <summary>Master to node: look for agents again.</summary>
    RefreshCatalog = 25,

    /// <summary>Master to node: forget a finished run.</summary>
    ForgetRun = 26,

    /// <summary>Master to host: lead a task.</summary>
    StartTask = 27,

    /// <summary>Master to host: the other hosts of the grid.</summary>
    SetGrid = 28,

    /// <summary>Host to host: the state of a task, so that another orchestrator can take over.</summary>
    Checkpoint = 29,

    /// <summary>Peer to node: asks for something and expects one reply.</summary>
    Call = 30,

    /// <summary>Peer to node: asks for a <see cref="Confirmed"/> with the same number.</summary>
    Confirm = 31,

    /// <summary>Gives a host the tasks it starts at set times.</summary>
    SetAgenda = 32,

    /// <summary>Gives an orchestrator what comes after a task.</summary>
    SetQueue = 33,

    /// <summary>Hold a task or one of its agent runs at the user's request.</summary>
    PauseRun = 34,

    /// <summary>Continue a previously paused task or agent run.</summary>
    ResumeRun = 35,

    /// <summary>Node to master: a run moved to another phase.</summary>
    RunPhase = 40,

    /// <summary>Node to master: streamed text.</summary>
    RunText = 41,

    /// <summary>Node to master: the agent used a tool.</summary>
    RunActivity = 42,

    /// <summary>Node to master: the agent asks for approval.</summary>
    RunApproval = 43,

    /// <summary>Node to master: an approval was answered.</summary>
    RunApprovalResolved = 44,

    /// <summary>Node to master: the conversation identifier.</summary>
    RunSession = 45,

    /// <summary>Node to master: token usage.</summary>
    RunUsage = 46,

    /// <summary>Host to master: an orchestrator gave a sub-task to a node.</summary>
    RunLane = 47,

    /// <summary>Host to follower: a run is still alive. It is not numbered and not replayed.</summary>
    RunProgress = 48,

    /// <summary>Master to node applies reviewed limits to a paused task and resumes it.</summary>
    SetTaskBudget = 160,

    /// <summary>Paired Master requests a dedicated preview connection.</summary>
    PreviewHello = 161,

    /// <summary>Requests a workspace inventory or approved port.</summary>
    PreviewRequest = 162,

    /// <summary>Returns inventory or switches the stream to service traffic.</summary>
    PreviewReady = 163,

    /// <summary>Master connects over a configured relay with its existing device credential.</summary>
    RelayHello = 164,

    /// <summary>Paired Master publishes a node-local browser request pipe.</summary>
    BrowserRequest = 165,

    /// <summary>Paired Master discovers or exclusively controls an approved test device.</summary>
    DeviceRequest = 166,

    /// <summary>Paired Master performs one shared-tool registry operation.</summary>
    SharedToolRequest = 167,

    /// <summary>Paired Master reads effective managed project settings.</summary>
    ManagedSettingsRequest = 168,

    /// <summary>Paired Master invokes one reviewed shared MCP tool.</summary>
    ReplyToolRequest = 169,
}
