// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Updates;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests who may publish a version and what its list may contain.</summary>
internal sealed class UpdatePackageTests
{
    /// <summary>The list of the publisher is accepted, and says which files an installation needs.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ListOfThePublisherIsAccepted()
    {
        using var publisher = new TestPublisher();
        var files = TestPrograms.Describe();
        var package = publisher.Pack(TestPublisher.Newer, [.. files, TestPublisher.Describe("other-x64", ProgramFolder.NodeName, "other"u8)]);

        await Assert.That(package.Version).IsEqualTo(TestPublisher.Newer);
        await Assert.That(package.FindFiles(files[0].Platform, hasApp: true).Length).IsEqualTo(files.Length);
        await Assert.That(package.FindFiles(files[0].Platform, hasApp: false)).HasSingleItem();
        await Assert.That(package.FindFiles("unknown-x64", hasApp: true)).IsEmpty();
    }

    /// <summary>Nobody else can publish a version, whatever is missing: the authority, the name or the purpose of the certificate.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StrangersAreRefused()
    {
        using var publisher = new TestPublisher();
        using var stranger = new TestPublisher();
        using var namesake = new TestPublisher("Somebody Else");
        using var website = new TestPublisher(purpose: "1.3.6.1.5.5.7.3.1");
        var files = TestPrograms.Describe();

        await Assert.That(() => UpdatePackage.Read(stranger.Sign(TestPublisher.Newer, files), publisher.Trust)).Throws<InvalidDataException>();
        await Assert.That(() => namesake.Pack(TestPublisher.Newer, files)).Throws<InvalidDataException>();
        await Assert.That(() => website.Pack(TestPublisher.Newer, files)).Throws<InvalidDataException>();
        await Assert.That(() => UpdatePackage.Read(publisher.Sign(TestPublisher.Newer, files), UpdateTrust.BuiltIn)).Throws<InvalidDataException>();
    }

    /// <summary>A list that was changed after it was signed is refused, and so is one that is no list at all.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChangedListIsRefused()
    {
        using var publisher = new TestPublisher();
        var signed = JsonSerializer.Deserialize(publisher.Sign(TestPublisher.Newer, TestPrograms.Describe()), UpdateJsonContext.Default.SignedList)!;
        var text = Encoding.UTF8.GetString(signed.Content).Replace(TestPublisher.Newer, "99.2.0", StringComparison.Ordinal);
        byte[][] damaged =
        [
            Write(signed with { Content = Encoding.UTF8.GetBytes(text) }),
            Write(signed with { Certificates = [] }),
            Write(signed with { Certificates = [[1]] }),
            publisher.Sign("null"u8.ToArray()),
            "{}"u8.ToArray(),
            "no list"u8.ToArray(),
            [],
        ];

        foreach (var content in damaged)
        {
            await Assert.That(() => UpdatePackage.Read(content, publisher.Trust)).Throws<InvalidDataException>();
        }

        static byte[] Write(SignedList list) => JsonSerializer.SerializeToUtf8Bytes(list, UpdateJsonContext.Default.SignedList);
    }

    /// <summary>Even a signed list cannot write outside the program folder, replace itself or name a file twice.</summary>
    /// <param name="name">A name that is not allowed.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../agentgrid-node")]
    [Arguments("a/b")]
    [Arguments("a\\b")]
    [Arguments("c:file")]
    [Arguments(".hidden")]
    [Arguments("")]
    [Arguments(UpdatePackage.FileName)]
    [Arguments("twice.dll")]
    internal async Task NamesStayInTheFolder(string name)
    {
        using var publisher = new TestPublisher();
        var file = TestPublisher.Describe(name, TestPrograms.New);

        await Assert.That(() => publisher.Pack(TestPublisher.Newer, file, TestPublisher.Describe("TWICE.dll", TestPrograms.New))).Throws<InvalidDataException>();
    }

    /// <summary>Versions are ordered as people expect.</summary>
    /// <param name="newer">The newer version.</param>
    /// <param name="older">The older version.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("0.2.0", "0.1.9")]
    [Arguments("0.10.0", "0.9.0")]
    [Arguments("1.0.0", "0.99.99")]
    [Arguments("0.1.0", "0.1.0-rc.9")]
    [Arguments("0.1.0+abc", "0.1.0-alpha.0.29+def")]
    [Arguments("0.1.0-rc.10", "0.1.0-rc.9")]
    [Arguments("0.1.0-rc.1", "0.1.0-alpha.0.29")]
    [Arguments("0.1.0-alpha.0.30", "0.1.0-alpha.0.29")]
    [Arguments("0.1.0-alpha.0.1", "0.1.0-alpha.0")]
    internal async Task VersionsAreOrdered(string newer, string older)
    {
        await Assert.That(ReleaseVersion.IsNewer(newer, older)).IsTrue();
        await Assert.That(ReleaseVersion.IsNewer(older, newer)).IsFalse();
        await Assert.That(ReleaseVersion.IsNewer(newer, newer)).IsFalse();
    }

    /// <summary>A text that is not a version is never newer, and nothing replaces a program with such a version.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("1.2")]
    [Arguments("1.2.3.4")]
    [Arguments("1.2.x")]
    [Arguments("-1.2.3")]
    internal async Task OtherTextsAreNoVersions(string text)
    {
        await Assert.That(ReleaseVersion.IsNewer(text, "0.0.1")).IsFalse();
        await Assert.That(ReleaseVersion.IsNewer("9.9.9", text)).IsFalse();
    }
}
