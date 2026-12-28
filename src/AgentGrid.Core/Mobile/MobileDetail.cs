// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Mobile;

/// <summary>Describes the current task and the first pending request.</summary>
/// <param name="Task">Task summary.</param>
/// <param name="Answer">Current response.</param>
/// <param name="Revision">Approval revision.</param>
/// <param name="Questions">Questions in the displayed order.</param>
/// <param name="Files">Changed workspace paths.</param>
internal sealed record MobileDetail(MobileTask Task, string Answer, string Revision, MobileQuestion[] Questions, string[] Files);
