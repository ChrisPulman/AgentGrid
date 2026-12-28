// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Verifies inert mathematics parsing and source preservation.</summary>
internal sealed class MathParserTests
{
    /// <summary>A depth exceeding the parser budget.</summary>
    private const int HostileDepth = 64;

    /// <summary>An atom count exceeding the parser budget.</summary>
    private const int HostileAtoms = 2048;

    /// <summary>A document exceeding its size budget.</summary>
    private const int HostileDocument = 100_001;

    /// <summary>Supported expressions produce layout trees.</summary>
    /// <param name="source">The expression.</param>
    /// <param name="kind">The first layout operation.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(@"\frac{a+1}{\sqrt{b}}", MathKind.Fraction)]
    [Arguments(@"\sqrt{x}", MathKind.Root)]
    [Arguments("x^{2}", MathKind.Superscript)]
    [Arguments("a_i", MathKind.Subscript)]
    [Arguments(@"\alpha+\sum", MathKind.Text)]
    internal async Task Supported(string source, MathKind kind)
    {
        var node = MathParser.Parse(source);
        await Assert.That(node).IsNotNull();
        await Assert.That(node!.Children[0].Kind).IsEqualTo(kind);
    }

    /// <summary>Malformed or unsupported input always falls back to the complete original.</summary>
    /// <param name="source">The unsupported expression.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments(@"\frac{x}")]
    [Arguments(@"\sqrt x")]
    [Arguments(@"\input{file}")]
    [Arguments(@"\href{https://example.com}{x}")]
    [Arguments("{x")]
    [Arguments("x}")]
    [Arguments("x^")]
    [Arguments("x^^2")]
    internal async Task Unsupported(string source) => await Assert.That(MathParser.Parse(source)).IsNull();

    /// <summary>Length, depth and atom budgets reject hostile inputs.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task Bounded()
    {
        await Assert.That(MathParser.Parse(new('x', MathParser.MaximumLength + 1))).IsNull();
        await Assert.That(MathParser.Parse($"{new string('{', HostileDepth)}x{new string('}', HostileDepth)}")).IsNull();
        await Assert.That(MathParser.Parse(new('x', HostileAtoms))).IsNull();
    }

    /// <summary>Delimiters are recognized while literal code and escaped dollars remain prose.</summary>
    /// <param name="source">The message.</param>
    /// <param name="count">The expression count.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("The value $x^2$ is positive.", 1)]
    [Arguments(@"\(x\) and \[y\]", 2)]
    [Arguments("$$x$$", 1)]
    [Arguments(@"Cost \$5 and `$x$`", 0)]
    [Arguments("```tex\n$x$\n```", 0)]
    [Arguments("~~~tex\n$x$\n~~~", 0)]
    [Arguments("An unfinished $x", 0)]
    internal async Task Delimiters(string source, int count)
    {
        var fragments = MathDocument.Read(source);
        var expressions = 0;
        var original = new System.Text.StringBuilder();
        foreach (var fragment in fragments)
        {
            _ = original.Append(fragment.Source);
            expressions += fragment.Expression is null ? 0 : 1;
        }

        await Assert.That(expressions).IsEqualTo(count);
        await Assert.That(original.ToString()).IsEqualTo(source);
    }

    /// <summary>Display delimiters retain their layout intent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task Display()
    {
        await Assert.That(MathDocument.Read("$$x$$")[0].IsDisplay).IsTrue();
        await Assert.That(MathDocument.Read(@"\[x\]")[0].IsDisplay).IsTrue();
        await Assert.That(MathDocument.Read("$x$")[0].IsDisplay).IsFalse();
        await Assert.That(MathDocument.Read(new('x', HostileDocument))[0].Expression).IsNull();
    }
}
