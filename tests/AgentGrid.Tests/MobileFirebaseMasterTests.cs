// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AgentGrid.App.Services.Mobile;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Checks local Master Firebase setup without contacting a provider or using real credentials.</summary>
internal sealed class MobileFirebaseMasterTests
{
    /// <summary>The generated test service-account key size.</summary>
    private const int KeyBits = 2048;

    /// <summary>Valid setup applies immediately, persists only the path and can be cleared after reopening.</summary>
    /// <returns>The configuration checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SelectRestoreAndClear() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var key = RSA.Create(KeyBits);
        var path = Path.Combine(folder.Path, "firebase-service-account.json");
        var credential = Credential(key).ToJsonString();
        await File.WriteAllTextAsync(path, credential);
        string fallback;
        await using (var host = Host(folder.Path))
        {
            fallback = host.AndroidSetup;
            var window = new MobileWindow(host);
            window.Show();
            try
            {
                var model = (MobileAccessViewModel)window.DataContext!;
                await Assert.That(window.FindControl<Button>("MobileFirebaseChoose")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(model.HasFirebaseOverride).IsFalse();
                var apple = host.AppleSetup;
                await model.ConfigureFirebaseAsync(path);
                await Assert.That(model.FirebaseBusy).IsFalse();
                await Assert.That(model.FirebasePath).IsEqualTo(path);
                await Assert.That(model.HasFirebaseOverride).IsTrue();
                await Assert.That(host.AppleSetup).IsEqualTo(apple);
                await Assert.That(model.AndroidSetup).IsEqualTo("Android · Service account file found");
                await Assert.That(window.FindControl<TextBlock>("AndroidSetup")!.Text).IsEqualTo(model.AndroidSetup);
                await Assert.That(host.Enabled).IsFalse();
                var stored = System.Text.Encoding.UTF8.GetString(PrivateFile.Read(Path.Combine(folder.Path, "mobile", "access.json")));
                await Assert.That(stored.Contains("private_key", StringComparison.Ordinal)).IsFalse();
                await Assert.That(stored.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal)).IsFalse();
                await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(credential);
            }
            finally
            {
                window.Close();
            }
        }

        await using (var reopened = Host(folder.Path))
        {
            var model = new MobileAccessViewModel(reopened);
            await Assert.That(model.FirebasePath).IsEqualTo(path);
            await Assert.That(model.AndroidSetup).IsEqualTo("Android · Service account file found");
            await model.ConfigureFirebaseAsync(string.Empty);
            await Assert.That(model.FirebasePath).IsEmpty();
            await Assert.That(model.HasFirebaseOverride).IsFalse();
            await Assert.That(model.AndroidSetup).IsEqualTo(fallback);
            await Assert.That(File.Exists(path)).IsTrue();
        }

        await using var cleared = Host(folder.Path);
        await Assert.That(cleared.FirebaseServiceAccountPath).IsEmpty();
    });

    /// <summary>A client configuration, malformed JSON or invalid signing key cannot replace a valid selection.</summary>
    /// <param name="invalid">The invalid credential contents.</param>
    /// <returns>The validation checks.</returns>
    [Test]
    [Arguments("{\"project_info\":{\"project_id\":\"android-client-config\"}}")]
    [Arguments("{\"type\":\"authorized_user\"}")]
    [Arguments("[]")]
    [Arguments("not-json-private-marker")]
    [Arguments("{\"type\":\"service_account\",\"project_id\":\"test-project\",\"client_email\":\"sender@example.com\",\"private_key\":\"private-marker\"}")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsInvalidSelection(string invalid) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var key = RSA.Create(KeyBits);
        var validPath = Path.Combine(folder.Path, "valid.json");
        await File.WriteAllTextAsync(validPath, Credential(key).ToJsonString());
        await using var host = Host(folder.Path);
        var model = new MobileAccessViewModel(host);
        await model.ConfigureFirebaseAsync(validPath);
        var profile = Path.Combine(folder.Path, "mobile", "access.json");
        var before = PrivateFile.Read(profile);
        var invalidPath = Path.Combine(folder.Path, "invalid.json");
        await File.WriteAllTextAsync(invalidPath, invalid);
        await model.ConfigureFirebaseAsync(invalidPath);
        await Assert.That(model.FirebasePath).IsEqualTo(validPath);
        await Assert.That(PrivateFile.Read(profile).AsSpan().SequenceEqual(before)).IsTrue();
        await Assert.That(model.Status).Contains("Could not select Firebase credentials");
        await Assert.That(model.Status.Contains("private-marker", StringComparison.Ordinal)).IsFalse();
        await Assert.That(model.FirebaseBusy).IsFalse();
    });

    /// <summary>Creates isolated host state without starting a listener.</summary>
    /// <param name="folder">The temporary profile root.</param>
    /// <returns>The host.</returns>
    private static MobileHost Host(string folder) => new(folder, static (_, _, _) => Task.FromResult(new MobileReply()), static () => []);

    /// <summary>Creates synthetic Firebase fields with an ephemeral private key.</summary>
    /// <param name="key">The generated test key.</param>
    /// <returns>The service-account JSON.</returns>
    private static JsonObject Credential(RSA key) => new()
    {
        ["type"] = "service_account",
        ["project_id"] = "agentgrid-test-project",
        ["client_email"] = "sender@agentgrid-test-project.iam.gserviceaccount.com",
        ["private_key"] = key.ExportPkcs8PrivateKeyPem(),
    };
}
