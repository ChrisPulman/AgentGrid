// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Maps an explicit allowlist of mathematical commands to Unicode.</summary>
internal static class MathSymbols
{
    /// <summary>The inert symbol allowlist.</summary>
    private static readonly Dictionary<string, string> _symbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ε",
        ["theta"] = "θ", ["lambda"] = "λ", ["mu"] = "μ", ["pi"] = "π", ["sigma"] = "σ",
        ["phi"] = "φ", ["omega"] = "ω", ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ",
        ["Lambda"] = "Λ", ["Sigma"] = "Σ", ["Phi"] = "Φ", ["Omega"] = "Ω", ["infty"] = "∞",
        ["times"] = "×", ["cdot"] = "·", ["div"] = "÷", ["pm"] = "±", ["mp"] = "∓",
        ["le"] = "≤", ["leq"] = "≤", ["ge"] = "≥", ["geq"] = "≥", ["ne"] = "≠", ["neq"] = "≠",
        ["approx"] = "≈", ["equiv"] = "≡", ["in"] = "∈", ["notin"] = "∉", ["subset"] = "⊂",
        ["subseteq"] = "⊆", ["cup"] = "∪", ["cap"] = "∩", ["emptyset"] = "∅", ["forall"] = "∀",
        ["exists"] = "∃", ["neg"] = "¬", ["land"] = "∧", ["lor"] = "∨", ["to"] = "→",
        ["rightarrow"] = "→", ["leftarrow"] = "←", ["Rightarrow"] = "⇒", ["leftrightarrow"] = "↔",
        ["sum"] = "∑", ["prod"] = "∏", ["int"] = "∫", ["partial"] = "∂", ["nabla"] = "∇",
        ["ldots"] = "…", ["cdots"] = "⋯", ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan",
        ["log"] = "log", ["ln"] = "ln", ["lim"] = "lim",
    };

    /// <summary>Looks up a supported symbol.</summary>
    /// <param name="command">The command without its slash.</param>
    /// <returns>The glyphs or null.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string? Find(string command) => _symbols.GetValueOrDefault(command);
}
