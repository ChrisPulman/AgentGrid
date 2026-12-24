// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Holds a list of files together with the proof of who wrote it.</summary>
/// <param name="Content">The list as it was signed.</param>
/// <param name="Signature">The RSA signature of its SHA-256 hash.</param>
/// <param name="Certificates">The certificate that signed it, and then the ones that lead to its root.</param>
internal sealed record SignedList(byte[] Content, byte[] Signature, byte[][] Certificates);
