// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Automation;

/// <summary>Validated signed event fields, excluding untrusted descriptions.</summary>
/// <param name="Repository">Repository full name.</param>
/// <param name="Action">Signed event action.</param>
/// <param name="Number">Issue or pull request number, or zero for checks.</param>
/// <param name="Commit">Check head commit.</param>
/// <param name="Check">Check name.</param>
/// <param name="Conclusion">Completed check conclusion.</param>
/// <param name="Digest">SHA256 digest of the exact signed bytes.</param>
internal sealed record HookData(string Repository, string Action, int Number, string Commit, string Check, string Conclusion, string Digest);
