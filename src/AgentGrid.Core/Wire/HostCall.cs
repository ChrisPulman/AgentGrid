// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Names a request that a host answers.</summary>
internal enum HostCall
{
    /// <summary>Not a request.</summary>
    None = 0,

    /// <summary>Works with a project folder.</summary>
    Project = 1,

    /// <summary>Asks whether the host has a file.</summary>
    FindFile = 2,

    /// <summary>Sends a part of a file.</summary>
    PutFile = 3,

    /// <summary>Fetches a part of a file.</summary>
    GetFile = 4,

    /// <summary>Asks which states of a project the host has.</summary>
    ListCommits = 5,

    /// <summary>Gives the host a state of a project.</summary>
    ImportCommit = 6,

    /// <summary>Asks for what a run changed in its copy of the project.</summary>
    ExportRun = 7,

    /// <summary>Asks which known agents the host does not have.</summary>
    ListOffers = 8,

    /// <summary>Installs one of them.</summary>
    InstallAgent = 9,

    /// <summary>Offers a version of AgentGrid. The form of this request and of the ones for files never changes, so that a host with an older protocol can be updated.</summary>
    OfferUpdate = 10,

    /// <summary>Looks for agents again and answers when that is done.</summary>
    FindAgents = 11,

    /// <summary>Installs the newest version of an agent that the host has.</summary>
    UpdateAgent = 12,

    /// <summary>Reads or sets up the private network of the host.</summary>
    Tailnet = 13,

    /// <summary>Uses the scoped memory of an existing task.</summary>
    Memory = 14,

    /// <summary>Directs input or an interrupt to a live provider child.</summary>
    NativeChild = 15,

    /// <summary>Controls a terminal authorized by the node owner.</summary>
    Terminal = 16,

    /// <summary>Runs or polls an explicitly approved cell in an owner-authorized kernel.</summary>
    Notebook = 17,

    /// <summary>Manages scoped bot identities on the selected node.</summary>
    Bots = 18,

    /// <summary>Appends a uniquely identified turn to a conversation owned by this Master.</summary>
    ContinueThread = 19,

    /// <summary>Starts a read-only task for a consented external client.</summary>
    StartExternal = 20,

    /// <summary>Confirms an emulator choice on a live task owned by the calling Master.</summary>
    SelectTaskDevice = 21,
}
