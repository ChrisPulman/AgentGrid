// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Tests strict consent input and one-shot explicit decisions.</summary>
internal sealed class ReplyPermissionTests
{
    /// <summary>Test credential length.</summary>
    private const int SecretLength = 32;

    /// <summary>The valid invocation.</summary>
    private const string Request = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"read_file","arguments":{"path":"file.txt"}}}""";

    /// <summary>The request size limit.</summary>
    private const int MaxRequest = 65_536;

    /// <summary>The named MCP server.</summary>
    private const string ServerName = "server";

    /// <summary>The test endpoint address.</summary>
    private const string HostAddress = "localhost";

    /// <summary>The captured project folder.</summary>
    private const string ProjectFolder = "folder";

    /// <summary>The successful response.</summary>
    private const string Response = "response";

    /// <summary>The test HTTPS port.</summary>
    private const int Port = 443;

    /// <summary>Require explicit approval even when the selected host is available.</summary>
    /// <param name="approve">Focus and invoke Allow once when true, otherwise cancel.</param>
    /// <returns>The modal decision without calling an external tool.</returns>
    [Test]
    [NotInParallel]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ChooseHost(bool approve) => HeadlessApp.RunAsync(async () =>
    {
        const int LongName = 128;
        const int MinimumReviewHeight = 200;
        var project = new ProjectInfo(Guid.NewGuid(), new string('P', LongName), string.Empty, []);
        var endpoint = new NodeEndpoint([HostAddress], Port, "pin", System.Security.Cryptography.RandomNumberGenerator.GetHexString(SecretLength));
        var model = new ReplyPermissionViewModel(project, () => new() { ["host"] = endpoint }, new() { ["host"] = ProjectFolder }, new string('s', LongName), Request);
        var owner = new Window();
        owner.Show();
        var dialog = new ReplyPermissionWindow(model);
        dialog.Width = dialog.MinWidth;
        dialog.Height = dialog.MinHeight;
        try
        {
            var decision = dialog.ShowDialog<bool>(owner);
            var allow = dialog.FindControl<Button>("AllowButton")!;
            await Wait.UntilAsync(() => dialog.FindControl<Button>("DenyButton")!.IsFocused);
            await Assert.That(allow.IsEnabled).IsFalse();
            dialog.FindControl<ComboBox>("HostPicker")!.SelectedIndex = 0;
            await Wait.UntilAsync(() => allow.IsEnabled);
            await Pictures.SaveAsync(dialog, $"permission-compact-{approve}");
            var area = dialog.FindControl<ScrollViewer>("RequestArea")!;
            await Assert.That(area.Bounds.Height).IsGreaterThan(MinimumReviewHeight);
            await Assert.That(area.Extent.Width).IsLessThanOrEqualTo(area.Viewport.Width);
            area.ScrollToEnd();
            await Pictures.SaveAsync(dialog, $"permission-request-{approve}");
            await Assert.That(model.Host).IsEqualTo("host");
            if (approve)
            {
                await Assert.That(allow.Focus()).IsTrue();
            }

            var key = approve ? Key.Enter : Key.Escape;
            dialog.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            owner.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => decision.IsCompleted);
            await Assert.That(await decision).IsEqualTo(approve);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }

            owner.Close();
        }
    });

    /// <summary>Only complete, bounded and unambiguous tool requests can be reviewed.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task ValidatesRequests()
    {
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, Request)).IsTrue();
        await Assert.That(ReplyPermissionViewModel.Validate("https://server", Request)).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate("server\u202E", Request)).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, Request.Replace("tools/call", "resources/read", StringComparison.Ordinal))).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, Request.Replace("\"id\":1,", string.Empty, StringComparison.Ordinal))).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, Request.Replace("\"id\":1", "\"id\":1,\"id\":2", StringComparison.Ordinal))).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, $"[{Request}]")).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Validate(ServerName, Request + new string(' ', MaxRequest))).IsFalse();
        await Assert.That(ReplyPermissionViewModel.Escape("a\u202E\nb")).IsEqualTo("a\\u202E\\u000Ab");
    }

    /// <summary>Approval requires host selection and is consumed exactly once.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task ExplicitApprovalIsOneShot()
    {
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, []);
        var endpoint = new NodeEndpoint([HostAddress], Port, "pin", System.Security.Cryptography.RandomNumberGenerator.GetHexString(SecretLength));
        var calls = 0;
        Task<string> Call(NodeEndpoint actual, Guid id, string folder, string server, string request, CancellationToken token)
        {
            calls++;
            return Task.FromResult(actual == endpoint && id == project.Id && folder == ProjectFolder
                && server == ServerName && request == Request && !token.IsCancellationRequested ? Response : string.Empty);
        }

        ReplyPermissionViewModel Model() => new(project, () => new() { ["host"] = endpoint }, new() { ["host"] = ProjectFolder }, ServerName, Request);
        var undecided = Model();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(await undecided.AllowAsync(Call, CancellationToken.None)).IsEmpty();
        await Assert.That(calls).IsEqualTo(0);
        var denied = Model();
        denied.Host = "host";
        denied.Deny();
        await Assert.That(await denied.AllowAsync(Call, CancellationToken.None)).IsEmpty();
        await Assert.That(calls).IsEqualTo(0);
        var approved = Model();
        approved.Host = "host";
        await Assert.That(await approved.AllowAsync(Call, CancellationToken.None)).IsEqualTo(Response);
        await Assert.That(await approved.AllowAsync(Call, CancellationToken.None)).IsEmpty();
        await Assert.That(calls).IsEqualTo(1);
    }

    /// <summary>Offline or cancelled decisions cannot invoke transport.</summary>
    /// <returns>The test completion.</returns>
    [Test]
    internal async Task OfflineAndCancelledRequestsFailClosed()
    {
        var online = new Dictionary<string, NodeEndpoint> { ["host"] = new([HostAddress], Port, "pin", System.Security.Cryptography.RandomNumberGenerator.GetHexString(SecretLength)) };
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, []);
        var model = new ReplyPermissionViewModel(project, () => online, new() { ["host"] = ProjectFolder }, ServerName, Request) { Host = "host" };
        var calls = 0;
        Task<string> Call(NodeEndpoint endpoint, Guid id, string folder, string server, string request, CancellationToken token)
        {
            calls++;
            return Task.FromResult(endpoint.Port == Port && id == project.Id && folder == ProjectFolder
                && server == ServerName && request == Request && !token.IsCancellationRequested ? Response : string.Empty);
        }

        online.Clear();
        await Assert.That(await model.AllowAsync(Call, CancellationToken.None)).IsEmpty();
        online["host"] = new([HostAddress], Port, "pin", System.Security.Cryptography.RandomNumberGenerator.GetHexString(SecretLength));
        var cancelled = new ReplyPermissionViewModel(project, () => online, new() { ["host"] = ProjectFolder }, ServerName, Request) { Host = "host" };
        await Assert.That(await cancelled.AllowAsync(Call, new(true))).IsEmpty();
        await Assert.That(calls).IsEqualTo(0);
    }
}
