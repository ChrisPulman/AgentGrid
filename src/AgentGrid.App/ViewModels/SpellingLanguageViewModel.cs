// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a language that the prompt can be checked in.</summary>
/// <param name="Language">The language, such as en-GB.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsPicked">Whether it is used.</param>
internal sealed record SpellingLanguageViewModel(string Language, string Name, bool IsPicked);
