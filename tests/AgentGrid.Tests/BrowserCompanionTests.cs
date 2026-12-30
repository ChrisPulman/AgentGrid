// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises consent, revocation, replay, stale snapshots and the loopback boundary.</summary>
[NotInParallel]
internal sealed class BrowserCompanionTests
{
    /// <summary>The desktop companion origin.</summary>
    private const string LocalOrigin = "http://127.0.0.1:8788";

    /// <summary>A current revision.</summary>
    private const string CurrentRevision = "revision";

    /// <summary>The first displayed revision.</summary>
    private const string FirstRevision = "first";

    /// <summary>A stable task revision.</summary>
    private const string StateRevision = "state";

    /// <summary>The command field.</summary>
    private const string ActionField = "action";

    /// <summary>The one-use ticket field.</summary>
    private const string TicketField = "ticket";

    /// <summary>The browser origin header.</summary>
    private const string OriginHeader = "Origin";

    /// <summary>The answer test case.</summary>
    private const string AnswerAction = "answer";

    /// <summary>The affirmative decision command.</summary>
    private const string AllowAction = "allow";

    /// <summary>The deliberate browser steering message.</summary>
    private const string SteeringText = "Continue with the requested change";

    /// <summary>The screenshot width.</summary>
    private const int PictureWidth = 460;

    /// <summary>The screenshot height.</summary>
    private const int PictureHeight = 740;

    /// <summary>The leader and its first real worker.</summary>
    private const int WorkerStarted = 2;

    /// <summary>The expected session duration.</summary>
    private static readonly TimeSpan _credentialLifetime = TimeSpan.FromMinutes(30);

    /// <summary>The local HTTP test deadline.</summary>
    private static readonly TimeSpan _requestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Shares connections while isolated tests change only their own request credentials.</summary>
    private static HttpClient? _http;

    /// <summary>Gets the class-lifetime transport.</summary>
    /// <exception cref="InvalidOperationException">The setup hook has not run.</exception>
    private static HttpClient Http => _http ?? throw new InvalidOperationException("The browser test transport is not initialized.");

    /// <summary>Creates the shared transport at the same lifetime as its cleanup hook.</summary>
    [Before(HookType.Class)]
    public static void SetupHttp() => _http = new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = _requestTimeout };

    /// <summary>Disposes the shared test connection pool after every case in this class.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void DisposeHttp()
    {
        if (_http is not null)
        {
            _http.Dispose();
        }
    }

    /// <summary>Only the current secret grants access and revocation invalidates outstanding tickets.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RevokesCredentialsAndTickets()
    {
        var grant = new BrowserGrant(new ManualTime());
        var ticket = grant.Issue(CurrentRevision);
        await Assert.That(grant.Authorizes(grant.Secret)).IsTrue();
        await Assert.That(grant.Authorizes(new('x', grant.Secret.Length))).IsFalse();
        await Assert.That(grant.Authorizes(string.Empty)).IsFalse();
        grant.Revoke();
        await Assert.That(grant.Authorizes(grant.Secret)).IsFalse();
        await Assert.That(grant.Consume(grant.Secret, ticket, CurrentRevision)).IsFalse();
    }

    /// <summary>A ticket has one attempt and a fresh read invalidates older snapshots.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsDuplicateAndReconnectedActions()
    {
        var grant = new BrowserGrant(new ManualTime());
        var first = grant.Issue(FirstRevision);
        await Assert.That(grant.Consume(grant.Secret, first, FirstRevision)).IsTrue();
        await Assert.That(grant.Consume(grant.Secret, first, FirstRevision)).IsFalse();
        var beforeReconnect = grant.Issue(FirstRevision);
        var afterReconnect = grant.Issue(FirstRevision);
        await Assert.That(grant.Consume(grant.Secret, beforeReconnect, FirstRevision)).IsFalse();
        await Assert.That(grant.Consume(grant.Secret, afterReconnect, FirstRevision)).IsFalse();
        var stale = grant.Issue("old approval");
        await Assert.That(grant.Consume(grant.Secret, stale, "new approval")).IsFalse();
        await Assert.That(grant.Consume(grant.Secret, stale, "old approval")).IsFalse();
    }

    /// <summary>Both tickets and credentials expire at their boundary.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExpiresWithoutPersistedSessions()
    {
        var clock = new ManualTime();
        var grant = new BrowserGrant(clock);
        var ticket = grant.Issue(StateRevision);
        clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(grant.Consume(grant.Secret, ticket, StateRevision)).IsFalse();
        await Assert.That(grant.Authorizes(grant.Secret)).IsTrue();
        clock.Advance(_credentialLifetime - TimeSpan.FromMinutes(1));
        await Assert.That(grant.Authorizes(grant.Secret)).IsFalse();
        var replacement = new BrowserGrant(clock);
        await Assert.That(replacement.Authorizes(grant.Secret)).IsFalse();
    }

    /// <summary>Origins must be exactly loopback HTTP or a user-provisioned HTTPS authority.</summary>
    /// <param name="origin">The origin.</param>
    /// <param name="accepted">Whether it is safe to configure.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(LocalOrigin, true)]
    [Arguments("https://private.example", true)]
    [Arguments("https://private.example:8443", true)]
    [Arguments("http://192.168.1.2:8788", false)]
    [Arguments("http://0.0.0.0:8788", false)]
    [Arguments("https://private.example/path", false)]
    [Arguments("https://user@private.example", false)]
    [Arguments("https://private.example?query", false)]
    [Arguments("https://private.example#fragment", false)]
    [Arguments("https://private.example/", false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal async Task ChecksOrigin(string origin, bool accepted) =>
        await Assert.That(BrowserCompanion.IsSafeOrigin(origin, BrowserSharingViewModel.Port)).IsEqualTo(accepted);

    /// <summary>Malformed and duplicate fields cannot change the meaning of a request.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsAmbiguousForms()
    {
        await Assert.That(static () => BrowserCompanion.Parse("ticket=a&ticket=b")).Throws<InvalidDataException>();
        await Assert.That(static () => BrowserCompanion.Parse(ActionField)).Throws<InvalidDataException>();
        await Assert.That(BrowserCompanion.Parse("text=hello+world%26&action=steer")["text"]).IsEqualTo("hello world&");
    }

    /// <summary>Public routes never confer authority and a revoked read cannot disclose state.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ProtectsEachBrowserEndpoint()
    {
        var port = FreePort();
        var origin = $"http://127.0.0.1:{port}";
        var reads = 0;
        var actions = 0;
        BrowserCompanion? companion = null;
        await using var server = companion = new(
            port,
            origin,
            () =>
            {
                reads++;
                companion!.Grant.Revoke();
                return Task.FromResult("private state");
            },
            (_, _) =>
            {
                actions++;
                return Task.FromResult(true);
            });
        Http.DefaultRequestHeaders.Clear();
        Http.DefaultRequestHeaders.Add(OriginHeader, origin);
        using var script = await Http.GetAsync(new Uri($"{origin}/app.js"));
        await Assert.That(script.StatusCode).IsEqualTo(HttpStatusCode.OK);
        Http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), "incorrect");
        using var state = await Http.GetAsync(new Uri($"{origin}/state"));
        using var action = await Http.PostAsync(new Uri($"{origin}/action"), new FormUrlEncodedContent(new Dictionary<string, string> { [TicketField] = "invalid" }));
        await Assert.That(state.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(action.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(reads).IsZero();
        await Assert.That(actions).IsZero();
        Http.DefaultRequestHeaders.Clear();
        Http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), server.Grant.Secret);
        using var revoked = await Http.GetAsync(new Uri($"{origin}/state"));
        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(revoked.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(await revoked.Content.ReadAsStringAsync()).IsEmpty();
    }

    /// <summary>Real HTTP rejects cross-origin, unauthorized, replayed and revoked requests.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EnforcesHttpBoundary()
    {
        var port = FreePort();
        var origin = $"http://127.0.0.1:{port}";
        BrowserCompanion? companion = null;
        var calls = 0;
        await using var server = companion = new(
            port,
            origin,
            () => Task.FromResult(companion!.Grant.Issue(StateRevision)),
            (secret, fields) =>
            {
                var valid = fields.TryGetValue(TicketField, out var ticket) && companion!.Grant.Consume(secret, ticket, StateRevision);
                calls += valid ? 1 : 0;
                return Task.FromResult(valid);
            });
        var stateUrl = new Uri($"{origin}/state");
        var actionUrl = new Uri($"{origin}/action");
        Http.DefaultRequestHeaders.Clear();
        using var anonymous = await Http.GetAsync(stateUrl);
        await Assert.That(anonymous.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        using var page = await Http.GetAsync(new Uri(origin));
        await Assert.That(string.Join(' ', page.Headers.GetValues("Content-Security-Policy"))).Contains("frame-ancestors 'none'");
        await Assert.That(page.Headers.ConnectionClose).IsTrue();
        Http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), server.Grant.Secret);
        var ticket = await Http.GetStringAsync(stateUrl);
        Http.DefaultRequestHeaders.Add(OriginHeader, "https://untrusted.example");
        using var crossOrigin = await Http.GetAsync(stateUrl);
        await Assert.That(crossOrigin.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        _ = Http.DefaultRequestHeaders.Remove(OriginHeader);
        using var missingOrigin = await Http.PostAsync(actionUrl, new FormUrlEncodedContent(new Dictionary<string, string> { [TicketField] = ticket }));
        await Assert.That(missingOrigin.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        Http.DefaultRequestHeaders.Add(OriginHeader, origin);
        using var accepted = await Http.PostAsync(actionUrl, new FormUrlEncodedContent(new Dictionary<string, string> { [TicketField] = ticket }));
        await Assert.That(accepted.StatusCode).IsEqualTo(HttpStatusCode.OK);
        using var duplicate = await Http.PostAsync(actionUrl, new FormUrlEncodedContent(new Dictionary<string, string> { [TicketField] = ticket }));
        await Assert.That(duplicate.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(calls).IsEqualTo(1);
        server.Grant.Revoke();
        using var revoked = await Http.GetAsync(stateUrl);
        await Assert.That(revoked.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
    }

    /// <summary>Consent remains off and the controls support keyboard focus and both system themes.</summary>
    /// <returns>The headless test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ConsentAndAccessibleThemes() => HeadlessApp.RunAsync(static async () =>
    {
        ThreadViewModel? selected = null;
        await using var model = new BrowserSharingViewModel(() => selected, static (_, _, _, _) => Task.FromResult(string.Empty), static _ => string.Empty, static (_, _) => Task.FromResult(false));
        model.Enable();
        await Assert.That(model.IsEnabled).IsFalse();
        await Assert.That(model.Secret).IsEmpty();
        await Assert.That(model.AllowsAnswering || model.AllowsSteering || model.AllowsStopping || model.Consents).IsFalse();
        var view = new App.Views.BrowserSharingView { DataContext = model };
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        var options = view.FindControl<Expander>("SharingOptions")!;
        await Assert.That(options.IsEffectivelyVisible).IsFalse();
        selected = CreateThread("First task");
        model.SelectionChanged();
        window.UpdateLayout();
        await Assert.That(options.IsEffectivelyVisible).IsTrue();
        await Assert.That(options.IsExpanded).IsFalse();
        options.IsExpanded = true;
        foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            window.UpdateLayout();
            var origin = FindOrigin(view);
            await Assert.That(AutomationProperties.GetName(origin)).IsEqualTo("Browser origin");
            await Assert.That(origin.Focus()).IsTrue();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(window.FocusManager!.GetFocusedElement()).IsTypeOf<CheckBox>();
            await Pictures.SaveAsync(window, theme == ThemeVariant.Light ? "issue-8-consent-light" : "issue-8-consent-dark");
        }

        window.Close();
    });

    /// <summary>Review applies only to the selected run and is cleared when sharing ends.</summary>
    /// <returns>The consent boundary checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PermissionsDoNotFollowTaskChanges() => HeadlessApp.RunAsync(static async () =>
    {
        var selected = CreateThread("First");
        await using var model = new BrowserSharingViewModel(() => selected, static (_, _, _, _) => Task.FromResult(string.Empty), static _ => string.Empty, static (_, _) => Task.FromResult(false));
        GrantAll(model);
        selected = CreateThread("Second");
        model.Enable();
        await Assert.That(model.IsEnabled || model.Consents || model.AllowsAnswering || model.AllowsStopping || model.AllowsSteering).IsFalse();
        GrantAll(model);
        selected = CreateThread("Third");
        model.SelectionChanged();
        await Assert.That(model.Consents || model.AllowsAnswering || model.AllowsStopping || model.AllowsSteering).IsFalse();
        GrantAll(model);
        model.Enable();
        await Assert.That(model.IsEnabled).IsTrue();
        model.RevealSecret = true;
        var status = model.Status;
        selected = CreateThread("Fourth");
        model.SelectionChanged();
        await Assert.That(model.Status).IsEqualTo(status);
        await model.RevokeAsync();
        await Assert.That(model.RevealSecret || model.Consents || model.AllowsAnswering || model.AllowsStopping || model.AllowsSteering).IsFalse();
        await Assert.That(model.Secret).IsEmpty();
    });

    /// <summary>Real task commands use the existing node channel and leave unrelated task state alone.</summary>
    /// <param name="action">The deliberate browser action.</param>
    /// <returns>The headless test.</returns>
    [Test]
    [Arguments(AllowAction)]
    [Arguments("deny")]
    [Arguments("stop")]
    [Arguments("steer")]
    [Arguments(AnswerAction)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ControlsOneTask(string action) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(
            store,
            store.Load(),
            theme,
            new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint),
            AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var workerPrompt = action switch
        {
            AnswerAction => FakeDriver.KnowPrompt,
            AllowAction or "deny" => FakeDriver.AskPrompt,
            _ => FakeDriver.WaitPrompt,
        };
        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"work\",\"title\":\"Browser work\",\"prompt\":\"{workerPrompt}\"}}]}}\n.";
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => action is AllowAction or "deny" or AnswerAction ? thread.Approvals.Count == 1 : IsWaitingForWorker(node.Driver, thread));
        GrantAll(main.Browser);
        main.Browser.Enable();
        await Assert.That(main.Browser.IsEnabled).IsTrue();
        var stateUrl = new Uri($"{main.Browser.Origin}/state");
        var actionUrl = new Uri($"{main.Browser.Origin}/action");
        Http.DefaultRequestHeaders.Clear();
        Http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), main.Browser.Secret);
        Http.DefaultRequestHeaders.Add(OriginHeader, main.Browser.Origin);
        var markup = await Http.GetStringAsync(stateUrl);
        var fields = ActionFields(markup, action);
        using var response = await Http.PostAsync(actionUrl, new FormUrlEncodedContent(fields));
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await EndSteeringTestAsync(main, node.Driver, action);
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Main.GetAnswer()).Contains(action switch
        {
            AllowAction => "allowed",
            "deny" => "denied",
            "steer" => SteeringText,
            AnswerAction => "Blue;Small, Large;Sample",
            _ => string.Empty,
        });
        if (action == "stop")
        {
            await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Cancelled);
        }

        await main.Browser.RevokeAsync();
        await Assert.That(main.Browser.Secret).IsEmpty();
        await Assert.That(async () => await Http.GetAsync(stateUrl)).Throws<HttpRequestException>();
    });

    /// <summary>A read-only desktop grant rejects crafted mutation requests.</summary>
    /// <returns>The headless test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnforcesReadOnlyScope() => HeadlessApp.RunAsync(static async () =>
    {
        var thread = CreateThread("Scoped task");
        var calls = 0;
        await using var model = new BrowserSharingViewModel(
            () => thread,
            static (_, _, _, _) => Task.FromResult("<form>snapshot</form>"),
            static _ => CurrentRevision,
            (_, _) =>
            {
                calls++;
                return Task.FromResult(true);
            }) { Consents = true, Origin = $"http://127.0.0.1:{FreePort()}" };
        model.Enable();
        await Assert.That(model.IsEnabled).IsTrue();
        var stateUrl = new Uri($"{model.Origin}/state");
        var actionUrl = new Uri($"{model.Origin}/action");
        Http.DefaultRequestHeaders.Clear();
        Http.DefaultRequestHeaders.Add(nameof(HttpRequestHeader.Authorization), model.Secret);
        Http.DefaultRequestHeaders.Add(OriginHeader, model.Origin);
        var markup = await Http.GetStringAsync(stateUrl);
        model.AllowsStopping = true;
        var fields = new Dictionary<string, string> { [TicketField] = HiddenValue(markup, TicketField), [ActionField] = "stop" };
        using var response = await Http.PostAsync(actionUrl, new FormUrlEncodedContent(fields));
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
        await Assert.That(calls).IsEqualTo(0);
    });

    /// <summary>Replacement requests and desktop edits invalidate the displayed snapshot, and external markup is escaped.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BindsActualApprovalStateAndEscapesMarkup()
    {
        var thread = CreateThread("<script>task</script>");
        var question = new RunQuestion(new("Request", "<script>detail</script>"), FakeDriver.Questions);
        var first = new ApprovalViewModel(thread.Main, 1, question);
        thread.Approvals.Add(first);
        var before = BrowserTaskMarkup.Revision(thread);
        first.Questions[0].Own = "draft";
        await Assert.That(BrowserTaskMarkup.Revision(thread) == before).IsFalse();
        first.Questions[0].Own = null;
        thread.Approvals.Clear();
        thread.Approvals.Add(new(thread.Main, 1, question));
        await Assert.That(BrowserTaskMarkup.Revision(thread) == before).IsFalse();
        var markup = BrowserTaskMarkup.Render(thread, "<script>diff</script>", false, false, false);
        await Assert.That(markup).Contains("&lt;script&gt;");
        await Assert.That(markup.Contains("<script>", StringComparison.Ordinal)).IsFalse();
        await Assert.That(markup.Contains("<form>", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Desktop consent cannot enable an insecure public HTTP origin.</summary>
    /// <returns>The headless test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsInsecureDesktopConfiguration() => HeadlessApp.RunAsync(static async () =>
    {
        var thread = CreateThread("Private task");
        await using var model = new BrowserSharingViewModel(
            () => thread,
            static (_, _, _, _) => Task.FromResult(string.Empty),
            static _ => string.Empty,
            static (_, _) => Task.FromResult(false)) { Consents = true, Origin = "http://0.0.0.0:8788" };
        model.Enable();
        await Assert.That(model.IsEnabled).IsFalse();
        await Assert.That(model.Secret).IsEmpty();
        await Assert.That(model.Status).Contains("could not start");
    });

    /// <summary>A disconnect and reconnect invalidate an approval even if its task identifiers remain unchanged.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidatesOnConnectionGeneration()
    {
        var source = new ConnectionSource();
        var revision = new BrowserConnectionRevision(source);
        var grant = new BrowserGrant(new ManualTime());
        var ticket = grant.Issue($"{revision.Value}");
        source.NotifyOnline();
        source.NotifyOnline();
        await Assert.That(revision.Value).IsGreaterThan(0);
        await Assert.That(grant.Consume(grant.Secret, ticket, $"{revision.Value}")).IsFalse();
    }

    /// <summary>Waits for the desktop to reflect worker startup before issuing a state-bound ticket.</summary>
    /// <param name="driver">The simulated provider.</param>
    /// <param name="thread">The shared task.</param>
    /// <returns>Whether both sides now see the worker.</returns>
    private static bool IsWaitingForWorker(FakeDriver driver, ThreadViewModel thread) =>
        driver.Requests.Count >= WorkerStarted && thread.Main.PhaseText == "Waiting for 1 sub-task.";

    /// <summary>Verifies steering reached a real provider turn before ending the deliberately endless worker.</summary>
    /// <param name="main">The test controller.</param>
    /// <param name="driver">The fake provider.</param>
    /// <param name="action">The tested command.</param>
    /// <returns>The delivery check.</returns>
    private static async Task EndSteeringTestAsync(MainViewModel main, FakeDriver driver, string action)
    {
        if (action != "steer")
        {
            return;
        }

        await Wait.UntilAsync(() => HasSteering(driver) && Dispatcher.UIThread.Invoke(() => main.Selected?.Main.GetAnswer().Contains(SteeringText, StringComparison.Ordinal) == true));
        main.Stop();
    }

    /// <summary>Finds the browser message in the provider's recorded turns.</summary>
    /// <param name="driver">The fake provider.</param>
    /// <returns>Whether steering arrived.</returns>
    private static bool HasSteering(FakeDriver driver)
    {
        foreach (var request in driver.Requests)
        {
            if (request.Prompt.Contains(SteeringText, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Grants all mutation capabilities only for the explicit command tests.</summary>
    /// <param name="browser">The companion.</param>
    private static void GrantAll(BrowserSharingViewModel browser)
    {
        browser.Origin = $"http://127.0.0.1:{FreePort()}";
        browser.Consents = true;
        browser.AllowsAnswering = true;
        browser.AllowsStopping = true;
        browser.AllowsSteering = true;
    }

    /// <summary>Builds a deliberate action from the current snapshot.</summary>
    /// <param name="markup">The snapshot.</param>
    /// <param name="action">The command.</param>
    /// <returns>The form.</returns>
    private static Dictionary<string, string> ActionFields(string markup, string action)
    {
        var fields = new Dictionary<string, string> { [TicketField] = HiddenValue(markup, TicketField), [ActionField] = action == AnswerAction ? AllowAction : action };
        fields["text"] = SteeringText;
        if (action is AllowAction or "deny" or AnswerAction)
        {
            fields["approval"] = HiddenValue(markup, "approval");
        }

        if (action == AnswerAction)
        {
            fields["answer0"] = "Blue";
            fields["answer1"] = "Small, Large";
            fields["answer2"] = "Sample";
        }

        return fields;
    }

    /// <summary>Creates an isolated active task without any node connection.</summary>
    /// <param name="prompt">The task title.</param>
    /// <returns>The task.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ThreadViewModel CreateThread(string prompt) =>
        new(new(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, prompt), Guid.NewGuid(), static (_, _) => { }, new NoQueues());

    /// <summary>Finds the editable origin through its accessible name.</summary>
    /// <param name="view">The consent panel.</param>
    /// <returns>The origin input.</returns>
    /// <exception cref="InvalidOperationException">The input is absent.</exception>
    private static TextBox FindOrigin(Control view)
    {
        foreach (var item in view.GetVisualDescendants())
        {
            if (item is TextBox text && AutomationProperties.GetName(text) == "Browser origin")
            {
                return text;
            }
        }

        throw new InvalidOperationException("Origin input missing.");
    }

    /// <summary>Reads the fixed hidden field emitted by the companion.</summary>
    /// <param name="html">The snapshot.</param>
    /// <param name="name">The field.</param>
    /// <returns>The field value.</returns>
    private static string HiddenValue(string html, string name)
    {
        var prefix = $"name=\"{name}\" value=\"";
        var start = html.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        return html[start..html.IndexOf('"', start)];
    }

    /// <summary>Finds a free IPv4 loopback port for an isolated listener test.</summary>
    /// <returns>The port.</returns>
    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Publishes deterministic connection transitions without any network.</summary>
    internal sealed class ConnectionSource : INotifyPropertyChanged
    {
        /// <inheritdoc/>
        public event PropertyChangedEventHandler? PropertyChanged;

        /// <summary>Publishes the same transition notification as a real host.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void NotifyOnline() => PropertyChanged?.Invoke(this, new(nameof(HostViewModel.IsOnline)));
    }
}
